using Kanti.Tts.Text;

namespace Kanti.Tts.Engine;

/// <summary>
/// Phonemes to samples. The encoder turns phonemes into durations; then, in tiles of 8 frames so that the memory does not grow with
/// the sentence, the network gives pitch, voicing and filter shapes, and <see cref="SoundMaker"/> makes the sound.
/// Not for use by two threads at a time.
/// </summary>
internal sealed class Synthesizer
{
    /// <summary>Phonemes in one piece, with the two edge symbols.</summary>
    public const int MaxPhonemes = 256;

    /// <summary>The most rows a tile holds: the last one has a frame more than the others.</summary>
    public const int MaxRows = Tile + 1;

    private const int Tile = 8,
        HalfTile = Tile / 2; // frames at 125 and at 62.5 per second
    private const int PitchRing = 64; // frames whose pitch and voicing are kept
    private const int PitchOutputs = 4; // pitch and voicing of 2 frames

    // The rows of VoiceModel.Context and the steps of VoiceModel.ContextSteps: what each tells a symbol about its sentence.
    private const int Question = 0,
        Exclamation = 1,
        Start = 2,
        End = 3,
        Mean = 4,
        Rise = 5;

    private readonly VoiceModel _model;
    private readonly LayerRunner _layers;
    private readonly PassRunner _encoder,
        _prosody,
        _decoder;
    private readonly SoundMaker _sound;

    // How wide the rows of the model are.
    private readonly int _encoderChannels,
        _prosodyInputs, // a symbol's encoding and 4 values for the place inside it
        _prosodyChannels,
        _decoderInputs, // a prosody row, which half of it, voicing, and sine and cosine of each wave of the pitch
        _waves,
        _decoderChannels,
        _coefficients;

    // Encoder output, 8 bits and a scale per symbol.
    private readonly sbyte[] _encoded;
    private readonly float[] _encodedScale = new float[MaxPhonemes];
    private readonly byte[] _durations = new byte[MaxPhonemes];

    private readonly float[] _symbols,
        _symbolMean;
    private readonly float[] _prosodyInput,
        _prosodyRows;
    private readonly float[] _waiting,
        _pitchRows = new float[PitchOutputs * MaxRows];

    // Pitch is in octaves above 200 Hz.
    private readonly float[] _logPitch = new float[PitchRing];
    private readonly bool[] _voiced = new bool[PitchRing];
    private readonly float[] _frames,
        _conditions;
    private readonly float[] _decoderRows;
    private readonly float[] _shapes;

    // How far the sentence has come through the stages. A half-frame row is 2 frames.
    private int _symbol,
        _place; // the next half frame to go in: its symbol, and its place there
    private int _prosodyIn; // half-frame rows given to the prosody passes, zero rows too
    private int _pitched; // half-frame rows out of them, with pitch known
    private int _framed; // half-frame rows made into frames; those up to _pitched wait
    private int _decoderIn; // rows of decoder input made
    private int _decoded; // frames out of the decoder, with filter shapes
    private int _kept; // of those, the ones whose sound is not made yet: 0 or 1

    public Synthesizer(VoiceModel model)
    {
        _model = model;
        _layers = new(model);
        _encoder = new(model.Encoder, _layers);
        _prosody = new(model.Prosody, _layers);
        _decoder = new(model.Decoder, _layers);
        _sound = new(model, _layers);

        _encoderChannels = model.Encoder.Channels;
        _prosodyInputs = model.ProsodyInput.Inputs;
        _prosodyChannels = model.Prosody.Channels;
        _decoderInputs = model.DecoderInput.Inputs;
        _waves = (_decoderInputs - _prosodyChannels - 2) / 2;
        _decoderChannels = model.Decoder.Channels;
        _coefficients = model.Coefficients.Outputs;

        _encoded = new sbyte[MaxPhonemes * _encoderChannels];
        _symbols = new float[MaxRows * _encoderChannels];
        _symbolMean = new float[_encoderChannels];
        _prosodyInput = new float[MaxRows * _prosodyInputs];
        _prosodyRows = new float[MaxRows * _prosodyChannels];
        _waiting = new float[(HalfTile + 3) * _prosodyChannels];
        _frames = new float[(MaxRows + 1) * _decoderInputs];
        _conditions = new float[MaxRows * _decoderInputs];
        _decoderRows = new float[MaxRows * _decoderChannels];
        _shapes = new float[(MaxRows + 1) * _coefficients];
    }

    /// <summary>Speaks one piece: phonemes between two edge symbols. Returns the number of samples.</summary>
    public int Speak(
        ReadOnlySpan<byte> ids,
        uint seed,
        Action<ReadOnlySpan<short>> sink,
        CancellationToken cancellation
    )
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(ids.Length, 2);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ids.Length, MaxPhonemes);
        Encode(ids);
        int halfFrames = 0;
        for (int i = 0; i < ids.Length; i++)
            halfFrames += _durations[i];
        // Not seen with any text: two edge symbols with nothing between them already take 16.
        if (halfFrames < 8)
            throw new InvalidOperationException("The text is too short to be spoken.");

        int frames = 2 * halfFrames;
        _prosody.Reset();
        _decoder.Reset();
        Array.Clear(_frames);
        _sound.Start(frames, Phoneme.IsMark(ids[^2]), seed, sink);
        try
        {
            RunTiles(halfFrames, cancellation);
        }
        finally
        {
            _sound.Stop();
        }
        return _sound.SamplesWritten;
    }

    /// <summary>Each turn takes the next tile's worth of half frames as far through the stages as it can go.</summary>
    private void RunTiles(int halfFrames, CancellationToken cancellation)
    {
        int total = (2 * halfFrames) + 1; // the means of neighbouring frames are one more than the frames
        _symbol = _place = _prosodyIn = _pitched = _framed = _decoderIn = _decoded = _kept = 0;
        while (_decoded < total)
        {
            cancellation.ThrowIfCancellationRequested();
            int ready = RunProsody(halfFrames);
            TakePitch(ready);
            int conditions = MakeConditions(halfFrames);
            RunDecoder(conditions, total);
        }
    }

    /// <summary>Half-frame rows into the prosody passes. Returns how many rows of the sentence came out, in _prosodyRows.</summary>
    private int RunProsody(int halfFrames)
    {
        // Every row is its symbol's encoding and the place inside the symbol.
        int rows = 0;
        for (; rows < HalfTile && _prosodyIn + rows < halfFrames; rows++)
        {
            while (_place >= _durations[_symbol])
            {
                _symbol++;
                _place = 0;
            }
            WriteProsodyInput(
                _prosodyInput.AsSpan(rows * _prosodyInputs, _prosodyInputs),
                _symbol,
                _place++
            );
        }
        Array.Clear(_prosodyRows);
        if (rows > 0)
            _layers.Run(
                _model.ProsodyInput,
                _prosodyInput,
                rows,
                _prosodyInputs,
                _prosodyRows,
                _prosodyChannels
            );
        _prosodyIn += HalfTile; // past the end the passes get zero rows
        return Math.Min(_prosody.Push(_prosodyRows, HalfTile, halfFrames), halfFrames - _pitched);
    }

    /// <summary>Pitch and voicing of the new rows' frames; the rows then wait to be made into frames.</summary>
    private void TakePitch(int ready)
    {
        if (ready <= 0)
            return;
        _prosodyRows
            .AsSpan(0, ready * _prosodyChannels)
            .CopyTo(_waiting.AsSpan((_pitched - _framed) * _prosodyChannels));
        _layers.Run(_model.Pitch, _prosodyRows, ready, _prosodyChannels, _pitchRows, PitchOutputs);
        for (int k = 0; k < 2 * ready; k++) // a row gives pitch and voicing for each of its 2 frames
        {
            int t = ((2 * _pitched) + k) & (PitchRing - 1);
            _logPitch[t] = _pitchRows[2 * k];
            _voiced[t] = _pitchRows[(2 * k) + 1] > 0.0f;
        }
        _pitched += ready;
    }

    /// <summary>Makes frames of waiting rows, and of those the decoder's input. Returns the number of rows in _decoderRows.</summary>
    private int MakeConditions(int halfFrames)
    {
        // A row waits until the 2 frames after it are known, for the pitch filter; after the last row nothing more comes.
        int waiting = _pitched - _framed,
            ready = Math.Min(_pitched == halfFrames ? waiting : waiting - 1, HalfTile);
        if (ready <= 0)
            return 0;

        // Row 0 of _frames is the frame before this tile. The decoder gets the means of neighbouring frames.
        int added = 2 * ready;
        for (int k = 0; k < added; k++)
        {
            Span<float> frame = _frames.AsSpan((1 + k) * _decoderInputs, _decoderInputs);
            WriteFrame(
                frame,
                (2 * _framed) + k,
                2 * halfFrames,
                _waiting.AsSpan((k >> 1) * _prosodyChannels, _prosodyChannels),
                (k & 1) != 0
            );
        }
        Span<float> before = _frames.AsSpan(0, _decoderInputs);
        if (_framed == 0)
            _frames.AsSpan(_decoderInputs, _decoderInputs).CopyTo(before);
        _framed += ready;
        _waiting
            .AsSpan(ready * _prosodyChannels, (waiting - ready) * _prosodyChannels)
            .CopyTo(_waiting);
        for (int i = 0; i < added * _decoderInputs; i++)
            _conditions[i] = 0.5f * (_frames[i] + _frames[_decoderInputs + i]);
        _frames.AsSpan(added * _decoderInputs, _decoderInputs).CopyTo(before);
        int rows = added;
        if (_framed == halfFrames)
            before.CopyTo(_conditions.AsSpan(rows++ * _decoderInputs));
        _layers.Run(
            _model.DecoderInput,
            _conditions,
            rows,
            _decoderInputs,
            _decoderRows,
            _decoderChannels
        );
        return rows;
    }

    /// <summary>Rows into the decoder passes; what comes out becomes filter shapes, and those become sound.</summary>
    private void RunDecoder(int rows, int total)
    {
        _decoderIn += rows;
        if (_decoderIn >= total && rows < Tile) // zero rows push out what the passes still hold
        {
            _decoderRows.AsSpan(rows * _decoderChannels, (Tile - rows) * _decoderChannels).Clear();
            rows = Tile;
        }
        if (rows == 0)
            return;
        int shapes = Math.Min(_decoder.Push(_decoderRows, rows, total), total - _decoded);
        if (shapes <= 0)
            return;

        // The sound of an even number of frames; an odd one waits for the next tile.
        _layers.Run(
            _model.Coefficients,
            _decoderRows,
            shapes,
            _decoderChannels,
            _shapes.AsSpan(_kept * _coefficients),
            _coefficients
        );
        int first = _decoded - _kept,
            count = _kept + shapes;
        _decoded += shapes;
        bool last = _decoded == total;
        _kept = last ? 0 : count & 1;
        count -= _kept;
        _sound.Run(first, _shapes, count, last);
        if (_kept > 0)
            _shapes.AsSpan(count * _coefficients, _coefficients).CopyTo(_shapes);
    }

    private void WriteProsodyInput(Span<float> row, int symbol, int place)
    {
        float length = _durations[symbol],
            at = place + 0.5f,
            q = VoiceMath.Reciprocal(length),
            scale = _encodedScale[symbol];
        ReadOnlySpan<sbyte> encoded = _encoded.AsSpan(symbol * _encoderChannels, _encoderChannels);
        for (int c = 0; c < _encoderChannels; c++)
            row[c] = encoded[c] * scale;
        row[_encoderChannels] = at * q;
        row[_encoderChannels + 1] = 1.0f - (at * q);
        row[_encoderChannels + 2] = VoiceMath.Log(length) * (1.0f / 3.0f);
        row[_encoderChannels + 3] = at < length * 0.5f ? 1.0f : 0.0f;
    }

    /// <summary>
    /// What the decoder knows of a frame: the prosody row, which half of it, voicing, and waves of the pitch. The sound maker gets
    /// the frame's pitch here too.
    /// </summary>
    private void WriteFrame(
        Span<float> row,
        int frame,
        int frames,
        ReadOnlySpan<float> prosody,
        bool secondHalf
    )
    {
        float pitch = _logPitch[frame & (PitchRing - 1)];
        bool voiced = _voiced[frame & (PitchRing - 1)];
        if (voiced) // smoothed over the voiced frames around it
        {
            ReadOnlySpan<float> kernel = [1, 3, 4, 3, 1];
            float sum = 0.0f,
                weight = 0.0f;
            for (int q = -2; q <= 2; q++)
            {
                if (frame + q < 0 || frame + q >= frames || !_voiced[(frame + q) & (PitchRing - 1)])
                    continue;
                sum += kernel[q + 2] * _logPitch[(frame + q) & (PitchRing - 1)];
                weight += kernel[q + 2];
            }
            pitch = sum * VoiceMath.Reciprocal(weight);
        }
        _sound.SetPitch(frame, 200.0f * VoiceMath.Exp(pitch * VoiceMath.Ln2), voiced);
        prosody.CopyTo(row);
        row[_prosodyChannels] = secondHalf ? 1.0f : -1.0f;
        row[_prosodyChannels + 1] = voiced ? 1.0f : 0.0f;
        for (int w = 0; w < _waves; w++)
        {
            (float s, float c) = voiced
                ? VoiceMath.SinCos(pitch * (w + 1) * 1.57079633f)
                : (0.0f, 0.0f);
            row[_prosodyChannels + 2 + w] = s;
            row[_prosodyChannels + 2 + _waves + w] = c;
        }
    }

    /// <summary>Fills in the encoding and the duration of every phoneme.</summary>
    private void Encode(ReadOnlySpan<byte> ids)
    {
        int length = ids.Length,
            mark = -1,
            rowsIn = 0,
            rowsOut = 0;
        float[] mean = _symbolMean;
        Array.Clear(mean);
        for (int t = 0; t < length; t++) // first the mean over the sentence, then the passes
        {
            Span<float> row = _symbols.AsSpan(0, _encoderChannels);
            WriteSymbol(row, ids, t, ref mark);
            for (int c = 0; c < _encoderChannels; c++)
                mean[c] += row[c];
        }
        float share = VoiceMath.Reciprocal(length);
        for (int c = 0; c < _encoderChannels; c++)
            mean[c] *= share;

        ReadOnlySpan<sbyte> meanGain = _model.Context.AsSpan(
            Mean * _encoderChannels,
            _encoderChannels
        );
        _encoder.Reset();
        mark = -1;
        while (rowsOut < length)
        {
            Array.Clear(_symbols);
            for (int k = 0; k < Tile && rowsIn + k < length; k++)
            {
                Span<float> row = _symbols.AsSpan(k * _encoderChannels, _encoderChannels);
                WriteSymbol(row, ids, rowsIn + k, ref mark);
                for (int c = 0; c < _encoderChannels; c++)
                    row[c] += mean[c] * (meanGain[c] * _model.ContextSteps[Mean]);
            }
            rowsIn += Tile;
            int ready = _encoder.Push(_symbols, Tile, length);
            for (int j = 0; j < ready && rowsOut < length; j++, rowsOut++)
                StoreEncoded(_symbols.AsSpan(j * _encoderChannels, _encoderChannels), rowsOut);
        }
    }

    private void StoreEncoded(ReadOnlySpan<float> row, int at)
    {
        Span<float> duration = stackalloc float[1];
        _layers.Run(_model.Duration, row, 1, _encoderChannels, duration, 1);
        _durations[at] = (byte)
            Math.Clamp(VoiceMath.Round(VoiceMath.Exp(duration[0]) - 1.0f), 0, 255);
        float max = MathF.Max(1e-20f, VectorMath.MaxMagnitude(row));
        _encodedScale[at] = max * (1.0f / 127.0f);
        max = 127.0f * VoiceMath.Reciprocal(max);
        for (int c = 0; c < _encoderChannels; c++)
            _encoded[(at * _encoderChannels) + c] = (sbyte)VoiceMath.Round(row[c] * max);
    }

    /// <summary>The embedding of symbol t, with what it should know of its sentence. mark: where the sentence of the last symbol ends.</summary>
    private void WriteSymbol(Span<float> row, ReadOnlySpan<byte> ids, int t, ref int mark)
    {
        int length = ids.Length;
        if (t > mark) // the first symbol of a sentence: find where it ends
        {
            mark = t;
            while (mark < length - 1 && !Phoneme.IsSentenceEnd(ids[mark]))
                mark++;
        }
        bool asks = ids[mark] == Phoneme.Question;
        ReadOnlySpan<float> steps = _model.ContextSteps;
        float question = asks ? steps[Question] : 0.0f,
            exclamation = ids[mark] == Phoneme.Exclamation ? steps[Exclamation] : 0.0f;
        // These fade out over 32 symbols from the start and to the end, and over the 16 before a question mark.
        float start = t < 32 ? (1.0f - (t * 0.03125f)) * steps[Start] : 0.0f;
        float end =
            length - 1 - t < 32 ? (1.0f - ((length - 1 - t) * 0.03125f)) * steps[End] : 0.0f;
        float rise = asks && mark - t < 16 ? (1.0f - ((mark - t) * 0.0625f)) * steps[Rise] : 0.0f;
        ReadOnlySpan<sbyte> embedding = _model.Embedding(ids[t]),
            context = _model.Context;
        float scale = _model.EmbeddingScale[ids[t]];
        for (int c = 0; c < _encoderChannels; c++)
        {
            float value = embedding[c] * scale;
            value += context[(Rise * _encoderChannels) + c] * rise;
            value +=
                (context[(Question * _encoderChannels) + c] * question)
                + (context[(Exclamation * _encoderChannels) + c] * exclamation)
                + (context[(Start * _encoderChannels) + c] * start)
                + (context[(End * _encoderChannels) + c] * end);
            row[c] = value;
        }
    }
}

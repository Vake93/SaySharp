using System.Runtime.CompilerServices;

namespace Kanti.Tts.Engine;

/// <summary>
/// The sound half of the voice: harmonic and noise gains on the spectra of a pulse train and of noise, overlap-add, samples.
/// </summary>
internal sealed class SoundMaker(VoiceModel model, LayerRunner layers)
{
    private const int Hop = 192,
        Window = 768,
        Bins = Fourier.Bins,
        Ring = 2048;
    private const float SourceScale = 4096.0f; // fixed point of the two source rings
    private const int PitchRing = 256; // frames; the sound is about 30 frames (the decoder's delay) behind SetPitch

    // The pulse train. A phase is a uint, 2^32 to the cycle.
    private const float LowestPitch = 40.0f,
        HighestHarmonic = 11000.0f; // Hz
    private const int MostHarmonics = 120;
    private const float PhaseStepPerHertz = 2796.20264f; // of one sample, in 64ths: 2^32 / 24000 / 64
    private const float RadiansPerPhase = 1.46291804e-9f; // 2 pi / 2^32

    // The last 56 ms after a mark such as . or , are silence: the voice is quiet by then, and would let a faint puff of noise rise at the edge.
    private const int RestFrames = 7;

    private static readonly float[] WindowShape = MakeWindow();

    private readonly VoiceModel _model = model;
    private readonly LayerRunner _layers = layers;
    private readonly Fourier _fourier = new();
    private readonly int _coefficients = model.Coefficients.Outputs; // of a frame: harmonic, then noise, then phase
    private readonly int _learnedBins = model.Phase.Outputs;

    // Frames are made in pairs. _frame (the scaled coefficients), the gains and the phases hold the two one after the other.
    // _source and _output are spectra of Bins values each: _source is real and imaginary of the pulses, then of the noise, for one
    // frame at a time; _output is real and imaginary of one frame, then of the other.
    private readonly short[] _pulses = new short[Ring],
        _noise = new short[Ring],
        _samples = new short[Hop];
    private readonly float[] _overlap = new float[Window],
        _frame = new float[2 * model.Coefficients.Outputs];
    private readonly float[] _harmonicGain = new float[2 * Bins],
        _noiseGain = new float[2 * Bins],
        _phase = new float[2 * Bins];
    private readonly float[] _output = new float[4 * Bins],
        _source = new float[4 * Bins],
        _learnedPhase = new float[2 * model.Phase.Outputs];
    private readonly float[] _pitch = new float[PitchRing]; // of the frames, in Hz
    private readonly bool[] _voiced = new bool[PitchRing];

    private Action<ReadOnlySpan<short>> _sink = static _ => { };
    private uint _pulsePhase,
        _random;
    private int _sourceEnd,
        _frames,
        _length,
        _rest,
        _harmonics;
    private float _harmonicsScale;

    public int SamplesWritten { get; private set; }

    public void Start(int frames, bool endsInMark, uint seed, Action<ReadOnlySpan<short>> sink)
    {
        Array.Clear(_overlap);
        _pulsePhase = 0;
        _random = seed != 0 ? seed : 1u;
        _sourceEnd = 0;
        _frames = frames;
        _length = frames * Hop;
        _rest = endsInMark ? RestFrames * Hop : 0;
        _harmonics = 0;
        _harmonicsScale = 0.0f;
        SamplesWritten = 0;
        _sink = sink;
    }

    /// <summary>Lets go of the caller's callback.</summary>
    public void Stop() => _sink = static _ => { };

    public void SetPitch(int frame, float hertz, bool voiced)
    {
        _pitch[frame & (PitchRing - 1)] = hertz;
        _voiced[frame & (PitchRing - 1)] = voiced;
    }

    /// <summary>Makes the sound of <paramref name="count"/> frames from their coefficients.</summary>
    public void Run(int frame, ReadOnlySpan<float> coefficients, int count, bool last)
    {
        for (int k = 0; k < count; k += 2)
        {
            bool two = k + 1 < count,
                end = last && k + 2 >= count;
            int need = ((frame + k + (two ? 1 : 0)) * Hop) + (Window / 2);
            if (need > _length || end)
                need = _length;
            MakeSourceUntil(need);
            MakeFrames(frame + k, coefficients[(k * _coefficients)..], two ? 2 : 1);
        }
        if (!last)
            return;
        Emit(frame + count);
        Emit(frame + count + 1);
    }

    /// <summary>Extends the source rings to sample <paramref name="need"/>, from the centre of one frame to the next at a time.</summary>
    private void MakeSourceUntil(int need)
    {
        while (_sourceEnd < need)
        {
            int from = 0,
                to = 0,
                stop = Hop / 2; // before the first centre the pitch of frame 0 holds
            if (_sourceEnd >= Hop / 2)
            {
                from = (_sourceEnd - (Hop / 2)) / Hop;
                to = Math.Min(from + 1, _frames - 1);
                stop = ((from + 1) * Hop) + (Hop / 2);
            }
            stop = Math.Min(stop, need);
            MakeSource(from, to, _sourceEnd, stop);
            _sourceEnd = stop;
        }
    }

    /// <summary>
    /// Source samples between the centres of two frames: a pulse train with all harmonics up to 11 kHz at equal strength (the sum of
    /// sin(kx) in closed form), and white noise.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MakeSource(int from, int to, int start, int stop)
    {
        float f0 = _pitch[from & (PitchRing - 1)],
            f1 = _pitch[to & (PitchRing - 1)];
        int u0 = _voiced[from & (PitchRing - 1)] ? 1 : 0,
            u1 = _voiced[to & (PitchRing - 1)] ? 1 : 0;
        for (int s = start; s < stop; s++)
        {
            float w = ((s + (Hop / 2)) % Hop) * (1.0f / Hop),
                f = f0 + ((f1 - f0) * w),
                a = 0.0f;
            if (f < LowestPitch)
                f = LowestPitch;
            _pulsePhase += (uint)VoiceMath.Round(f * PhaseStepPerHertz) << 6;
            if ((u0 | u1) != 0)
            {
                int k = _harmonics;
                while (k < MostHarmonics && f * (k + 1) <= HighestHarmonic)
                    k++;
                while (k > 1 && f * k > HighestHarmonic)
                    k--;
                if (k != _harmonics)
                {
                    _harmonics = k;
                    _harmonicsScale = VoiceMath.ReciprocalSqrt(k) * SourceScale;
                }
                float half = VoiceMath.Sin(_pulsePhase >> 1);
                a =
                    half > 1e-3f
                        ? VoiceMath.Sin((uint)(((ulong)_pulsePhase * (uint)k) >> 1))
                            * VoiceMath.Sin((uint)(((ulong)_pulsePhase * (uint)(k + 1)) >> 1))
                            * VoiceMath.Reciprocal(half)
                        : (int)_pulsePhase * RadiansPerPhase * (k * (k + 1) / 2); // near a pulse: sin(x) as x
                a *= _harmonicsScale * (u0 + ((u1 - u0) * w));
            }
            _pulses[s & (Ring - 1)] = (short)VoiceMath.Round(a * 0.5f);
            _random = (_random * 1664525u) + 1013904223u;
            _noise[s & (Ring - 1)] = (short)((int)_random >> 16);
        }
    }

    /// <summary>The windowed source around a frame, reflected at both ends. Returns false when it is silent.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool Fill(short[] source, int frame, float gain, Span<float> to)
    {
        int any = 0,
            t = (frame * Hop) - (Window / 2);
        bool inside = t >= 0 && t + Window <= _length;
        to.Clear();
        to = to.Slice((Fourier.Size - Window) / 2, Window);
        for (int i = 0; i < Window; i++, t++)
        {
            int u = t;
            if (!inside)
            {
                if (u < 0)
                    u = -u;
                if (u >= _length)
                    u = (2 * (_length - 1)) - u;
                if (u < 0)
                    u = 0;
            }
            int v = source[u & (Ring - 1)];
            any |= v;
            to[i] = v * gain * WindowShape[i];
        }
        return any != 0;
    }

    /// <summary>Writes the 192 samples that a frame completes.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void Emit(int frame)
    {
        int count = 0,
            start = (frame * Hop) - (Window / 2);
        for (int i = 0; i < Hop; i++)
        {
            int s = start + i;
            if (s < 0 || s >= _length)
                continue;
            float r = 1.0f / 1.5f; // the squares of four overlapping windows add up to 1.5
            if (frame < 4 || frame > _frames) // near the ends fewer windows overlap
            {
                float sum = 0.0f;
                for (
                    int q = frame > 3 ? frame - 3 : 0;
                    q <= _frames && (q * Hop) - (Window / 2) <= s;
                    q++
                )
                {
                    int t = s - (q * Hop) + (Window / 2);
                    if (t < Window)
                        sum += WindowShape[t] * WindowShape[t];
                }
                r = sum > 1e-11f ? VoiceMath.Reciprocal(sum) : 0.0f;
            }
            int c =
                s >= _length - _rest
                    ? 0
                    : VoiceMath.Round(_overlap[i] * r * (_model.Gain * 32768.0f));
            _samples[count++] = (short)Math.Clamp(c, short.MinValue, short.MaxValue);
        }
        if (count > 0)
        {
            _sink(_samples.AsSpan(0, count));
            SamplesWritten += count;
        }
        _overlap.AsSpan(Hop).CopyTo(_overlap);
        _overlap.AsSpan(Window - Hop).Clear();
    }

    /// <summary>Makes one or two frames; two share each FFT.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MakeFrames(int frame, ReadOnlySpan<float> coefficients, int count)
    {
        MakeGains(coefficients, count);
        MakePhase(count);
        MakeSpectra(frame, count);
        OverlapAdd(frame, count);
    }

    /// <summary>From the coefficients, the harmonic and the noise gain of every bin, as logarithms. Fills _frame for MakePhase too.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MakeGains(ReadOnlySpan<float> coefficients, int count)
    {
        for (int r = 0; r < count; r++)
        {
            for (int k = 0; k < _coefficients; k++)
            {
                _frame[(r * _coefficients) + k] =
                    coefficients[(r * _coefficients) + k]
                    * _model.CoefficientLevel[k]
                    * _model.CoefficientScale;
            }
        }
        _layers.Run(_model.Harmonic, _frame, count, _coefficients, _harmonicGain, Bins);
        _layers.Run(
            _model.Noise,
            _frame.AsSpan(_model.Harmonic.Inputs),
            count,
            _coefficients,
            _noiseGain,
            Bins
        );
        if (count == 1)
            _harmonicGain.AsSpan(Bins).Clear();
        for (int r = 0; r < count; r++)
        {
            for (int k = 0; k < Bins; k++)
            {
                int at = (r * Bins) + k;
                float gain = _harmonicGain[at] + _model.HarmonicMean[k];
                _harmonicGain[at] =
                    gain > 6.0f ? 6.0f
                    : gain < -12.0f ? -12.0f
                    : gain;
                gain = _noiseGain[at] + _model.NoiseMean[k];
                _noiseGain[at] = gain > 6.0f ? 6.0f : gain;
            }
        }
    }

    /// <summary>Phase of the harmonics: PhaseGain x the minimum phase of their gains + PhaseOffset + a learned part below 4 kHz.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MakePhase(int count)
    {
        // The minimum phase: transform the log gains, keep the causal half, transform back.
        float[] a = _fourier.A,
            b = _fourier.B;
        _fourier.Join(_harmonicGain.AsSpan(0, Bins), default, _harmonicGain.AsSpan(Bins), default);
        for (int i = 0; i < Fourier.Size; i++)
        {
            float w =
                i is 0 or Fourier.Size / 2 ? 1.0f / Fourier.Size
                : i < Fourier.Size / 2 ? 2.0f / Fourier.Size
                : 0.0f;
            a[i] *= w;
            b[i] *= w;
        }
        _fourier.Forward();
        _fourier.Split(default, _phase.AsSpan(0, Bins), default, _phase.AsSpan(Bins));
        _layers.Run(
            _model.Phase,
            _frame.AsSpan(_model.Harmonic.Inputs + _model.Noise.Inputs),
            count,
            _coefficients,
            _learnedPhase,
            _learnedBins
        );
        for (int r = 0; r < count; r++)
        {
            for (int k = 0; k < Bins; k++)
            {
                int at = (r * Bins) + k;
                float learned = k < _learnedBins ? _learnedPhase[(r * _learnedBins) + k] : 0.0f;
                _phase[at] = (_phase[at] * _model.PhaseGain[k]) + _model.PhaseOffset[k] + learned;
            }
        }
    }

    /// <summary>Source times gains: the spectrum of each frame in _output.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MakeSpectra(int frame, int count)
    {
        float[] a = _fourier.A,
            b = _fourier.B;
        Span<float> pulseReal = _source.AsSpan(0, Bins),
            pulseImaginary = _source.AsSpan(Bins, Bins);
        Span<float> noiseReal = _source.AsSpan(2 * Bins, Bins),
            noiseImaginary = _source.AsSpan(3 * Bins, Bins);
        for (int r = 0; r < count; r++)
        {
            bool voiced = Fill(_pulses, frame + r, 2.0f / (SourceScale * 256.0f), a);
            Fill(_noise, frame + r, 1.0f / (32768.0f * 256.0f), b);
            _fourier.Forward();
            _fourier.Split(pulseReal, pulseImaginary, noiseReal, noiseImaginary);
            Span<float> real = _output.AsSpan(2 * r * Bins, Bins),
                imaginary = _output.AsSpan(((2 * r) + 1) * Bins, Bins);
            for (int k = 0; k < Bins; k++)
            {
                float noise = VoiceMath.Exp(_noiseGain[(r * Bins) + k]),
                    re = noise * noiseReal[k],
                    im = noise * noiseImaginary[k];
                if (voiced)
                {
                    float m = VoiceMath.Exp(_harmonicGain[(r * Bins) + k]);
                    (float s, float c) = VoiceMath.SinCos(_phase[(r * Bins) + k]);
                    s *= m;
                    c *= m;
                    re += (c * pulseReal[k]) - (s * pulseImaginary[k]);
                    im += (c * pulseImaginary[k]) + (s * pulseReal[k]);
                }
                real[k] = re;
                imaginary[k] = im;
            }
        }
        if (count == 1)
            _output.AsSpan(2 * Bins).Clear();
    }

    /// <summary>Back to samples, windowed and added to the overlap; writes out the samples that are complete.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void OverlapAdd(int frame, int count)
    {
        float[] a = _fourier.A,
            b = _fourier.B;
        _fourier.Join(
            _output.AsSpan(0, Bins),
            _output.AsSpan(Bins, Bins),
            _output.AsSpan(2 * Bins, Bins),
            _output.AsSpan(3 * Bins, Bins)
        );
        for (int r = 0; r < count; r++)
        {
            ReadOnlySpan<float> y = (r == 0 ? a : b).AsSpan((Fourier.Size - Window) / 2, Window);
            for (int i = 0; i < Window; i++)
                _overlap[i] += y[i] * WindowShape[i] * (1.0f / Fourier.Size);
            Emit(frame + r);
        }
    }

    private static float[] MakeWindow()
    {
        float[] window = new float[Window];
        for (int i = 0; i < Window; i++)
            window[i] =
                0.5f
                - (0.5f * VoiceMath.Sin((uint)((ulong)i * 4294967296ul / Window) + 0x40000000u));
        return window;
    }
}

using System.Buffers.Binary;

namespace Kanti.Tts.Engine;

/// <summary>A matrix, one byte per weight, with a scale and an offset per output.</summary>
internal sealed class Layer(
    sbyte[] weights,
    int start,
    int inputs,
    int outputs,
    float[] scale,
    float[] offset
)
{
    public int Inputs { get; } = inputs;

    public int Outputs { get; } = outputs;

    /// <summary>Row length in memory: the inputs, filled up with zeros to a multiple of 16.</summary>
    public int Stride { get; } = VoiceModel.Align(inputs);

    public float[] Scale { get; } = scale;

    public float[] Offset { get; } = offset;

    public ReadOnlySpan<sbyte> Row(int row) => weights.AsSpan(start + (row * Stride), Stride);
}

/// <summary>One block of the network: a filter over time for each channel, then two matrices.</summary>
internal sealed class Pass
{
    public required int Taps { get; init; }

    public required int Dilation { get; init; }

    /// <summary>For each tap a row of all channels.</summary>
    public required float[] Filter { get; init; }

    public required float[] FilterScale { get; init; }

    public required float[] Gain { get; init; }

    public required float[] Offset { get; init; }

    public required float[] OutputGain { get; init; }

    public required Layer Up { get; init; }

    public required Layer Down { get; init; }

    /// <summary>How many rows before and after a row the filter looks at.</summary>
    public int Reach => Taps / 2 * Dilation;
}

internal sealed record PassStack(Pass[] Passes, float[] Gain, int Channels);

/// <summary>The unpacked weights of a model, for all its voices. Nothing here changes after the constructor.</summary>
internal sealed class VoiceModel
{
    private const float LevelStep = -0.0288811325f; // a level k means 2^(-k/24)

    private readonly sbyte[] _matrices; // all 3-bit and 4-bit weights, one byte per weight

    public VoiceModel(ModelFile file)
    {
        sbyte[] small = new sbyte[file.ByteCount]; // 8-bit values, at the places the C version has them
        Dictionary<int, int> starts = []; // matrices: place in C to place in _matrices
        int size = 0;
        foreach (Segment s in file.Segments)
        {
            if (!s.IsPacked)
                continue;
            starts[s.At] = size;
            size += s.Rows * Align(s.Columns);
        }
        sbyte[] matrices = new sbyte[size];
        Unpack(file, small, matrices, starts);
        _matrices = matrices;

        Encoder = MakeStack(file.Encoder);
        Prosody = MakeStack(file.Prosody);
        Decoder = MakeStack(file.Decoder);
        Duration = MakeLayer(file.Duration);
        ProsodyInput = MakeLayer(file.ProsodyInput);
        Pitch = MakeLayer(file.Pitch);
        DecoderInput = MakeLayer(file.DecoderInput);
        Coefficients = MakeLayer(file.Coefficients);
        Harmonic = MakeLayer(file.Harmonic);
        Noise = MakeLayer(file.Noise);
        Phase = MakeLayer(file.Phase);

        const int bins = Fourier.Bins;
        HarmonicMean = Scaled(file.SpectrumMeansAt, bins, file.HarmonicMeanStep);
        NoiseMean = Scaled(file.SpectrumMeansAt + bins, bins, file.NoiseMeanStep);
        PhaseGain = Scaled(file.SpectrumMeansAt + (2 * bins), bins, file.PhaseGainStep);
        PhaseOffset = Scaled(file.SpectrumMeansAt + (3 * bins), bins, file.PhaseOffsetStep);
        CoefficientLevel =
        [
            .. Enumerable
                .Range(0, Coefficients.Outputs)
                .Select(k => Level(file.CoefficientLevelsAt + k)),
        ];
        Context = [.. small.AsSpan(file.ContextAt, file.ContextSteps.Length * Encoder.Channels)];
        EmbeddingScale =
        [
            .. Enumerable
                .Range(0, Text.Phoneme.Count)
                .Select(v => Level(file.EmbeddingLevelsAt + v) * file.EmbeddingScaleStep),
        ];
        EmbeddingStart = starts[file.EmbeddingAt];
        ContextSteps = file.ContextSteps;
        CoefficientScale = file.CoefficientScale;
        Gain = file.Gain;

        // Unpacking took 128 off every byte; a level is the byte as it was stored.
        float Level(int at) => VoiceMath.Exp((byte)(small[at] ^ -128) * LevelStep);

        float[] Scaled(int at, int count, float step)
        {
            float[] values = new float[count];
            for (int i = 0; i < count; i++)
                values[i] = small[at + i] * step;
            return values;
        }

        Layer MakeLayer(LayerSpec s)
        {
            float[] scale = new float[s.Outputs],
                offset = new float[s.Outputs];
            for (int o = 0; o < s.Outputs; o++)
            {
                scale[o] =
                    s.ScaleAt == LayerSpec.NoRowScales
                        ? s.ScaleStep
                        : Level(s.ScaleAt + o) * s.ScaleStep;
                offset[o] = s.OffsetStep != 0.0f ? small[s.OffsetAt + o] * s.OffsetStep : 0.0f;
            }
            WidestInput = Math.Max(WidestInput, Align(s.Inputs));
            // The 8-bit matrices are unpacked without padding, so their rows must need none.
            if (s.Bits == 8 && s.Inputs != Align(s.Inputs))
                throw new InvalidDataException(
                    "The model has an 8-bit matrix of an unknown shape."
                );
            return s.Bits == 8
                ? new Layer(
                    small[s.WeightsAt..(s.WeightsAt + (s.Outputs * s.Inputs))],
                    0,
                    s.Inputs,
                    s.Outputs,
                    scale,
                    offset
                )
                : new Layer(matrices, starts[s.WeightsAt], s.Inputs, s.Outputs, scale, offset);
        }

        PassStack MakeStack(StackSpec s)
        {
            Layer[] ups = [.. s.Up.Select(MakeLayer)],
                downs = [.. s.Down.Select(MakeLayer)];
            int channels = ups[0].Inputs;
            return new(
                [
                    .. s.Passes.Select(p => new Pass
                    {
                        // In the weights: tap scales, gains, offsets, output gains, taps.
                        Taps = p.Taps,
                        Dilation = p.Dilation,
                        FilterScale =
                        [
                            .. Enumerable
                                .Range(0, channels)
                                .Select(i => Level(p.At + i) * p.TapStep),
                        ],
                        Gain = Scaled(p.At + channels, channels, p.GainStep),
                        Offset = Scaled(p.At + (2 * channels), channels, p.OffsetStep),
                        OutputGain = Scaled(p.At + (3 * channels), channels, p.OutputStep),
                        // Stored channel by channel; the filter wants them tap by tap.
                        Filter =
                        [
                            .. Enumerable
                                .Range(0, channels * p.Taps)
                                .Select(i =>
                                    (float)
                                        small[
                                            p.At
                                                + (4 * channels)
                                                + (i % channels * p.Taps)
                                                + (i / channels)
                                        ]
                                ),
                        ],
                        Up = ups[p.Layer],
                        Down = downs[p.Layer],
                    }),
                ],
                Scaled(s.GainAt, channels, s.GainStep),
                channels
            );
        }
    }

    public PassStack Encoder { get; }

    public PassStack Prosody { get; }

    public PassStack Decoder { get; }

    public Layer Duration { get; }

    public Layer ProsodyInput { get; }

    public Layer Pitch { get; }

    public Layer DecoderInput { get; }

    public Layer Coefficients { get; }

    public Layer Harmonic { get; }

    public Layer Noise { get; }

    public Layer Phase { get; }

    public float[] HarmonicMean { get; }

    public float[] NoiseMean { get; }

    public float[] PhaseGain { get; }

    public float[] PhaseOffset { get; }

    public float[] CoefficientLevel { get; }

    public float CoefficientScale { get; }

    /// <summary>Loudness of the samples.</summary>
    public float Gain { get; }

    /// <summary>Row length of the widest matrix, padding included.</summary>
    public int WidestInput { get; private set; }

    /// <summary>Six rows that tell a symbol about its sentence; <see cref="Synthesizer"/> names them.</summary>
    public sbyte[] Context { get; }

    /// <summary>What a step of each of these rows is worth.</summary>
    public float[] ContextSteps { get; }

    public float[] EmbeddingScale { get; }

    private int EmbeddingStart { get; }

    public static int Align(int n) => (n + 15) & ~15;

    public ReadOnlySpan<sbyte> Embedding(int id) =>
        _matrices.AsSpan(EmbeddingStart + (id * Align(Encoder.Channels)), Encoder.Channels);

    /// <summary>Every value is a walk down a binary tree of adaptive probabilities, in one range-coded stream.</summary>
    private static void Unpack(
        ModelFile file,
        sbyte[] small,
        sbyte[] matrices,
        Dictionary<int, int> starts
    )
    {
        byte[] data = file.Weights;
        ushort[] tree = new ushort[1024];
        int position = 4;
        uint range = 0xFFFFFFFFu,
            code = BinaryPrimitives.ReadUInt32BigEndian(data);
        foreach (Segment s in file.Segments)
        {
            if (s.Fresh)
                Array.Fill(tree, (ushort)32768);
            sbyte[] to = s.IsPacked ? matrices : small;
            int start = s.IsPacked ? starts[s.At] : s.At,
                stride = s.IsPacked ? Align(s.Columns) : s.Columns;
            for (int r = 0; r < s.Rows; r++)
            {
                for (int i = 0; i < s.Columns; i++)
                    to[start + (r * stride) + i] = (sbyte)(Next(s.Bits) - (1 << (s.Bits - 1)));
            }
        }

        int Next(int bits)
        {
            int n = 1;
            for (int i = 0; i < bits; i++)
            {
                ref ushort fast = ref tree[2 * n],
                    slow = ref tree[(2 * n) + 1];
                uint split = (range >> 16) * (((uint)fast + slow) >> 1);
                if (code < split)
                {
                    range = split;
                    n *= 2;
                    fast += (ushort)((65535 - fast) >> 5);
                    slow += (ushort)((65535 - slow) >> 7);
                }
                else
                {
                    code -= split;
                    range -= split;
                    n = (2 * n) + 1;
                    fast -= (ushort)(fast >> 5);
                    slow -= (ushort)(slow >> 7);
                }
                while (range < 1u << 24)
                {
                    range <<= 8;
                    code = (code << 8) | data[position++];
                }
            }
            return n - (1 << bits);
        }
    }
}

using System.Text;

namespace SaySharp.Engine;

/// <summary>A stretch of the weights: place, rows, columns, bits, and whether the probabilities start afresh.</summary>
internal readonly record struct Segment(int At, int Rows, int Columns, int Bits, bool Fresh)
{
    /// <summary>
    /// Weights of up to 4 bits, which the C version keeps packed: they get a buffer of their own, with padded rows. The rest are
    /// single bytes at place At, the two 8-bit matrices among them.
    /// </summary>
    public bool IsPacked => Bits <= 4;
}

/// <summary>Places of a matrix, its row scales and its offsets in the weights. OffsetStep 0: no offsets.</summary>
internal readonly record struct LayerSpec(
    int WeightsAt,
    int ScaleAt,
    int OffsetAt,
    float ScaleStep,
    float OffsetStep,
    int Inputs,
    int Outputs,
    int Bits
)
{
    /// <summary>A ScaleAt that means every row has the scale ScaleStep.</summary>
    public const int NoRowScales = 0xFFFF;
}

/// <summary>Place and steps of the taps of a pass, their number and distance, and which matrices of the stack it uses.</summary>
internal readonly record struct PassSpec(
    int At,
    float TapStep,
    float GainStep,
    float OffsetStep,
    float OutputStep,
    int Taps,
    int Dilation,
    int Layer
);

/// <summary>A stack of passes with its matrices, and place and step of its last gains.</summary>
internal sealed record StackSpec(
    LayerSpec[] Up,
    LayerSpec[] Down,
    PassSpec[] Passes,
    int GainAt,
    float GainStep
);

/// <summary>
/// A model as it stands in its file: where each part of the network is in the unpacked weights, what one step of its whole numbers
/// is worth, and the packed weights. The properties are in the order of the file; tools/generate-tables.cs writes it.
/// </summary>
internal sealed class ModelFile
{
    /// <summary>Goes up with every change of the format. A model package and an engine that do not fit then say so.</summary>
    private const byte Version = 1;

    private ModelFile(BinaryReader file)
    {
        if (!file.ReadBytes(5).AsSpan().SequenceEqual("VOICE"u8))
            throw new InvalidDataException("This is not a model of SaySharp.");
        byte version = file.ReadByte();
        if (version != Version)
            throw new InvalidDataException(
                $"The model has format {version}, but this version of SaySharp reads format {Version}. Use the same version of both packages."
            );

        ByteCount = file.ReadInt32();
        Gain = file.ReadSingle();
        SpectrumMeansAt = file.ReadInt32();
        HarmonicMeanStep = file.ReadSingle();
        NoiseMeanStep = file.ReadSingle();
        PhaseGainStep = file.ReadSingle();
        PhaseOffsetStep = file.ReadSingle();
        CoefficientLevelsAt = file.ReadInt32();
        CoefficientScale = file.ReadSingle();
        EmbeddingAt = file.ReadInt32();
        EmbeddingLevelsAt = file.ReadInt32();
        EmbeddingScaleStep = file.ReadSingle();
        ContextAt = file.ReadInt32();
        ContextSteps = ReadList(file.ReadSingle);
        Segments = ReadList(() =>
            new Segment(
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadBoolean()
            )
        );
        Encoder = ReadStack();
        Prosody = ReadStack();
        Decoder = ReadStack();
        Duration = ReadLayer();
        ProsodyInput = ReadLayer();
        Pitch = ReadLayer();
        DecoderInput = ReadLayer();
        Coefficients = ReadLayer();
        Harmonic = ReadLayer();
        Noise = ReadLayer();
        Phase = ReadLayer();
        int length = file.ReadInt32();
        Weights = file.ReadBytes(length);
        if (Weights.Length != length)
            throw new EndOfStreamException();

        StackSpec ReadStack() =>
            new(
                ReadList(ReadLayer),
                ReadList(ReadLayer),
                ReadList(ReadPass),
                file.ReadInt32(),
                file.ReadSingle()
            );

        LayerSpec ReadLayer() =>
            new(
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadSingle(),
                file.ReadSingle(),
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadInt32()
            );

        PassSpec ReadPass() =>
            new(
                file.ReadInt32(),
                file.ReadSingle(),
                file.ReadSingle(),
                file.ReadSingle(),
                file.ReadSingle(),
                file.ReadInt32(),
                file.ReadInt32(),
                file.ReadInt32()
            );

        // A list is its length, then its items.
        T[] ReadList<T>(Func<T> read)
        {
            T[] items = new T[file.ReadUInt16()];
            for (int i = 0; i < items.Length; i++)
                items[i] = read();
            return items;
        }
    }

    /// <summary>Size of the unpacked weights in the C version, where all the places below point to.</summary>
    public int ByteCount { get; }

    public float Gain { get; }

    /// <summary>Four rows with a value for each bin: harmonic mean, noise mean, phase gain, phase offset.</summary>
    public int SpectrumMeansAt { get; }

    public float HarmonicMeanStep { get; }

    public float NoiseMeanStep { get; }

    public float PhaseGainStep { get; }

    public float PhaseOffsetStep { get; }

    public int CoefficientLevelsAt { get; }

    public float CoefficientScale { get; }

    public int EmbeddingAt { get; }

    public int EmbeddingLevelsAt { get; }

    public float EmbeddingScaleStep { get; }

    public int ContextAt { get; }

    public float[] ContextSteps { get; }

    public Segment[] Segments { get; }

    public StackSpec Encoder { get; }

    public StackSpec Prosody { get; }

    public StackSpec Decoder { get; }

    public LayerSpec Duration { get; }

    public LayerSpec ProsodyInput { get; }

    public LayerSpec Pitch { get; }

    public LayerSpec DecoderInput { get; }

    public LayerSpec Coefficients { get; }

    public LayerSpec Harmonic { get; }

    public LayerSpec Noise { get; }

    public LayerSpec Phase { get; }

    public byte[] Weights { get; }

    public static VoiceModel Read(Stream stream)
    {
        try
        {
            using BinaryReader file = new(stream, Encoding.UTF8, leaveOpen: true);
            return new(new ModelFile(file));
        }
        catch (Exception e)
            when (e
                    is EndOfStreamException
                        or ArgumentException
                        or IndexOutOfRangeException
                        or KeyNotFoundException
                        or OverflowException
            )
        {
            throw new InvalidDataException("The model file is damaged.", e);
        }
    }
}

namespace SaySharp;

/// <summary>The voice of Kanti Tiny, a model of 0.2 MB.</summary>
public static class TinyVoice
{
    private static readonly Lazy<SpeechModel> Loaded = new(Load);

    /// <summary>The model, for <see cref="SpeechVoice(SpeechModel)"/>. It is loaded at the first use and then shared.</summary>
    public static SpeechModel Model => Loaded.Value;

    private static SpeechModel Load()
    {
        using Stream file =
            typeof(TinyVoice).Assembly.GetManifestResourceStream("tiny.bin")
            ?? throw new InvalidOperationException("The model is missing from the assembly.");
        return SpeechModel.Load(file);
    }
}

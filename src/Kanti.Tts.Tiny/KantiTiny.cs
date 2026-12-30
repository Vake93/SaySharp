namespace Kanti.Tts;

/// <summary>The Kanti Tiny voice.</summary>
public static class KantiTiny
{
    private static readonly Lazy<KantiModel> Loaded = new(Load);

    /// <summary>The model, for <see cref="KantiVoice(KantiModel)"/>. It is loaded at the first use and then shared.</summary>
    public static KantiModel Model => Loaded.Value;

    private static KantiModel Load()
    {
        using Stream file = typeof(KantiTiny).Assembly.GetManifestResourceStream("kanti-tiny.bin")
            ?? throw new InvalidOperationException("The model is missing from the assembly.");
        return KantiModel.Load(file);
    }
}

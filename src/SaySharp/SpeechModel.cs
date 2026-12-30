using SaySharp.Engine;

namespace SaySharp;

/// <summary>
/// The weights of a voice. They come in a package of their own, which has a property for them, such as <c>TinyVoice.Model</c>.
/// </summary>
/// <remarks>A model never changes, so any number of voices on any threads can share it.</remarks>
public sealed class SpeechModel
{
    private SpeechModel(VoiceModel voice) => Voice = voice;

    internal VoiceModel Voice { get; }

    /// <summary>Reads a model file. The packages with the voices call this; a program only needs it for a file of its own.</summary>
    /// <param name="stream">The file, from its first byte. It is not closed.</param>
    /// <exception cref="InvalidDataException">This is no model file, it is damaged, or it needs another version of SaySharp.</exception>
    public static SpeechModel Load(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        return new(ModelFile.Read(stream));
    }
}

using SaySharp.Engine;
using SaySharp.Text;

namespace SaySharp;

/// <summary>
/// English text to speech with the voice of a model: 24 kHz mono, 16-bit samples.
/// </summary>
/// <remarks>
/// A voice keeps about 0.4 MB of working memory and is for one call at a time. Use one voice per thread to speak at the same time;
/// all voices of a model share its weights. A call does its work on the thread that makes it. A voice can be used again after a call has thrown
/// or was cancelled.
/// </remarks>
public sealed class SpeechVoice
{
    /// <summary>Samples per second.</summary>
    public const int SampleRate = 24000;

    private readonly Synthesizer _synthesizer;
    private readonly SpokenText _text = new();
    private int _busy;

    /// <summary>Makes a voice.</summary>
    /// <param name="model">The model from a voice package, such as <c>TinyVoice.Model</c>.</param>
    public SpeechVoice(SpeechModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        _synthesizer = new(model.Voice);
    }

    /// <summary>Seed of the noise in the voice. The same text and seed always give the same samples.</summary>
    public uint Seed { get; init; } = 0x5EED1234u;

    /// <summary>Speaks a text of any length and returns its samples.</summary>
    /// <param name="text">English text.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="ArgumentException">The text has nothing that can be spoken.</exception>
    /// <exception cref="InvalidOperationException">The voice is already speaking.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public short[] Synthesize(string text, CancellationToken cancellationToken = default)
    {
        List<short> samples = [];
        Synthesize(text, block => samples.AddRange(block), cancellationToken);
        return [.. samples];
    }

    /// <summary>Speaks a text of any length and hands over the samples as soon as they are made.</summary>
    /// <param name="text">English text.</param>
    /// <param name="onSamples">
    /// Gets up to 192 samples (8 ms) at a time, on the calling thread. The span is valid only until it returns: copy what you keep.
    /// What it throws comes out of this method.
    /// </param>
    /// <param name="cancellationToken">Stops the work. Samples already made have been handed over.</param>
    /// <exception cref="ArgumentException">The text has nothing that can be spoken.</exception>
    /// <exception cref="InvalidOperationException">The voice is already speaking, also when called from <paramref name="onSamples"/>.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    public void Synthesize(
        string text,
        Action<ReadOnlySpan<short>> onSamples,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(onSamples);
        if (Interlocked.Exchange(ref _busy, 1) != 0)
            throw new InvalidOperationException(
                "This voice is already speaking. Use one voice per thread."
            );
        try
        {
            bool spoken = false;
            _text.Read(
                text,
                (ids, offset) =>
                {
                    _synthesizer.Speak(ids, unchecked(Seed + offset), onSamples, cancellationToken);
                    spoken = true;
                }
            );
            if (!spoken)
                throw new ArgumentException(
                    "The text has nothing that can be spoken.",
                    nameof(text)
                );
        }
        finally
        {
            Volatile.Write(ref _busy, 0);
        }
    }

    /// <summary>
    /// Speaks a text into a WAV file. A file that is already there is replaced only when the speech is complete. The file is written as
    /// <paramref name="path"/> + ".part" first.
    /// </summary>
    /// <param name="text">English text.</param>
    /// <param name="path">The file to write.</param>
    /// <param name="cancellationToken">Stops the work.</param>
    /// <exception cref="ArgumentException">The text has nothing that can be spoken, or the path is empty.</exception>
    /// <exception cref="InvalidOperationException">The voice is already speaking.</exception>
    /// <exception cref="OperationCanceledException">The work was cancelled.</exception>
    /// <exception cref="IOException">The file cannot be written.</exception>
    /// <exception cref="UnauthorizedAccessException">The path may not be written to.</exception>
    public void SaveWav(string text, string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        short[] samples = Synthesize(text, cancellationToken);
        string part = path + ".part";
        try
        {
            using (FileStream file = File.Create(part))
                WavFile.Write(file, samples);
            File.Move(part, path, overwrite: true);
        }
        catch
        {
            File.Delete(part);
            throw;
        }
    }
}

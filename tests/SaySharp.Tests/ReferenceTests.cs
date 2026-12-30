using SaySharp.Text;

namespace SaySharp.Tests;

/// <summary>Every sample must be the one the C version makes.</summary>
public abstract class SoundReferenceTests(int part)
{
    private const int Parts = 4;

    [Fact]
    public void SentencesMatchSampleForSample()
    {
        string[] texts = Reference.Read("sentences.txt"),
            expected = Reference.Read("sentences.expected.txt");
        Assert.Equal(50, texts.Length);
        SpeechVoice voice = new(TinyVoice.Model);
        foreach (int i in Reference.Part(part, Parts, texts.Length))
        {
            (int samples, uint sum) = Reference.Speak(voice, texts[i]);
            string actual = $"{i + 1} {samples} {sum}";
            Assert.True(
                expected[i] == actual,
                $"Line {i + 1}: {texts[i]}\nC: {expected[i]}, here: {actual}"
            );
        }
    }

    // Lines 61 and 62 are questions, some of which end low. Lines 63 and 64 are sentences too long to be spoken in one piece.
    [Fact]
    public void VariedTextsAndSeedsMatchSampleForSample()
    {
        string[] texts = Reference.Read("sounds.txt"),
            expected = Reference.Read("sounds.expected.txt");
        Assert.Equal(64, texts.Length);
        foreach (int i in Reference.Part(part, Parts, texts.Length))
        {
            SpeechVoice voice = new(TinyVoice.Model) { Seed = 1u + ((uint)i * 1000003u) };
            (int samples, uint sum) = Reference.Speak(voice, texts[i]);
            string actual = $"{samples} {sum}";
            Assert.True(
                expected[i] == actual,
                $"Line {i + 1}: {texts[i]}\nC: {expected[i]}, here: {actual}"
            );
        }
    }
}

public sealed class SoundReferenceTests0() : SoundReferenceTests(0);

public sealed class SoundReferenceTests1() : SoundReferenceTests(1);

public sealed class SoundReferenceTests2() : SoundReferenceTests(2);

public sealed class SoundReferenceTests3() : SoundReferenceTests(3);

public sealed class SeedReferenceTests
{
    // The noise generator gets the seed plus where the piece starts, 1 here. This sum wraps to 0, which C replaces by 1.
    [Fact]
    public void SeedThatWrapsToZeroMatches() =>
        Assert.Equal(
            (19968, 562683240u),
            Reference.Speak(new SpeechVoice(TinyVoice.Model) { Seed = uint.MaxValue }, "Hello.")
        );
}

public sealed class PhonemeReferenceTests
{
    [Fact]
    public void PhonemesMatch()
    {
        string[] texts = Reference.Read("texts.txt"),
            expected = Reference.Read("texts.expected.txt");
        Assert.Equal(3000, texts.Length);
        SpokenText reader = new();
        for (int i = 0; i < texts.Length; i++)
        {
            uint sum = 2166136261u;
            ReadOnlySpan<byte> ids = reader.GetPhonemes(texts[i]);
            foreach (byte id in ids)
                sum = Reference.Add(sum, id);
            Assert.True(expected[i] == $"{ids.Length} {sum}", $"Line {i + 1}: {texts[i]}");
        }
    }
}

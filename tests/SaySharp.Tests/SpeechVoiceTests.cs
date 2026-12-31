using System.Runtime.InteropServices;

namespace SaySharp.Tests;

public sealed class SpeechVoiceTests
{
    private readonly SpeechVoice _voice = new(TinyVoice.Model);

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("The cafe is open.", "The café is open.", "The cafe\u0301 is open.")]
    [InlineData("A naive approach.", "A naïve approach.", "A nai\u0308ve approach.")]
    [InlineData("I like Beyonce.", "I like Beyoncé.", "I like Beyonce\u0301.")]
    [InlineData("The eclair.", "The éclair.", "The e\u0301clair.")]
    [InlineData("D'Avila.", "D'Ávila.", "D'A\u0301vila.")]
    [InlineData("Your coffee is ready.", "Your coffee is ready", " Your coffee is ready ")]
    [InlineData("Is it late?", "Is it late? ")]
    [InlineData("Hello!", "\"Hello!\"")]
    [InlineData("First the coffee,", "First the coffee, ")]
    [InlineData("Please call the Dr.", "Please call the Dr")]
    [InlineData("Version one point two point three is ready.", "Version 1.2.3 is ready.")]
    public void SoundsTheSame(string text, params string[] others)
    {
        short[] expected = _voice.Synthesize(text, Cancellation);
        foreach (string other in others)
            Assert.Equal(expected, _voice.Synthesize(other, Cancellation));
    }

    [Theory]
    [InlineData("Your coffee is ready.")]
    [InlineData("Is it late?")]
    [InlineData("First the coffee,")]
    public void EndsInSilence(string text) =>
        Assert.All(_voice.Synthesize(text, Cancellation)[^1344..], s => Assert.Equal(0, s));

    [Theory]
    [InlineData("")]
    [InlineData("  \r\n\t ")]
    [InlineData("…")]
    [InlineData("你好")]
    [InlineData("\0")]
    public void RefusesTextWithNothingToSay(string text)
    {
        Assert.Throws<ArgumentException>("text", () => _voice.Synthesize(text, Cancellation));
        Assert.NotEmpty(_voice.Synthesize("Still works.", Cancellation));
    }

    [Fact]
    public void RefusesNull() =>
        Assert.Throws<ArgumentNullException>("text", () => _voice.Synthesize(null!, Cancellation));

    [Fact]
    public void RefusesASecondCallWhileSpeaking()
    {
        Assert.Throws<InvalidOperationException>(() =>
            _voice.Synthesize("One.", _ => _voice.Synthesize("Two.", Cancellation), Cancellation)
        );
        Assert.NotEmpty(_voice.Synthesize("Still works.", Cancellation));
    }

    [Fact]
    public void StopsWhenCancelled()
    {
        using CancellationTokenSource source = new();
        int blocks = 0;
        Assert.Throws<OperationCanceledException>(() =>
            _voice.Synthesize(
                "This sentence is long enough to be stopped on the way.",
                _ =>
                {
                    blocks++;
                    source.Cancel();
                },
                source.Token
            )
        );
        Assert.InRange(blocks, 1, 20);
        Assert.Equal(
            new SpeechVoice(TinyVoice.Model).Synthesize("Still works.", Cancellation),
            _voice.Synthesize("Still works.", Cancellation)
        );
    }

    [Fact]
    public void VoicesCanSpeakAtTheSameTime()
    {
        const string text = "Two voices share the same weights.";
        short[] expected = _voice.Synthesize(text, Cancellation);
        Parallel.For(
            0,
            4,
            _ =>
                Assert.Equal(
                    expected,
                    new SpeechVoice(TinyVoice.Model).Synthesize(text, Cancellation)
                )
        );
    }

    [Fact]
    public void WritesAWavFile()
    {
        string folder = Directory.CreateTempSubdirectory("saysharp").FullName,
            path = Path.Combine(folder, "out.wav");
        try
        {
            File.WriteAllText(path, "old");
            Assert.Throws<ArgumentException>("text", () => _voice.SaveWav("", path, Cancellation));
            Assert.Equal("old", File.ReadAllText(path));

            _voice.SaveWav("Hello.", path, Cancellation);
            byte[] wav = File.ReadAllBytes(path);
            short[] samples = _voice.Synthesize("Hello.", Cancellation);
            // The header of the C version's file: 39,972 bytes follow, PCM, 1 channel, 24,000 Hz, 48,000 bytes/s, 2 bytes, 16 bits.
            byte[] header =
            [
                .. "RIFF"u8,
                36,
                156,
                0,
                0,
                .. "WAVEfmt "u8,
                16,
                0,
                0,
                0,
                1,
                0,
                1,
                0,
                192,
                93,
                0,
                0,
                128,
                187,
                0,
                0,
                2,
                0,
                16,
                0,
                .. "data"u8,
                0,
                156,
                0,
                0,
            ];
            Assert.Equal(header, wav[..44]);
            Assert.Equal(MemoryMarshal.AsBytes<short>(samples).ToArray(), wav[44..]);
            Assert.Equal([path], Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

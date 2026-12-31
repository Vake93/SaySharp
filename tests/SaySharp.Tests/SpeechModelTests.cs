namespace SaySharp.Tests;

public sealed class SpeechModelTests
{
    private static byte[] File
    {
        get
        {
            using Stream stream = typeof(TinyVoice).Assembly.GetManifestResourceStream("tiny.bin")!;
            byte[] file = new byte[stream.Length];
            stream.ReadExactly(file);
            return file;
        }
    }

    [Fact]
    public void TheModelIsLoadedOnce() => Assert.Same(TinyVoice.Model, TinyVoice.Model);

    [Fact]
    public void AFileFromAnyStreamGivesTheSameVoice()
    {
        SpeechVoice voice = new(SpeechModel.Load(new MemoryStream(File)));
        Assert.Equal(
            Reference.Speak(new SpeechVoice(TinyVoice.Model), "Hello."),
            Reference.Speak(voice, "Hello.")
        );
    }

    [Fact]
    public void AnotherFormatSaysThatThePackagesDoNotFit()
    {
        byte[] file = [.. File];
        file[5]++; // the version of the format
        Assert.Contains("same version", Fail(file).Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(1000)]
    [InlineData(100_000)]
    public void AShortFileIsRefused(int length) => Fail(File[..length]);

    [Fact]
    public void AnotherKindOfFileIsRefused() => Fail([.. "RIFF, and more"u8]);

    private static InvalidDataException Fail(byte[] file) =>
        Assert.Throws<InvalidDataException>(() => SpeechModel.Load(new MemoryStream(file)));
}

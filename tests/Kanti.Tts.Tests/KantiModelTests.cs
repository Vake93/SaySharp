namespace Kanti.Tts.Tests;

public sealed class KantiModelTests
{
    [Fact]
    public void TheModelIsLoadedOnce() => Assert.Same(KantiTiny.Model, KantiTiny.Model);

    [Fact]
    public void AFileFromAnyStreamGivesTheSameVoice()
    {
        KantiVoice voice = new(KantiModel.Load(new MemoryStream(File)));
        Assert.Equal(
            Reference.Speak(new KantiVoice(KantiTiny.Model), "Hello."),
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

    private static byte[] File
    {
        get
        {
            using Stream stream = typeof(KantiTiny).Assembly.GetManifestResourceStream(
                "kanti-tiny.bin"
            )!;
            byte[] file = new byte[stream.Length];
            stream.ReadExactly(file);
            return file;
        }
    }

    private static InvalidDataException Fail(byte[] file) =>
        Assert.Throws<InvalidDataException>(() => KantiModel.Load(new MemoryStream(file)));
}

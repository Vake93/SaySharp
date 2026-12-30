using System.Text;

namespace Kanti.Tts.Tests;

/// <summary>Texts and what the C version makes of them. tools/reference.c says how the expected results were made.</summary>
internal static class Reference
{
    // Not File.ReadAllLines: the texts have other line-break characters inside.
    public static string[] Read(string name) =>
        Encoding
            .UTF8.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Data", name)))
            .TrimEnd('\n')
            .Split('\n');

    public static uint Add(uint sum, byte value) => (sum ^ value) * 16777619u;

    public static (int Samples, uint Sum) Speak(KantiVoice voice, string text)
    {
        uint sum = 2166136261u;
        int count = 0;
        voice.Synthesize(
            text,
            block =>
            {
                count += block.Length;
                foreach (short sample in block)
                    sum = Add(Add(sum, (byte)sample), (byte)(sample >> 8));
            },
            TestContext.Current.CancellationToken
        );
        return (count, sum);
    }

    /// <summary>The rows of one part, 0 to parts - 1: xUnit runs classes side by side, so long lists are cut into parts.</summary>
    public static IEnumerable<int> Part(int part, int parts, int count) =>
        Enumerable.Range(0, count).Where(i => i % parts == part);
}

using System.Text;
using SaySharp.Text;

namespace SaySharp.Tests;

public sealed class SpokenTextTests
{
    private readonly SpokenText _reader = new();

    [Theory]
    [InlineData("Please close the gate behind you. ", 200)] // C stops after 28 of these
    [InlineData("The train leaves from platform six, ", 200)]
    public void SpeaksLongTextInFull(string sentence, int count)
    {
        List<byte> one = ReadPieces(sentence).Phonemes;
        (List<byte> all, int pieces) = ReadPieces(
            string.Concat(Enumerable.Repeat(sentence, count))
        );
        Assert.True(pieces > 10);
        Assert.Equal(Enumerable.Repeat(one, count).SelectMany(ids => ids), all);
    }

    [Fact]
    public void SplitsLongTextBehindASentence()
    {
        // Commas and spaces would fit more into each piece, but sentence ends come first.
        _reader.Read(
            string.Concat(
                Enumerable.Repeat(
                    "First the coffee, then the tea, then the milk, the sugar, the bread, the jam, and the eggs. ",
                    40
                )
            ),
            (ids, _) => Assert.Equal(Phoneme.Dot, ids[^2])
        );
    }

    [Theory]
    [InlineData("gate ")] // no marks
    [InlineData("gate")] // no spaces
    [InlineData("7")] // one endless number
    [InlineData("é")]
    [InlineData("- ")] // almost nothing to say
    [InlineData("Dr. ")]
    public void ReachesTheEndOfAnyLongText(string part)
    {
        (List<byte> all, _) = ReadPieces(string.Concat(Enumerable.Repeat(part, 5000)) + " Hello!");
        Assert.Equal(ReadPieces("Hello!").Phonemes, all[^ReadPieces("Hello!").Phonemes.Count..]);
    }

    [Fact]
    public void ReadsAnything()
    {
        Random random = new(20261230);
        string[] bits =
        [
            "a",
            "I",
            "s",
            "st",
            "St",
            "'",
            "’",
            ".",
            " ",
            " ",
            "-",
            "–",
            "0",
            "1",
            "7",
            "20",
            "000",
            ",",
            "$",
            "£",
            "€",
            "%",
            "/",
            ":",
            "(",
            ")",
            "+",
            "#",
            "=",
            "é",
            "\u0301",
            "°",
            "Ü",
            "ß",
            "中",
            "😀",
            "\ud800",
            "\0",
            "\n",
            "X",
            "V",
            "II",
            "am",
            "pm",
            "Sat",
            "May",
            "lives",
            "read",
            "o'",
            "n't",
            "the ",
            "K",
            "x",
            "km",
        ];
        for (int i = 0; i < 40_000; i++)
        {
            StringBuilder text = new();
            for (int n = random.Next(1, 25); n > 0; n--)
                text.Append(
                    random.Next(8) == 0
                        ? ((char)random.Next(1, 0x3000)).ToString()
                        : bits[random.Next(bits.Length)]
                );
            Exception? thrown = Record.Exception(() => ReadPieces(text.ToString()));
            Assert.True(thrown is null, $"{thrown}\n{text}");
        }
    }

    /// <summary>The phonemes of all pieces, without edge symbols and spaces.</summary>
    private (List<byte> Phonemes, int Pieces) ReadPieces(string text)
    {
        List<byte> all = [];
        int pieces = 0;
        _reader.Read(
            text,
            (ids, _) =>
            {
                pieces++;
                Assert.InRange(ids.Length, 3, 256);
                foreach (byte id in ids)
                {
                    if (id > Phoneme.Space)
                        all.Add(id);
                }
            }
        );
        return (all, pieces);
    }
}

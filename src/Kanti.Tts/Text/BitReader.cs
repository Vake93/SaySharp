namespace Kanti.Tts.Text;

/// <summary>Reads the bit streams of the dictionary and the spelling rules, from the top bit down.</summary>
internal ref struct BitReader(ReadOnlySpan<byte> data, int position)
{
    // The code books of Tables.WxBooks. NodeBook, LeafBook, FixBook and PhonemeBook are each the first of a run of books, and
    // the reader picks one of the run by what came before.
    public const int NodeBook = 0,
        LeafBook = 2,
        LetterBook = 4,
        FirstBook = 5,
        NextBook = 6,
        FixBook = 7,
        PhonemeBook = 9;

    private readonly ReadOnlySpan<byte> _data = data;
    private int _position = position;
    private int _bit;

    /// <summary>The next 17 or more bits.</summary>
    public readonly uint Peek() =>
        (
            ((uint)_data[_position] << 24)
            | ((uint)_data[_position + 1] << 16)
            | ((uint)_data[_position + 2] << 8)
        ) << _bit;

    public void Move(int bits)
    {
        bits += _bit;
        _position += bits >> 3;
        _bit = bits & 7;
    }

    /// <summary>The next symbol, in a canonical Huffman code of at most 15 bits.</summary>
    public int Symbol(int book)
    {
        // A book: the number of code lengths, the count of codes for each length, then the symbols, shortest code first.
        ReadOnlySpan<byte> table = Tables.WxBooks[Tables.WxBookAt[book]..];
        int symbols = table[0] + 1,
            length = 0;
        uint w = Peek(),
            code = 0;
        while (true)
        {
            code = (code * 2) + (w >> 31);
            w <<= 1;
            uint count = table[++length];
            if (code < count)
                break;
            code -= count;
            symbols += (int)count;
        }
        Move(length);
        return table[symbols + (int)code];
    }
}

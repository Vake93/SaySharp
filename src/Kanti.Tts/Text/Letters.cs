namespace Kanti.Tts.Text;

/// <summary>Questions about single letters of UTF-8 text. The text has zeros behind its end, as a C string has.</summary>
internal static class Letters
{
    // U+00C0..U+00FF: the plain letter below the accent; a dot where there is none.
    private static ReadOnlySpan<byte> Latin1 =>
        "AAAAAA.CEEEEIIII.NOOOOO..UUUUY..aaaaaa.ceeeeiiii.nooooo..uuuuy.y"u8;

    public static bool IsAlpha(byte c) =>
        c is (>= (byte)'a' and <= (byte)'z') or (>= (byte)'A' and <= (byte)'Z');

    public static bool IsUpper(byte c) => c is >= (byte)'A' and <= (byte)'Z';

    public static bool IsLower(byte c) => c is >= (byte)'a' and <= (byte)'z';

    public static bool IsDigit(byte c) => c is >= (byte)'0' and <= (byte)'9';

    public static bool IsSpace(byte c) => c is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n';

    public static bool IsWordCharacter(byte c) => IsAlpha(c) || IsDigit(c) || c == '\'';

    public static byte ToLower(byte c) => IsUpper(c) ? (byte)(c + 32) : c;

    public static bool IsVowel(byte c) =>
        ToLower(c) is (byte)'a' or (byte)'e' or (byte)'i' or (byte)'o' or (byte)'u';

    /// <summary>The letter at p without its accent, or 0 when there is no letter.</summary>
    public static byte WordLetter(ReadOnlySpan<byte> text, int p)
    {
        if (IsAlpha(text[p]))
            return text[p];
        if (text[p] != 0xC3 || (text[p + 1] & 0xC0) != 0x80)
            return 0;
        byte c = Latin1[text[p + 1] & 63];
        return c == '.' ? (byte)0 : c;
    }

    /// <summary>U+0300..U+036F, as in an i followed by a combining diaeresis.</summary>
    public static bool IsCombiningMark(ReadOnlySpan<byte> text, int p)
    {
        byte c = text[p];
        if (c is not (0xCC or 0xCD))
            return false;
        byte b = text[p + 1];
        return b >= 0x80 && b <= (c == 0xCC ? 0xBF : 0xAF);
    }

    /// <summary>The position behind the letter at p and the combining marks on it.</summary>
    public static int AfterLetter(ReadOnlySpan<byte> text, int p)
    {
        p += text[p] < 128 ? 1 : 2;
        while (IsCombiningMark(text, p))
            p += 2;
        return p;
    }

    /// <summary>The length of the zero-terminated word at the start of the span.</summary>
    public static int Length(ReadOnlySpan<byte> word)
    {
        int n = word.IndexOf((byte)0);
        return n < 0 ? word.Length : n;
    }
}

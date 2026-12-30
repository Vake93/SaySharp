using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>
/// Phonemes of one lower-case word: a packed dictionary, regular endings, and the spelling rules.
/// Words are zero-terminated, as in the C version.
/// </summary>
internal static class WordReader
{
    /// <summary>Only this many letters of a word are read.</summary>
    public const int MaxLetters = 30;

    /// <summary>Bytes for a word of MaxLetters, zero-terminated, with a few to spare.</summary>
    public const int WordSize = 34;

    /// <summary>The most phonemes a word can have, as in C.</summary>
    public const int MaxPhonemes = 48;

    /// <summary>
    /// The most phonemes an ending adds. A stem is read with this much less capacity, so that the sounds of its ending can be
    /// added without a check.
    /// </summary>
    public const int EndingRoom = 4;

    private const int MaxFixes = 12;

    // The regular endings, in the order they are tried.
    private enum Ending
    {
        S,
        Ed,
        Ing,
        Er,
        Est,
        Ly,
        Ness,
        Ment,
        Ful,
        Less,
    }

    /// <summary>
    /// Phonemes of a word in the dictionary, or 0. The words themselves are not stored: a hash names the group (about 32 words)
    /// and a check number names the word. A group is the check numbers in rising order (Golomb-Rice differences), then the
    /// entries in the same order.
    /// </summary>
    /// <remarks>
    /// An entry holds either corrections to the spelling rules or all phonemes of its word, each list closed by a 0. It starts
    /// with a 0 when it holds phonemes. Entries differ in size, so all in front of the word's are decoded too.
    /// </remarks>
    public static int Look(ReadOnlySpan<byte> w, Span<byte> output, int capacity)
    {
        int length = Letters.Length(w),
            at = -1; // at: the place of the word in its group
        uint hash = Tables.WxSeed; // FNV-1a, then mixed with the salt of the group
        for (int i = 0; i < length; i++)
            hash = (hash ^ w[i]) * 16777619u;
        int group = (int)(((hash >> 16) * Tables.WxGroups) >> 16);
        hash ^= Tables.WxSalt[group] * 0x9E3779B1u;
        hash ^= hash >> 15;
        hash *= 0x85EBCA6Bu;
        hash >>= 32 - Tables.WxCheck;
        BitReader bits = new(Tables.WxDict, Tables.WxDictAt[group]);
        int count = Tables.WxCount[group];
        uint check = 0;
        for (int i = 0; i < count; i++)
        {
            uint v;
            while ((v = bits.Peek()) >> 31 != 0)
            {
                check += 1u << Tables.WxRice;
                bits.Move(1);
            }
            check += v >> (31 - Tables.WxRice); // the 0 that ends the count, then the low bits
            bits.Move(1 + Tables.WxRice);
            if (check == hash)
                at = i;
            else if (check > hash && at < 0)
                return 0;
        }
        if (at < 0)
            return 0;

        Span<SpellingFix> fixes = stackalloc SpellingFix[MaxFixes];
        for (; ; at--)
        {
            int c = bits.Symbol(BitReader.FirstBook),
                n = 0;
            if (c != 0) // corrections to the spelling rules
            {
                int i = length;
                // c: (c + 1) / 2 letters before the previous correction (at first, the end of the word); its low bit picks
                // the book of the sound.
                for (; c != 0; c = bits.Symbol(BitReader.NextBook))
                {
                    int sound = bits.Symbol(BitReader.FixBook + (c & 1));
                    i -= (c + 1) >> 1;
                    if (n < MaxFixes && i >= 0)
                        fixes[n++] = new((byte)i, (byte)sound);
                }
                if (at > 0)
                    continue;
                // Anything but plain letters is a false match.
                return w[..length].ContainsAnyExceptInRange((byte)'a', (byte)'z')
                    ? 0
                    : SpellingRules.Read(w, length, fixes[..n], output, capacity);
            }
            int book = 0; // all phonemes; the book depends on the sound before
            while ((c = bits.Symbol(BitReader.PhonemeBook + book)) != 0)
            {
                if (n < capacity)
                    output[n++] = (byte)c;
                book =
                    c is P.Stress1 or P.Stress2 ? 1
                    : c == P.Long || P.IsVowel(c) ? 2
                    : 0;
            }
            if (at == 0)
                return n;
        }
    }

    /// <summary>
    /// Phonemes of a word: dictionary, regular ending of a dictionary word (also two: research-er-s), then the spelling rules.
    /// </summary>
    /// <param name="w">The word, zero-terminated.</param>
    /// <param name="output">Receives the phonemes.</param>
    /// <param name="capacity">How many may be written.</param>
    /// <param name="depth">Above 0 for a stem: then the answer is 0 when the dictionary does not help.</param>
    public static int Read(ReadOnlySpan<byte> w, Span<byte> output, int capacity, int depth = 0)
    {
        int length = Letters.Length(w),
            n;
        if (length < 9 || w[length - 2] != '\'') // not "somebody's"
        {
            n = Look(w, output, capacity);
            if (n != 0)
                return n;
        }
        length = Math.Min(length, MaxLetters);
        int apostrophe = w[..length].IndexOf((byte)'\'');
        if (apostrophe >= 0)
            return ReadContraction(w, length, apostrophe, output, capacity);
        n = ReadWithEnding(w, length, output, capacity, depth);
        if (n == 0)
            n = ReadWithPrefix(w, length, output, capacity, depth);
        if (n != 0 || depth > 0)
            return n;
        int plain = w[..length].IndexOfAnyExceptInRange((byte)'a', (byte)'z');
        return SpellingRules.Read(w, plain < 0 ? length : plain, [], output, capacity);
    }

    /// <summary>John's, it'll, who'd, could've, isn't.</summary>
    private static int ReadContraction(
        ReadOnlySpan<byte> w,
        int length,
        int apostrophe,
        Span<byte> output,
        int capacity
    )
    {
        Span<byte> stem = stackalloc byte[WordSize];
        stem.Clear();
        byte c = w[apostrophe + 1];
        if (apostrophe == 1 && length > 4 && w[0] == 'o' && w[3] != '\'') // O'Brien
        {
            output[0] = P.O;
            output[1] = P.Uh;
            return 2 + Read(w[2..], output[2..], capacity - 2);
        }
        if (c == 't' && w[length - 1] == 's') // don'ts
        {
            w[..(length - 1)].CopyTo(stem);
            return P.AppendPlural(output, Read(stem, output, capacity - 2), capacity);
        }
        w[..apostrophe].CopyTo(stem);
        if (c == 't' && apostrophe > 2 && stem[apostrophe - 1] == 'n')
            stem[apostrophe - 1] = 0;
        if (apostrophe == 0)
            return 0;
        int n = Read(stem, output, capacity - EndingRoom);
        if (n == 0 || c is (byte)'m' or 0)
            return n;
        if (c == 's')
            return P.AppendPlural(output, n, capacity);
        bool vowel = P.IsVowel(output[n - 1]) || output[n - 1] == P.Long;
        switch (c)
        {
            case (byte)'d':
                if (!vowel)
                    output[n++] = P.Schwa;
                output[n++] = P.D;
                return n;
            case (byte)'r':
                output[n++] = P.Er;
                return n;
            case (byte)'t':
                output[n++] = P.Schwa;
                output[n++] = P.N;
                output[n++] = P.T;
                return n;
            default:
                if (!vowel)
                    output[n++] = P.Schwa;
                output[n++] =
                    c == 'l' ? P.L
                    : c == 'v' ? P.V
                    : P.T;
                return n;
        }
    }

    private static ReadOnlySpan<byte> Spelling(Ending ending) =>
        ending switch
        {
            Ending.S => "s"u8,
            Ending.Ed => "ed"u8,
            Ending.Ing => "ing"u8,
            Ending.Er => "er"u8,
            Ending.Est => "est"u8,
            Ending.Ly => "ly"u8,
            Ending.Ness => "ness"u8,
            Ending.Ment => "ment"u8,
            Ending.Ful => "ful"u8,
            _ => "less"u8,
        };

    // Not for s and ed: their sound depends on the sound before.
    private static ReadOnlySpan<byte> Sound(Ending ending) =>
        ending switch
        {
            Ending.Ing => [P.Ih, P.Ng],
            Ending.Er => [P.Er],
            Ending.Est => [P.IhBar, P.S, P.T],
            Ending.Ly => [P.L, P.I],
            Ending.Ness => [P.N, P.Schwa, P.S],
            Ending.Ment => [P.M, P.Schwa, P.N, P.T],
            Ending.Ful => [P.F, P.Uh, P.L],
            Ending.Less => [P.L, P.Schwa, P.S],
            _ => [],
        };

    /// <summary>An ending behind a dictionary word: s ed ing er est ly ness ment ful less.</summary>
    private static int ReadWithEnding(
        ReadOnlySpan<byte> w,
        int length,
        Span<byte> output,
        int capacity,
        int depth
    )
    {
        Span<byte> s = stackalloc byte[WordSize];
        for (Ending ending = Ending.S; ending <= Ending.Less; ending++)
        {
            ReadOnlySpan<byte> spelling = Spelling(ending);
            int i = length - spelling.Length,
                n = 0;
            if (
                i < (ending == Ending.S ? 2 : 3)
                || !w[..length].EndsWith(spelling)
                || (ending == Ending.S && w[i - 1] == 's')
            )
                continue;
            for (int attempt = 0; attempt < 4 && n == 0; attempt++) // love-d, wait-ed, stop-p-ed, carr-i-ed
            {
                s.Clear();
                w[..i].CopyTo(s);
                if (!TryStem(s, i, ending, attempt))
                    continue;
                n =
                    depth < 2
                        ? Read(s, output, capacity - EndingRoom, depth + 1)
                        : Look(s, output, capacity - EndingRoom);
            }
            if (n == 0)
                continue;
            if (ending == Ending.S)
                return P.AppendPlural(output, n, capacity);
            if (ending == Ending.Ed)
                return P.AppendPast(output, n, capacity);
            if (ending == Ending.Ly && output[n - 1] == P.L)
                n--;
            if (
                ending is Ending.Ing or Ending.Er or Ending.Est
                && (output[n - 1] == P.Er || (n > 1 && output[n - 2] == P.Er3))
            )
            {
                output[n++] = P.R; // offer-ing
            }
            foreach (byte id in Sound(ending))
                output[n++] = id;
            return n;
        }
        return 0;
    }

    /// <summary>
    /// Turns the letters in front of the ending, the first <paramref name="i"/> of <paramref name="s"/>, into a word to look for, or
    /// says that this attempt does not apply.
    /// </summary>
    private static bool TryStem(Span<byte> s, int i, Ending ending, int attempt)
    {
        switch (attempt)
        {
            case 0: // love-d; simp-ly from simple
                if (
                    ending is < Ending.Ed or > Ending.Ly
                    || (ending == Ending.Ly && s[i - 1] == 'l')
                )
                    return false;
                if (ending == Ending.Ly)
                    s[i++] = (byte)'l';
                s[i] = (byte)'e';
                return true;
            case 1: // wait-ed; ton-er would be tonner
                return !(
                    ending is >= Ending.Ed and <= Ending.Est
                    && i < 5
                    && Letters.IsVowel(s[i - 2])
                    && !Letters.IsVowel(s[i - 1])
                    && s[i - 1] is not ((byte)'w' or (byte)'x' or (byte)'y')
                    && (i < 3 || (!Letters.IsVowel(s[i - 3]) && (i < 4 || !Letters.IsVowel(s[0]))))
                );
            case 2: // stop-p-ed; box-es
                bool doubled =
                    ending == Ending.S
                        ? s[i - 1] == 'e' && i > 3 && "xszho"u8.Contains(s[i - 2])
                        : ending <= Ending.Est && i >= 4 && s[i - 1] == s[i - 2] && s[i - 1] != 's';
                if (doubled)
                    s[i - 1] = 0;
                return doubled;
            default: // carr-i-ed
                if (ending == Ending.S && s[i - 1] == 'e')
                    s[--i] = 0;
                if (ending == Ending.Ing || s[i - 1] != 'i')
                    return false;
                s[i - 1] = (byte)'y';
                return true;
        }
    }

    private static ReadOnlySpan<byte> Prefix(int k) =>
        k switch
        {
            0 => "un"u8,
            1 => "dis"u8,
            2 => "mis"u8,
            3 => "non"u8,
            4 => "re"u8,
            5 => "pre"u8,
            _ => "de"u8,
        };

    private static ReadOnlySpan<byte> PrefixSound(int k) =>
        k switch
        {
            0 => [P.Ah, P.N],
            1 => [P.D, P.Ih, P.S],
            2 => [P.M, P.Ih, P.S],
            3 => [P.N, P.Aa, P.N],
            4 => [P.R, P.I, P.Long],
            5 => [P.P, P.R, P.I],
            _ => [P.D, P.I],
        };

    /// <summary>A prefix in front of a dictionary word: un-plug, re-fill.</summary>
    private static int ReadWithPrefix(
        ReadOnlySpan<byte> w,
        int length,
        Span<byte> output,
        int capacity,
        int depth
    )
    {
        for (int k = 0; k < 7 && depth < 2; k++)
        {
            ReadOnlySpan<byte> prefix = Prefix(k),
                sound = PrefixSound(k);
            if (length < prefix.Length + 4 || !w.StartsWith(prefix))
                continue;
            sound.CopyTo(output);
            // un-, dis-, mis-, non- come off any word, the others only when the dictionary knows the rest. That also goes for
            // un- in uni... and under..., where it mostly is no prefix.
            bool mustBeKnown =
                depth > 0 || k >= 4 || w.StartsWith("uni"u8) || w.StartsWith("under"u8);
            int n = Read(
                w[prefix.Length..],
                output[sound.Length..],
                capacity - sound.Length,
                mustBeKnown ? 1 : 0
            );
            if (n != 0)
                return sound.Length + n;
        }
        return 0;
    }
}

using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>Says words, letters and plain numbers.</summary>
internal ref partial struct TextNormalizer
{
    private static ReadOnlySpan<byte> Titles =>
        "dr=doctor mr=mister mrs=missus prof=professor jr=junior sr=senior vs=versus etc=et_cetera ok=okay okay=okay blvd=boulevard sgt=sergeant ltd=limited \0"u8;

    // Units that are said wherever they stand. Those in Units are said only behind a number.
    private static ReadOnlySpan<byte> Rates =>
        "MHz=megahertz kHz=kilohertz GHz=gigahertz Hz=hertz KB=kilobytes MB=megabytes GB=gigabytes mph=miles_per_hour hrs=hours lb=pound lbs=pounds \0"u8;

    private static ReadOnlySpan<byte> Acronyms =>
        "Aid esp usb cpu led api ai gpio pwm uart spi ip url ui os am pm uk us usa eu un fbi cia ceo iot dna rna hiv usd nba mba "u8
        + "vip ufc dui ibm nyc usc pta ieee espn irs ncaa gop fda epa oem utc nih aol faa aclu oecd nyse mit ngo uv av cfo cto coo tsa uae faq ev "u8
        + "adhd suv mri rfid aws omg sos mma ucla amd pga atm bmi diy isp ups hvac seo abc bbc ny la ussr amc asap php gpa eta isbn ecg eeg ivf imf "u8
        + "itv ocd ipo roi eps usps nsa dea esa aaa ac iq ama ira nda usda ucl uci ptsd aka "u8
        + "ap hbo ufo cio uss ems atp afl iv."u8;

    private static ReadOnlySpan<byte> LetterSounds(int letter) =>
        letter switch
        {
            0 => [P.E, P.Ih],
            1 => [P.B, P.I, P.Long],
            2 => [P.S, P.I, P.Long],
            3 => [P.D, P.I, P.Long],
            4 => [P.I, P.Long],
            5 => [P.Eh, P.F],
            6 => [P.D, P.Zh, P.I, P.Long],
            7 => [P.E, P.Ih, P.T, P.Sh],
            8 => [P.A, P.Ih],
            9 => [P.D, P.Zh, P.E, P.Ih],
            10 => [P.K, P.E, P.Ih],
            11 => [P.Eh, P.L],
            12 => [P.Eh, P.M],
            13 => [P.Eh, P.N],
            14 => [P.O, P.Uh],
            15 => [P.P, P.I, P.Long],
            16 => [P.K, P.J, P.U, P.Long],
            17 => [P.Aa, P.Long, P.R],
            18 => [P.Eh, P.S],
            19 => [P.T, P.I, P.Long],
            20 => [P.J, P.U, P.Long],
            21 => [P.V, P.I, P.Long],
            22 => [P.D, P.Ah, P.B, P.Schwa, P.L, P.J, P.U, P.Long],
            23 => [P.Eh, P.K, P.S],
            24 => [P.W, P.A, P.Ih],
            _ => [P.Z, P.I, P.Long],
        };

    private static ReadOnlySpan<byte> Ones(int value) =>
        value switch
        {
            0 => "zero"u8,
            1 => "one"u8,
            2 => "two"u8,
            3 => "three"u8,
            4 => "four"u8,
            5 => "five"u8,
            6 => "six"u8,
            7 => "seven"u8,
            8 => "eight"u8,
            9 => "nine"u8,
            10 => "ten"u8,
            11 => "eleven"u8,
            12 => "twelve"u8,
            13 => "thirteen"u8,
            14 => "fourteen"u8,
            15 => "fifteen"u8,
            16 => "sixteen"u8,
            17 => "seventeen"u8,
            18 => "eighteen"u8,
            _ => "nineteen"u8,
        };

    private static ReadOnlySpan<byte> OrdinalOnes(int value) =>
        value switch
        {
            0 => "zeroth"u8,
            1 => "first"u8,
            2 => "second"u8,
            3 => "third"u8,
            4 => "fourth"u8,
            5 => "fifth"u8,
            6 => "sixth"u8,
            7 => "seventh"u8,
            8 => "eighth"u8,
            9 => "ninth"u8,
            10 => "tenth"u8,
            11 => "eleventh"u8,
            12 => "twelfth"u8,
            13 => "thirteenth"u8,
            14 => "fourteenth"u8,
            15 => "fifteenth"u8,
            16 => "sixteenth"u8,
            17 => "seventeenth"u8,
            18 => "eighteenth"u8,
            _ => "nineteenth"u8,
        };

    private static ReadOnlySpan<byte> Tens(int value) =>
        value switch
        {
            2 => "twenty"u8,
            3 => "thirty"u8,
            4 => "forty"u8,
            5 => "fifty"u8,
            6 => "sixty"u8,
            7 => "seventy"u8,
            8 => "eighty"u8,
            _ => "ninety"u8,
        };

    private static ReadOnlySpan<byte> OrdinalTens(int value) =>
        value switch
        {
            2 => "twentieth"u8,
            3 => "thirtieth"u8,
            4 => "fortieth"u8,
            5 => "fiftieth"u8,
            6 => "sixtieth"u8,
            7 => "seventieth"u8,
            8 => "eightieth"u8,
            _ => "ninetieth"u8,
        };

    /// <summary>Says a lower-case word.</summary>
    private readonly void Say(ReadOnlySpan<byte> word)
    {
        Span<byte> w = stackalloc byte[40],
            phonemes = stackalloc byte[64];
        w.Clear();
        word[..Letters.Length(word)].CopyTo(w);
        int k = 0; // the consonants in front
        while (IsLower(w[k]) && !IsVowel(w[k]) && w[k] != 'y')
            k++;
        bool possessive = k > 1 && w[k] == '\'' && w[k + 1] == 's' && w[k + 2] == 0; // LLC's, TV's
        // Not "hmm" and "shh", which end in a doubled consonant, and not a lone s or t.
        bool spellable = k > 1 ? w[k - 1] != w[k - 2] : w[0] is not ((byte)'s' or (byte)'t');
        if (
            (w[k] == 0 || possessive)
            && k < 6
            && spellable
            && WordReader.Look(w, phonemes, WordReader.MaxPhonemes) == 0
        )
        {
            SayLetters(w[..k]); // pc, tv, phd: no vowel, so letter by letter
            if (possessive)
                _output.PushPlural();
            return;
        }
        int n = WordReader.Read(w, phonemes, WordReader.MaxPhonemes);
        if (n > 0)
            SayPhonemes(phonemes[..n]);
    }

    private readonly void SayPhonemes(ReadOnlySpan<byte> phonemes)
    {
        _output.BeginWord();
        foreach (byte id in phonemes)
            _output.Push(id);
    }

    /// <summary>Spells letters, with the main stress on the last.</summary>
    private readonly void SayLetters(ReadOnlySpan<byte> letters)
    {
        _output.BeginWord();
        for (int i = 0; i < letters.Length; i++)
        {
            byte c = ToLower(letters[i]);
            if (!IsLower(c))
                continue;
            bool placed = false;
            foreach (byte id in LetterSounds(c - 'a'))
            {
                if (!placed && P.IsVowel(id))
                {
                    _output.Push(i == letters.Length - 1 ? P.Stress1 : P.Stress2);
                    placed = true;
                }
                _output.Push(id);
            }
        }
    }

    private readonly void SayUpTo99(int value, bool ordinal)
    {
        if (value is < 0 or > 99)
            return;
        if (value < 20)
        {
            Say(ordinal ? OrdinalOnes(value) : Ones(value));
        }
        else if (value % 10 == 0)
        {
            Say(ordinal ? OrdinalTens(value / 10) : Tens(value / 10));
        }
        else
        {
            Say(Tens(value / 10));
            Say(ordinal ? OrdinalOnes(value % 10) : Ones(value % 10));
        }
    }

    private readonly void SayUpTo9999(int value, bool ordinal)
    {
        if (value == 0)
        {
            SayUpTo99(0, ordinal);
            return;
        }
        int thousands = value / 1000,
            rest = value % 1000,
            hundreds = rest / 100,
            tail = rest % 100;
        if (thousands > 0)
        {
            SayUpTo99(thousands, false);
            Say(ordinal && rest == 0 ? "thousandth"u8 : "thousand"u8);
        }
        if (hundreds > 0)
        {
            SayUpTo99(hundreds, false);
            Say(ordinal && tail == 0 ? "hundredth"u8 : "hundred"u8);
        }
        if (tail > 0)
            SayUpTo99(tail, ordinal);
    }

    /// <summary>A whole number up to 999,999,999.</summary>
    private readonly void SayCount(long value)
    {
        if (value >= 1_000_000)
        {
            SayCount(value / 1_000_000);
            Say("million"u8);
            value %= 1_000_000;
            if (value == 0)
                return;
        }
        if (value >= 10_000)
        {
            SayCount(value / 1000);
            Say("thousand"u8);
            value %= 1000;
            if (value == 0)
                return;
        }
        SayUpTo9999((int)value, false);
    }

    /// <summary>1998: nineteen ninety eight. 2005: two thousand five. 2025: twenty twenty five.</summary>
    private readonly void SayYear(int year)
    {
        int low = year % 100;
        if (year is >= 2000 and <= 2009)
        {
            Say("two"u8);
            Say("thousand"u8);
            if (low != 0)
                SayUpTo99(low, false);
            return;
        }
        SayUpTo99(year / 100, false);
        if (low == 0)
        {
            Say("hundred"u8);
            return;
        }
        if (low < 10)
            Say("oh"u8);
        SayUpTo99(low, false);
    }

    private readonly int CountDigits(int p)
    {
        int n = 0;
        while (IsDigit(_text[p + n]))
            n++;
        return n;
    }

    private readonly int ParseNumber(int p, int digits)
    {
        int value = 0;
        // Signed, like the char of C: ReadBigNumber also passes bytes that are not digits.
        for (int i = 0; i < digits; i++)
            value = (value * 10) + ((sbyte)_text[p + i] - '0');
        return value;
    }

    private readonly void SayDigits(int p, int count)
    {
        for (int i = 0; i < count && !_output.Overflowed; i++)
        {
            if (IsDigit(_text[p + i]))
                Say(Ones(_text[p + i] - '0'));
        }
    }

    /// <summary>Says the entry of a "key=word" list for these letters (case matters). Returns false when there is none.</summary>
    /// <remarks>
    /// Every entry ends with a space, and a zero ends the list. Words are lower case; "_" goes between two words of one entry.
    /// With <paramref name="plural"/> the last word gets an s, unless "!" stands behind it.
    /// </remarks>
    private readonly bool SayEntry(ReadOnlySpan<byte> list, ReadOnlySpan<byte> key, bool plural)
    {
        Span<byte> word = stackalloc byte[24];
        for (int p = 0; list[p] != 0; p++)
        {
            int i = 0;
            while (i < key.Length && key[i] == list[p + i])
                i++;
            if (i == key.Length && list[p + i] == '=')
            {
                int n = 0;
                for (p += i + 1; ; p++)
                {
                    byte c = list[p];
                    if (c >= 'a')
                    {
                        word[n++] = c;
                        continue;
                    }
                    if (c == ' ' && plural)
                        word[n++] = (byte)'s';
                    Say(word[..n]);
                    n = 0;
                    if (c != '_')
                        return true;
                }
            }
            while (list[p] != ' ')
                p++;
        }
        return false;
    }

    /// <summary>Titles, acronyms and rates. <paramref name="raw"/> is zero-terminated. Returns false when it is none of these.</summary>
    private readonly bool SayAbbreviation(ReadOnlySpan<byte> raw, int length, bool dot)
    {
        if (length is <= 0 or >= 16)
            return false;
        Span<byte> low = stackalloc byte[16];
        low.Clear();
        bool allUpper = true,
            hasVowel = false;
        for (int i = 0; i < length; i++)
        {
            allUpper &= IsUpper(raw[i]);
            low[i] = ToLower(raw[i]);
            hasVowel |= IsVowel(low[i]);
        }
        ReadOnlySpan<byte> word = low[..length];
        if (SayEntry(Titles, word, false))
            return true;
        if (word.SequenceEqual("ms"u8) && (dot || IsUpper(raw[0])))
        {
            SayPhonemes([P.M, P.Stress1, P.Ih, P.Z]);
            return true;
        }
        if (word.SequenceEqual("wifi"u8))
        {
            SayPhonemes([P.W, P.Stress1, P.A, P.Ih, P.F, P.Stress2, P.A, P.Ih]);
            return true;
        }
        if (allUpper && word.SequenceEqual("ram"u8))
        {
            Say("ram"u8);
            return true;
        }
        if ((allUpper && WordList.Find(Acronyms, raw) != 0) || raw[..length].SequenceEqual("IoT"u8))
        {
            SayLetters(raw[..length]);
            return true;
        }
        if (
            length > 4
            && raw[length - 2] == '\''
            && raw[length - 1] == 's'
            && IsUpper(raw[length - 3])
        ) // the NBA's
        {
            Span<byte> name = stackalloc byte[16];
            name.Clear();
            raw[..(length - 2)].CopyTo(name);
            if (!SayAbbreviation(name, length - 2, false))
                return false;
            _output.PushPlural();
            return true;
        }
        if (length > 2 && raw[length - 1] == 's' && IsUpper(raw[length - 2])) // CEOs, TVs, IDs
        {
            int k = 0;
            while (IsUpper(raw[k]))
                k++;
            // SEALs and PACs are said as words, like SEAL and PAC.
            if (
                k == length - 1
                && (k < 4 || !hasVowel)
                && WordList.Find("Apacs arms aids mods cons his."u8, raw) == 0
            )
            {
                SayLetters(raw[..k]);
                _output.PushPlural();
                return true;
            }
        }
        if (SayEntry(Rates, raw[..length], false))
            return true;
        if (!allUpper || hasVowel || length is < 2 or > 4)
            return false;
        SayLetters(raw[..length]); // LCD, DNS, SSH
        return true;
    }
}

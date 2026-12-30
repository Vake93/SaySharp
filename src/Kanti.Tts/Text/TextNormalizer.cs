using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>
/// Reads UTF-8 English text into phonemes. The text must have <see cref="Padding"/> zeros behind it, which take the place of
/// the end of a C string. This file holds the main loop and reads words and simple numbers. The other parts say words and
/// letters (Speech), read what depends on the surroundings (Special, Numbers, Names) and choose between two readings (Context).
/// </summary>
internal ref partial struct TextNormalizer(ReadOnlySpan<byte> text, PhonemeBuffer output)
{
    public const int Padding = 16;

    private readonly ReadOnlySpan<byte> _text = text;
    private readonly int _end = text.Length - Padding;
    private readonly PhonemeBuffer _output = output;

    /// <summary>Where the text can best be split: behind the last sentence, clause, space or word that fitted. 0 = nowhere.</summary>
    public int SentenceSplit { get; private set; }

    public int ClauseSplit { get; private set; }

    public int SpaceSplit { get; private set; }

    public int TokenSplit { get; private set; }

    /// <summary>Fills the output. Returns false when the text did not fit.</summary>
    public bool Read()
    {
        _output.Clear();
        _output.Push(P.Pad);
        int p = 0;
        while (p < _end && _text[p] != 0 && !_output.IsFull)
        {
            TokenSplit = p;
            if (IsSpace(_text[p]))
            {
                SpaceSplit = p++;
                continue;
            }
            ReadToken(ref p);
            if (_output.Overflowed)
                break;
        }
        bool complete = !_output.Overflowed && (p >= _end || _text[p] == 0);
        _output.Close();
        return complete;
    }

    private void ReadToken(ref int p)
    {
        if (ReadSpecial(ref p))
            return;
        byte c = _text[p];
        if (_text[p..].StartsWith("\u00B0"u8)) // the degree sign
        {
            p += 2;
            Say("degrees"u8);
            if (ToLower(_text[p]) == 'c')
            {
                Say("celsius"u8);
                p++;
            }
            else if (ToLower(_text[p]) == 'f')
            {
                Say("fahrenheit"u8);
                p++;
            }
            return;
        }
        if (c == '$' && IsDigit(_text[p + 1]))
        {
            ReadDollars(ref p);
            return;
        }
        switch (c)
        {
            case (byte)'&':
                Say("and"u8);
                p++;
                return;
            case (byte)'+':
                Say("plus"u8);
                p++;
                return;
            case (byte)'@':
                Say("at"u8);
                p++;
                return;
            case (byte)'%':
                Say("percent"u8);
                p++;
                return;
            case (byte)',':
                Mark(ref p, P.Comma);
                return;
            case (byte)'.':
                Mark(ref p, P.Dot);
                return;
            case (byte)'!':
                Mark(ref p, P.Exclamation);
                return;
            case (byte)'?':
                Mark(ref p, P.Question);
                return;
            case (byte)':':
                Mark(ref p, P.Colon);
                return;
            case (byte)';':
                Mark(ref p, P.Semicolon);
                return;
            default:
                break;
        }
        if (c == '-' && IsDigit(_text[p + 1]) && (p == 0 || IsSpace(_text[p - 1])))
        {
            Say("minus"u8);
            p++;
        }
        else if (IsDigit(c))
            ReadNumber(ref p);
        else if (
            ToLower(c) == 'w'
            && ToLower(_text[p + 1]) == 'i'
            && _text[p + 2] == '-'
            && ToLower(_text[p + 3]) == 'f'
            && ToLower(_text[p + 4]) == 'i'
            && !IsAlpha(_text[p + 5])
        )
        {
            SayAbbreviation("wifi\0"u8, 4, false); // Wi-Fi
            p += 5;
        }
        else if (WordLetter(_text, p) != 0)
            ReadWord(ref p);
        else
            p++; // quotes, hyphens and the like only separate words
    }

    private void Mark(ref int p, byte id)
    {
        _output.PushMark(id);
        p++;
        if (_output.Overflowed || IsWordCharacter(_text[p]))
            return;
        if (P.IsSentenceEnd(id))
            SentenceSplit = p;
        ClauseSplit = p;
    }

    /// <summary>
    /// The dollar amounts ReadSpecial leaves: up to three digits without commas, million or billion, and ten digits or more.
    /// </summary>
    private void ReadDollars(ref int p)
    {
        int start = ++p,
            digits = CountDigits(p);
        p += digits;
        int dollars = digits <= 4 ? ParseNumber(start, digits) : -1;
        if (dollars >= 0)
            SayUpTo9999(dollars, false);
        else
            SayDigits(start, digits);
        Say(dollars == 1 ? "dollar"u8 : "dollars"u8);
        if (_text[p] != '.' || !IsDigit(_text[p + 1]))
            return;
        start = ++p;
        digits = CountDigits(p);
        p += digits;
        if (digits != 2)
        {
            Say("point"u8);
            SayDigits(start, digits);
            return;
        }
        int cents = ParseNumber(start, 2);
        if (cents == 0)
            return;
        Say("and"u8);
        SayUpTo99(cents, false);
        Say(cents == 1 ? "cent"u8 : "cents"u8);
    }

    /// <summary>Whether "am" or "pm" may start at p.</summary>
    private readonly bool IsHalfOfDay(int p) =>
        (ToLower(_text[p]) is (byte)'a' or (byte)'p') && ToLower(_text[p + 1]) == 'm';

    /// <summary>Times (7:30), decimals (3.14), percentages, ordinals (1st) and years.</summary>
    private void ReadNumber(ref int p)
    {
        int start = p,
            digits = CountDigits(p);
        p += digits;
        if (
            _text[p] == ':'
            && IsDigit(_text[p + 1])
            && IsDigit(_text[p + 2])
            && !IsDigit(_text[p + 3])
            && digits <= 2
        )
        {
            ReadMinutes(ref p, ParseNumber(start, digits));
            return;
        }
        if (_text[p] == '.' && IsDigit(_text[p + 1])) // decimals and version numbers: 3.14, 12.5%, 1.2.3
        {
            if (digits <= 4)
                SayUpTo9999(ParseNumber(start, digits), false);
            else
                SayDigits(start, digits);
            do
            {
                p++;
                Say("point"u8);
                int places = CountDigits(p);
                SayDigits(p, places);
                p += places;
            } while (_text[p] == '.' && IsDigit(_text[p + 1]) && !_output.IsFull);
        }
        else
        {
            bool ordinal = false;
            if (IsAlpha(_text[p]) && IsAlpha(_text[p + 1]) && !IsAlpha(_text[p + 2]))
            {
                ordinal =
                    (ToLower(_text[p]), ToLower(_text[p + 1]))
                        is
                            ((byte)'s', (byte)'t')
                            or
                            ((byte)'n', (byte)'d')
                            or
                            ((byte)'r', (byte)'d')
                            or
                            ((byte)'t', (byte)'h');
                if (ordinal)
                    p += 2;
            }
            if (
                !ordinal
                && digits == 4
                && _text[p] != '%'
                && ParseNumber(start, 4) is >= 1900 and <= 2099
            )
            {
                SayYear(ParseNumber(start, 4));
                return;
            }
            if (digits <= 4)
                SayUpTo9999(ParseNumber(start, digits), ordinal);
            else
                SayDigits(start, digits);
        }
        if (_text[p] == '%')
        {
            Say("percent"u8);
            p++;
        }
    }

    /// <summary>The rest of a time such as 7:30 or 9:05pm, with p at the colon.</summary>
    private void ReadMinutes(ref int p, int hour)
    {
        int minutes = ParseNumber(p + 1, 2);
        p += 3;
        SayUpTo99(hour, false);
        if (minutes == 0)
        {
            if (!IsHalfOfDay(p))
                Say("o'clock"u8);
        }
        else
        {
            if (minutes < 10)
                Say("oh"u8);
            SayUpTo99(minutes, false);
        }
        if (IsHalfOfDay(p) && !IsAlpha(_text[p + 2]))
        {
            SayLetters(ToLower(_text[p]) == 'a' ? "AM"u8 : "PM"u8);
            p += 2;
        }
    }

    /// <summary>A word, with the apostrophes inside it: don't, I'm, o'clock.</summary>
    private void ReadWord(ref int p)
    {
        // The word as written and in lower case, without accents. Both stay zero-terminated.
        Span<byte> raw = stackalloc byte[WordReader.WordSize],
            low = stackalloc byte[WordReader.WordSize];
        raw.Clear();
        low.Clear();
        int length = 0,
            start = p;
        while (p < _end && length < WordReader.MaxLetters)
        {
            byte letter = WordLetter(_text, p);
            if (letter != 0)
            {
                raw[length] = letter;
                low[length++] = ToLower(letter);
                p = AfterLetter(_text, p);
                continue;
            }
            int apostrophe = ApostropheLength(p);
            if (apostrophe == 0 || length == 0 || WordLetter(_text, p + apostrophe) == 0)
                break;
            raw[length] = (byte)'\'';
            low[length++] = (byte)'\'';
            p += apostrophe;
        }
        if (
            length == 1
            && low[0] == 'i'
            && _text[p] == '2'
            && (ToLower(_text[p + 1]) is (byte)'c' or (byte)'s')
            && !IsAlpha(_text[p + 2])
        ) // I2C, I2S
        {
            SayLetters("I"u8);
            Say("squared"u8);
            SayLetters(_text.Slice(p + 1, 1));
            p += 2;
            return;
        }
        bool dot = false;
        if (_text[p] == '.' && length <= 4) // Dr., Mrs., etc.
        {
            // A: the sentence always goes on. B: it ends only before a new sentence. C: it ends before any capital.
            int k = WordList.Find(
                "Adr mr mrs ms prof vs sgt Bjr sr blvd Cetc hrs lb lbs ltd."u8,
                low
            );
            if (k != 0 && (k == 'A' || NameBehindDot(p) < (k == 'B' ? 2 : 1))) // "etc. We": the full stop stays
            {
                dot = true;
                p++;
            }
        }
        if (SayAbbreviation(raw, length, dot))
            return;
        if (low.StartsWith("the\0"u8))
        {
            _output.BeginWord();
            _output.Push(P.Dh);
            _output.Push(StartsWithVowelSound(p) ? P.Ih : P.Schwa);
            return;
        }
        // The context scanner needs an ASCII letter at the word start.
        if (IsAlpha(_text[start]))
            SayInContext(low, start);
        else
            Say(low);
    }

    /// <summary>The length of an apostrophe, straight or curly.</summary>
    private readonly int ApostropheLength(int p) =>
        _text[p] == '\'' ? 1
        : _text[p..].StartsWith("\u2019"u8) ? 3
        : 0;

    /// <summary>Whether "the" in front of p sounds as in "the end".</summary>
    private readonly bool StartsWithVowelSound(int p)
    {
        while (IsSpace(_text[p]))
            p++;
        if (_text[p] == '8')
            return true; // the 80s, the 8th
        byte first = WordLetter(_text, p);
        switch (ToLower(first))
        {
            case (byte)'a' or (byte)'e' or (byte)'i' or (byte)'o':
                return true;
            case (byte)'u':
                int next = AfterLetter(_text, p);
                byte second = WordLetter(_text, next);
                if (IsUpper(first) && IsUpper(second))
                    return false; // USB
                if (_text[next] == '.')
                    return false; // the U.S.
                byte third =
                    second == 0 ? (byte)0 : ToLower(WordLetter(_text, AfterLetter(_text, next)));
                return (ToLower(second), third)
                    is not (((byte)'s', (byte)'e') or ((byte)'n', (byte)'i')); // user, unit
            case (byte)'h':
                return ToLower(_text[p + 1]) == 'o'
                    && (ToLower(_text[p + 2]), ToLower(_text[p + 3]))
                        is
                            ((byte)'u', (byte)'r')
                            or
                            ((byte)'n', (byte)'e'); // hour, honest
            default:
                return false;
        }
    }
}

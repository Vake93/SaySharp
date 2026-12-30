using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>
/// The readings that depend on more than the word itself: what stands behind a number, and words that are not said as they
/// are written. Positions are indexes into the text; the end of the text stands for "no word".
/// </summary>
internal ref partial struct TextNormalizer
{
    // Next to a number, or with a dot inside a sentence.
    private static ReadOnlySpan<byte> Abbreviations => "No=number ext=extension \0"u8;

    private readonly int Find(
        ReadOnlySpan<byte> list,
        int p,
        WordList.Match match = WordList.Match.Whole
    ) => WordList.Find(list, _text[p..], match);

    /// <summary>At the dot of an abbreviation: is the sentence going on, so that the dot is not a full stop?</summary>
    private readonly bool IsInsideSentence(int p)
    {
        while (_text[p] is (byte)'.' or (byte)' ')
            p++;
        return IsDigit(_text[p]) || _text[p] == ',' || IsLower(_text[p]);
    }

    /// <summary>Behind a dot: 1 = a capital that can go on a name ("J. Smith"), 2 = a new sentence ("Main St. We...") or the end.</summary>
    private readonly int NameBehindDot(int p)
    {
        while (_text[p] is (byte)'.' or (byte)' ')
            p++;
        return _text[p] == 0 ? 2
            : !IsUpper(_text[p]) ? 0
            : Find(Tables.CxWords, p) != 0 ? 2
            : 1;
    }

    /// <summary>The word in front of p, or the end of the text when there is a mark or nothing.</summary>
    private readonly int WordBefore(int p)
    {
        while (p > 0 && _text[p - 1] == ' ')
            p--;
        int end = p;
        while (p > 0 && IsWordCharacter(_text[p - 1]))
            p--;
        return p == end ? _end : p;
    }

    /// <summary>The length of a hyphen or an en dash.</summary>
    private readonly int DashLength(int p) =>
        _text[p] == '-' ? 1
        : _text[p..].StartsWith("\u2013"u8) ? 3
        : 0;

    /// <summary>Tries the special readings at p. When something was said, moves p on and returns true.</summary>
    private readonly bool ReadSpecial(ref int position)
    {
        int p = position;
        byte c = _text[p];
        if (c == '#' && IsDigit(_text[p + 1]))
        {
            Say("number"u8);
            position = p + 1;
            return true;
        }
        if ((c is (byte)'+' or (byte)'(' || IsDigit(c)) && ReadPhoneNumber(ref position))
            return true;
        if (c == '=')
        {
            Say("equals"u8);
            position = p + 1;
            return true;
        }
        int q = p;
        ReadOnlySpan<byte> currency = default; // of several signs in this order, $£€, the last counts, as in C
        if (c == '$')
        {
            currency = "dollars"u8;
            q++;
        }
        if (_text[q..].StartsWith("\u00A3"u8)) // the pound sign
        {
            currency = "pounds"u8;
            q += 2;
        }
        if (_text[q..].StartsWith("\u20AC"u8)) // the euro sign
        {
            currency = "euros"u8;
            q += 3;
        }
        int digits = CountDigits(q);
        return digits is > 0 and < 10
            ? ReadBigNumber(ref position, q, digits, currency)
            : ReadNamed(ref position);
    }

    /// <summary>What stands behind a number, and words that are not said as they are written.</summary>
    private readonly bool ReadNamed(ref int position)
    {
        int p = position,
            q = p,
            n = 0;
        while (q > 0 && _text[q - 1] == ' ')
            q--;
        bool behindNumber = q > 0 && IsDigit(_text[q - 1]);
        while (IsAlpha(_text[p + n]))
            n++;
        // Leave a prefix like the M in München to the whole-word reader.
        if (n > 0 && (WordLetter(_text, p + n) != 0 || IsCombiningMark(_text, p + n)))
            return false;
        if (behindNumber && ReadBehindNumber(ref position, q, n, ref behindNumber))
            return true;
        if (
            behindNumber
            && _text[p] == 'x'
            && (IsDigit(_text[p + 1]) || (_text[p + 1] == ' ' && IsDigit(_text[p + 2])))
        ) // 4 x 4
        {
            Say("by"u8);
            position = p + 1;
            return true;
        }
        if (n == 0 || (p > 0 && _text[p - 1] == '\''))
            return false;
        q = p + n;
        if (ReadRoman(p, n))
        {
            int apostrophe = ApostropheLength(q);
            if (
                apostrophe > 0
                && _text[q + apostrophe] == 's'
                && !IsAlpha(_text[q + apostrophe + 1])
            ) // World War II's
            {
                _output.PushPlural();
                q += apostrophe + 1;
            }
            position = q;
            return true;
        }
        if (
            n == 2
            && (_text[q] == '.' || _text[p] == 'S')
            && ToLower(_text[p]) == 's'
            && _text[p + 1] == 't'
        )
        {
            ReadSaintOrStreet(ref position, q);
            return true;
        }
        if (n < 6 && ReadDate(ref position, q, behindNumber))
            return true;
        // No. 5, ext. 12
        if (
            (n is 2 or 3)
            && (
                behindNumber
                || (
                    IsInsideSentence(q)
                    && (
                        (_text[q] == '.' && _text[q + 1] != '.')
                        || (n > 2 && _text[q] == ' ' && IsDigit(_text[q + 1]))
                    )
                )
            )
            && SayEntry(Abbreviations, _text.Slice(p, n), false)
        )
        {
            position = _text[q] == '.' && IsInsideSentence(q) ? q + 1 : q;
            return true;
        }
        if (
            n == 1
            && (_text[q] != '\'' || WordLetter(_text, q + 1) == 0)
            && ReadInitials(ref position)
        )
            return true;
        // Two letters, or three unless they read like a word: consonant, vowel, consonant.
        bool initials =
            n == 2
            || (n == 3 && !(IsVowel(_text[p + 1]) && !IsVowel(_text[p]) && !IsVowel(_text[p + 2])));
        if (
            initials
            && IsUpper(_text[p])
            && IsUpper(_text[p + 1])
            && IsUpper(_text[q - 1])
            && (IsDigit(_text[_text[q] == '-' ? q + 1 : q]) || (p > 0 && IsDigit(_text[p - 1])))
        ) // BME280, CO2, AK-103, C-3PO
        {
            SayLetters(_text.Slice(p, n));
            position = q;
            return true;
        }
        return false;
    }
}

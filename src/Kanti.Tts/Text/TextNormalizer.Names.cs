using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>Dates, Roman numerals, saints and streets, initials and single letters.</summary>
internal ref partial struct TextNormalizer
{
    // Written short, a month or a day is the start of its name: Sept, Thurs. A: Saturday and Sunday (Sat and Sun are also
    // ordinary words), B: the other days, M: the months.
    private static ReadOnlySpan<byte> Dates =>
        "Asaturday sunday Bmonday tuesday wednesday thursday friday "u8
        + "Mjanuary february march april june july august september october november december."u8;

    // A single letter behind one of these is a label: "Grade A", "plan B."
    private static ReadOnlySpan<byte> Labels =>
        "Aa an grade plan vitamin group type section part class point option team appendix exhibit hepatitis side unit room level gate door."u8;

    // A numeral behind an A or B word is read as a number (Part II, Grade IV); a lone I only behind an A word (World War I).
    // K: names of kings and popes (Henry the eighth).
    private static ReadOnlySpan<byte> RomanCues =>
        "Awar part chapter act phase stage volume type division Bclass grade section title book level bowl article appendix schedule factor category "u8
        + "tier scene Khenry elizabeth charles george edward richard william james louis paul john benedict pius leo gregory urban innocent clement "u8
        + "alexander nicholas napoleon frederick philip peter catherine ferdinand francis ivan wilhelm."u8;

    /// <summary>The full name of the day or month at p; returns its mark in Dates, 0 = none.</summary>
    private readonly int FindDate(int p, Span<byte> name, out int length)
    {
        int n = 0,
            mark = 0,
            at = 0;
        length = 0;
        while (IsAlpha(_text[p + n]))
            n++;
        if (n < 3 || !IsUpper(_text[p]))
            return 0;
        ReadOnlySpan<byte> dates = Dates;
        byte c;
        do
        {
            int i = 0;
            bool same = true;
            while ((c = dates[at++]) >= 'A')
            {
                if (c < 'a')
                {
                    mark = c;
                    continue;
                }
                if (i < n && ToLower(_text[p + i]) != c)
                    same = false;
                name[i++] = c;
            }
            if (same && n <= i)
            {
                length = i;
                return mark;
            }
        } while (c != '.');
        return 0;
    }

    /// <summary>World War II, Chapter IV, Henry VIII, the XIX century: n letters at p, up to LXXXIX.</summary>
    private readonly bool ReadRoman(int p, int n)
    {
        int before = WordBefore(p),
            value = 0,
            i = 0;
        ReadOnlySpan<byte> numerals = "L\0XLX\0IXV\0IVI\0"u8,
            values = [50, 40, 10, 9, 5, 4, 1];
        for (int k = 0; k < 7; k++) // L XL X IX V IV I; X and I up to three times
        {
            int length = 1 + (k & 1);
            for (
                int r = k is 2 or 6 ? 3 : 1;
                r > 0
                    && i + length <= n
                    && _text.Slice(p + i, length).SequenceEqual(numerals.Slice(k * 2, length));
                r--
            )
            {
                value += values[k];
                i += length;
            }
        }
        if (value == 0 || i < n || _text[before] == 0)
            return false;
        bool century =
            n > 1
            && _text[p + n] == ' '
            && Find("Acentur."u8, p + n + 1, WordList.Match.Start) != 0;
        int cue = Find(RomanCues, before);
        if (
            cue == 'K'
            && (
                !IsUpper(_text[before])
                || (
                    value == 1
                    && Find("Aking queen pope emperor tsar czar."u8, WordBefore(before)) == 0
                )
            )
        )
            cue = 0;
        if (!century)
        {
            bool reject =
                value == 1
                    ? cue != 'K' && (cue != 'A' || !IsUpper(_text[before]))
                    : cue == 0
                        && (
                            n < 2
                            || value is 4 or 40
                            || !IsUpper(_text[before])
                            || IsUpper(_text[before + 1])
                            || Find(Tables.CxWords, before) != 0
                        );
            if (reject)
                return false;
        }
        if (cue == 'K' && !century)
        {
            SayPhonemes([P.Dh, value is 8 or 11 or 18 || value / 10 == 8 ? P.Ih : P.Schwa]);
        }
        SayUpTo99(value, century || cue == 'K');
        return true;
    }

    /// <summary>St. Louis, St Ives; Main St., 12 Elm St. Springfield, King St W.</summary>
    private readonly void ReadSaintOrStreet(ref int position, int q)
    {
        int next = NameBehindDot(q + (_text[q] == '-' ? 1 : 0)),
            r = WordBefore(position);
        // A single capital behind it is no name: King St W.
        if (
            next == 1
            && _text[q + 1] != 0
            && !IsAlpha(_text[q + 2 + (_text[q] == '.' && _text[q + 1] == ' ' ? 1 : 0)])
        )
            next = 0;
        // A house number in front of the capitalized words before it makes it a street: 12 Elm St. Springfield.
        if (next == 1 && (!IsDigit(_text[r]) || IsAlpha(_text[r + CountDigits(r)])))
        {
            while (IsUpper(_text[r]))
                r = WordBefore(r);
        }
        else
            r = _end;
        Say(next == 1 && !IsDigit(_text[r]) ? "saint"u8 : "street"u8);
        position = _text[q] == '.' && next != 2 ? q + 1 : q;
    }

    /// <summary>Days and months written short: Sat Jun 14, Mon-Fri, Dec. 22.</summary>
    private readonly bool ReadDate(ref int position, int q, bool behindNumber)
    {
        Span<byte> name = stackalloc byte[12],
            other = stackalloc byte[12];
        int p = position,
            mark = FindDate(p, name, out int length);
        if (
            mark == 0
            || (
                mark == 'M'
                && !behindNumber
                && !(
                    IsInsideSentence(q)
                    && (_text[q] == '.' || (_text[q] == ' ' && IsDigit(_text[q + 1])))
                )
            )
        )
            return false;
        if (mark == 'A') // Sat and Sun: only when it looks like a date
        {
            int before = Find(Tables.CxWords, WordBefore(p)),
                next = q;
            // The next word: Sat Jun 14, Sat/Sun, Sun 3. As with the signed char of desktop C, bytes from 128 up count as marks.
            while (
                _text[next] != 0
                && ((sbyte)_text[next] < '0' || DashLength(next) != 0)
                && _text[next] != 0xC2
            )
                next += Math.Max(1, DashLength(next));
            if (
                before == WordClass.The
                || !(
                    IsDigit(_text[next])
                    || FindDate(next, other, out _) != 0
                    || (_text[q] == '.' && IsInsideSentence(q))
                    || before is WordClass.In or WordClass.And or WordClass.To
                )
            )
                return false;
        }
        while (true)
        {
            Say(name[..length]);
            if (_text[q] == '.' && NameBehindDot(q) != 2)
                q++;
            int e = q;
            while (_text[e] == ' ')
                e++;
            int dash = DashLength(e); // Mon-Fri, Mon - Fri, Jan-Mar
            if (dash == 0)
                break;
            e += dash;
            while (_text[e] == ' ')
                e++;
            if (FindDate(e, name, out length) == 0)
                break;
            Say("to"u8);
            q = e;
            while (IsAlpha(_text[q]))
                q++;
        }
        position = q;
        return true;
    }

    /// <summary>A single letter: Plan B, U.S., e.g., J. K. Rowling, Grade A, v2.</summary>
    private readonly bool ReadInitials(ref int position)
    {
        int p = position,
            q = p + 1,
            count = 1,
            before = WordBefore(p);
        Span<byte> letters = stackalloc byte[8];
        letters[0] = _text[p];
        bool label = Find(Labels, before) != 0,
            say = IsUpper(_text[p]);
        while (count < 7 && _text[q] == '.')
        {
            int next = q + 1;
            if (_text[next] == ' ' && IsUpper(_text[next + 1]) && _text[next + 2] == '.' && !label)
                next++;
            if (!IsAlpha(_text[next]) || IsAlpha(_text[next + 1]))
                break;
            letters[count++] = _text[next];
            q = next + 1;
        }
        if (_text[p] == 'I')
            say = _text[q] == '.' && NameBehindDot(q) == 1;
        if (_text[p] == 'A')
            say = label || IsLetterA(p, q, before);
        if (ToLower(_text[p]) != 'i' && (IsDigit(_text[q]) || (p > 0 && IsDigit(_text[p - 1]))))
            say = true;
        if (count == 1 && !say)
            return false;
        SayLetters(letters[..count]);
        bool skipDot =
            _text[q] == '.'
            && (
                IsInsideSentence(q)
                || IsAlpha(_text[q + 1])
                || ((!label || count > 1) && NameBehindDot(q) == 1)
            );
        position = skipDot ? q + 1 : q;
        return true;
    }

    /// <summary>Whether a lone capital A is the letter and not the article.</summary>
    private readonly bool IsLetterA(int p, int q, int before)
    {
        // Not the s of it’s: 0x99 is the last byte of the curly apostrophe.
        int k =
            _text[before] != 0 && before > 0 && _text[before - 1] == 0x99
                ? 0
                : Find(Tables.CxWords, before);
        if (k == WordClass.The)
            return true;
        byte c = _text[q],
            next = _text[q + 1];
        if (p > 0 && _text[p - 1] == '-' && c == '-' && !IsDigit(next))
            return false; // Whac-A-Mole
        return (IsUpper(_text[before]) && k == 0 && c != 0 && (IsDigit(next) || IsLower(next)))
            || (c != ' ' && c < 128)
            || (Find("Ato and or."u8, q + 1) != 0 && _text[q + 3] != '-');
    }
}

using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>Phone and part numbers, big numbers and prices, and what follows a number: ranges, fractions, units.</summary>
internal ref partial struct TextNormalizer
{
    // After a number. "_" = space, "!" = no plural s.
    private static ReadOnlySpan<byte> Units =>
        "km=kilometer kg=kilogram g=gram lb=pound lbs=pound oz=ounce ml=milliliter cm=centimeter mm=millimeter m=meter ft=feet! "u8
        + "mA=milliamp s=second W=watt V=volt kWh=kilowatt_hour min=minute sec=second hr=hour hrs=hour ms=millisecond 2=half 3=third 4=quarter \0"u8;

    // Shapes of a phone number: the lengths of its groups, a hex digit each.
    private const int AmericanShape = 0x334,
        AmericanWithOneShape = 0x1334,
        LocalShape = 0x34;

    /// <summary>
    /// Phone and part numbers, digit by digit with a short pause between the groups: 555-867-5309, (555) 867-5309,
    /// +44 20 7946 0958, 100-4532-01. Dates (2026-12-22) and ranges (100-1500) are left alone.
    /// </summary>
    private readonly bool ReadPhoneNumber(ref int position)
    {
        int p = position,
            q = p,
            r;
        if (p > 0 && (IsWordCharacter(_text[p - 1]) || _text[p - 1] is (byte)'-' or (byte)'.'))
            return false;
        bool plus = _text[p] == '+',
            ok = false,
            year = false;
        int shape = 0,
            groups = 0,
            total = 0,
            hyphens = 0,
            big = 0;
        if (plus)
            q++;
        do
        {
            r = q;
            while (
                _text[q] is (byte)' ' or (byte)'-' or (byte)'(' or (byte)')'
                || (_text[q] == '.' && IsDigit(_text[q + 1]))
            )
                q++;
            int d = CountDigits(q);
            if (
                d == 0
                || (groups > 0 && q == r)
                || q - r > 3
                || d > 15
                || (
                    (_text[q + d] is (byte)':' or (byte)'/' or (byte)',')
                    && IsDigit(_text[q + d + 1])
                )
            )
                break;
            if (groups > 0)
            {
                if (_text[r] == '-' && q == r + 1)
                    hyphens++;
                else if (hyphens > 1 && !plus)
                    break;
            }
            shape = ((shape & 0xFFF) << 4) | d; // of the last four groups
            total += d;
            groups++;
            if (d > 2)
                big++;
            year |= d == 4;
            q += d;
            r = q;
            // Complete at once: 555-867-5309, 1-555-867-5309, and 867-5309 unless it looks like a range: 100-1500.
            if ((shape & 0xFFF) == AmericanShape && (_text[q] != '-' || !IsDigit(_text[q + 1])))
            {
                ok = groups == 3 || plus || (groups == 4 && shape == AmericanWithOneShape);
            }
            if (
                shape == LocalShape
                && hyphens > 0
                && _text[p] > '1'
                && _text[q] != '-'
                && (_text[q - 1] != '0' || _text[q - 2] != '0')
            )
                ok = true;
        } while (!ok && total < 13);
        if (!ok)
        {
            q = r; // the end of the last group
            ok =
                groups == 1 ? total > 9
                : plus ? total > 7
                : _text[p] == '0' ? IsDigit(_text[p + 2]) && total > 8
                : big > 0
                    && hyphens > 1
                    && hyphens == groups - 1
                    && (groups > 3 || big > 1 || !year);
            if (!ok)
                return false;
        }
        if (plus)
            Say("plus"u8);
        SayGroups(p, q);
        position = q;
        return true;
    }

    /// <summary>The digits from p to end, with a pause behind every group and inside a long one.</summary>
    private readonly void SayGroups(int p, int end)
    {
        for (int r = p; r < end; r++)
        {
            if (!IsDigit(_text[r]))
                continue;
            int d = CountDigits(r);
            for (int i = d - 1; i >= 0; i--, r++) // i digits of the group are still to come
            {
                SayDigits(r, 1);
                if (i > 0 ? d > 6 && (i == 4 || (d > 8 && (i is 7 or 10))) : r + 1 < end)
                    _output.PushMark(P.Comma);
            }
            r--;
        }
    }

    /// <summary>12,500; 10000; $1,299.99; $2.5 million; prices in pounds and euros; also 007, BME280 and "100s of people".</summary>
    /// <remarks>
    /// The number starts with <paramref name="n"/> digits at <paramref name="q"/>; in a price its sign is in front of them, at
    /// <paramref name="position"/>. Returns false for plain numbers and small dollar amounts, which ReadToken reads.
    /// </remarks>
    private readonly bool ReadBigNumber(ref int position, int q, int n, ReadOnlySpan<byte> currency)
    {
        int p = position;
        bool isPrice = !currency.IsEmpty;
        bool glued =
            p > 0
            && (IsAlpha(_text[p - 1]) || (_text[p - 1] == '-' && p > 1 && IsUpper(_text[p - 2]))); // ESP32, F-150
        if (_text[p] == '0' && n > 1) // 007, gate C07
        {
            bool goesOn =
                ((_text[q + n] is (byte)':' or (byte)'/' or (byte)'.') && IsDigit(_text[q + n + 1]))
                || DashLength(q + n) != 0;
            bool behindDash = !glued && DashLength(p > 0 ? p - 1 : p) != 0;
            if (!goesOn && !behindDash && (n > 2 || glued || Find(Labels, WordBefore(p)) != 0))
            {
                SayDigits(p, n);
                position = p + n;
                return true;
            }
        }
        if (
            _text[p] == '1'
            && (n is 3 or 4)
            && _text[q + n] == 's'
            && !IsAlpha(_text[q + n + 1])
            && ParseNumber(p, n) % 100 == 0
            && _text[p + 1] == '0'
        )
        {
            Say(n == 3 ? "hundreds"u8 : "thousands"u8); // 100s of people
            position = p + n + 1;
            return true;
        }
        int r = p + n;
        while (IsUpper(_text[r]))
            r++;
        // As in C, a price takes this way too when a letter stands right in front of it (US$500), with its sign read as a digit.
        if (
            (n is 3 or 4)
            && _text[p] != '0'
            && ParseNumber(p, n) % 1000 != 0
            && (
                glued
                || (r > p + n && IsDigit(_text[r]))
                || (_text[p + n] == 'p' && !IsAlpha(_text[p + n + 1]))
            )
        )
        {
            SayYear(ParseNumber(p, n)); // BME280, WS2812, 74HC595, 1080p
            position = p + n;
            return true;
        }
        long value = ParseNumber(q, n);
        q += n;
        int beforeCommas = n; // from here n counts the digits behind the commas too
        if (n <= 3)
        {
            while (n < 7 && _text[q] == ',' && CountDigits(q + 1) == 3)
            {
                value = (value * 1000) + ParseNumber(q + 1, 3);
                q += 4;
                n += 3;
            }
        }
        int places = _text[q] == '.' ? CountDigits(q + 1) : 0;
        r = places > 0 ? q + 1 + places : q; // behind the decimals
        ReadOnlySpan<byte> big = default;
        if (isPrice && _text[r] == ' ')
        {
            int mark = Find("Mmillion Bbillion."u8, r + 1);
            if (mark != 0)
                big = mark == 'M' ? "million"u8 : "billion"u8;
        }
        if (isPrice && _text[q] == 's' && !IsAlpha(_text[q + 1])) // the mid $200s
        {
            SayCount(value);
            _output.PushPlural();
            position = q + 1;
            return true;
        }
        // 12,500 or 10000; 48213 stays digit by digit.
        bool grouped = n > beforeCommas || (n > 4 && _text[q - 1] == '0' && _text[q - 2] == '0');
        if (isPrice ? big.IsEmpty && currency[0] == 'd' && n <= 3 : !grouped)
            return false;
        SayCount(value);
        bool hasPlaces = r != q;
        if (hasPlaces && (!isPrice || !big.IsEmpty || places != 2))
        {
            Say("point"u8);
            SayDigits(q + 1, places);
            places = 0;
        }
        if (!big.IsEmpty)
        {
            Say(big);
            r += 1 + big.Length;
        }
        if (isPrice)
        {
            Say(value == 1 && big.IsEmpty ? currency[..^1] : currency);
            if (hasPlaces && places == 2 && big.IsEmpty)
            {
                Say("and"u8);
                SayUpTo99(ParseNumber(q + 1, 2), false);
                Say(currency[0] == 'p' ? "pence"u8 : "cents"u8);
            }
        }
        position = r;
        return true;
    }

    /// <summary>Right behind a number: ranges, fractions, the 1990s, 7 am, 5 km. q is the end of that number, n the letters at p.</summary>
    /// <remarks>Clears <paramref name="behindNumber"/> when the s at p is a letter of its own: iPhone 5s.</remarks>
    private readonly bool ReadBehindNumber(ref int position, int q, int n, ref bool behindNumber)
    {
        int p = position,
            s = q;
        while (s > 0 && IsDigit(_text[s - 1]))
            s--;
        int digits = q - s,
            dash = DashLength(p);
        byte before = _text[s > 0 ? s - 1 : s];
        // 10-20, 2019-2021, but no third number of a row: 0x93 is the last byte of an en dash.
        if (dash != 0 && before != '-' && before != 0x93 && !IsAlpha(before))
        {
            int next = CountDigits(p + dash);
            if (
                next > 0
                && (next == digits || next + digits < 5 || (digits == 3 && next == 4))
                && next < 5
                && _text[p + dash + next] != '-'
            )
            {
                Say("to"u8);
                position = p + dash;
                return true;
            }
        }
        if (
            _text[p] == '/'
            && digits == 1
            && _text[p + 1] is >= (byte)'2' and <= (byte)'4'
            && !IsDigit(_text[p + 2])
            && _text[p + 2] != '/'
        ) // 1/2, 2/3, 3/4
        {
            SayEntry(Units, _text.Slice(p + 1, 1), _text[s] != '1');
            position = p + 2;
            return true;
        }
        if (p == q && _text[p] == 's' && n == 1) // the 1990s, the 80s; "wait 30s" = seconds
        {
            // In front of "30s" both kinds make it seconds, behind it only B: wait 30s, 30s timer.
            ReadOnlySpan<byte> cues =
                "Afor wait every after within in hold about to Btimer left remaining countdown then."u8;
            int next = p + 1 + (_text[p + 1] == ' ' ? 1 : 0),
                previous = WordBefore(s);
            bool seconds =
                Find(cues, next) == 'B'
                || (
                    Find(cues, previous) != 0
                    && (!IsAlpha(_text[next]) || Find(Tables.CxWords, next) != 0)
                );
            if (digits > 3)
                seconds = false;
            if (s > 0 && _text[s - 1] == '.')
                seconds = true; // 22.1s
            bool plural =
                digits > 1
                    ? _text[q - 1] == '0' || digits > 2
                    : !IsUpper(_text[previous])
                        && !IsUpper(_text[_text[previous] != 0 ? previous + 1 : previous]);
            if (!seconds && plural) // the 80s, open 3s; not iPhone 5s
            {
                _output.PushPlural();
                position = p + 1;
                return true;
            }
            behindNumber = seconds || digits > 1; // else a letter: iPhone 5s
        }
        if (n <= 2 && (_text[p] is (byte)'a' or (byte)'p')) // 7 am, 7am, 9 a.m.
        {
            int e = p + 1;
            if (_text[e] == '.')
                e++;
            if (_text[e] == 'm' && !IsAlpha(_text[e + 1]))
            {
                Span<byte> name = stackalloc byte[12];
                SayLetters(_text[p] == 'a' ? "AM"u8 : "PM"u8);
                e++;
                if (
                    _text[e] == '.'
                    && _text[e - 2] == '.'
                    && (
                        IsInsideSentence(e)
                        || FindDate(e + (_text[e + 1] != 0 ? 2 : 0), name, out _) != 0
                    )
                )
                    e++;
                position = e;
                return true;
            }
        }
        if (n > 0 && behindNumber)
        {
            bool one = digits == 1 && _text[s] == '1' && (s == 0 || IsSpace(_text[s - 1]));
            bool plural = !one && Find("Aa an."u8, WordBefore(s)) == 0;
            if (SayEntry(Units, _text.Slice(p, n), plural))
            {
                p += n;
                if (_text[p] == '/' && _text[p + 1] == 'h' && !IsAlpha(_text[p + 2]))
                {
                    Say("per"u8);
                    Say("hour"u8);
                    p += 2;
                }
                else if (_text[p] == '.' && IsInsideSentence(p))
                    p++;
                position = p;
                return true;
            }
        }
        return false;
    }
}

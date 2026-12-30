using static Kanti.Tts.Text.Letters;
using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>The classes of the words in Tables.CxWords and Tables.CxEnds.</summary>
internal static class WordClass
{
    public const int The = 'A',
        These = 'B',
        This = 'C',
        To = 'D',
        Of = 'E',
        Will = 'F',
        We = 'G',
        You = 'H',
        He = 'I',
        Is = 'J',
        Have = 'K';
    public const int In = 'L',
        And = 'M',
        Me = 'N',
        Not = 'O',
        Very = 'P',
        Nouns = 'Q',
        Adjective = 'R',
        Other = 'S',
        Past = 'T',
        Mark = 'U',
        Comma = 'V';

    public static bool IsFinite(int k) => k is Is or Will or Have or Past;
}

/// <summary>
/// Words with two pronunciations (lives, read, record, use, close...), chosen from the neighbouring words. For most of them the
/// noun or adjective (sense A) and the verb (sense B) compete: the classes of the word before and the word after each add a small
/// score, plus a bias per word; B wins above 0. A few words have their own rule.
/// </summary>
internal ref partial struct TextNormalizer
{
    // Kinds of word in the table.
    private const int NounOrVerb = 0,
        CueOnly = 1,
        ReadKind = 2,
        UsedKind = 3,
        DoesKind = 4,
        AdjectiveKind = 5,
        CapitalKind = 6,
        LeadKind = 7;

    // Head byte of an entry: the kind (three bits), two flags, and from bit 5 up the bias toward sense B, plus 4.
    private const int KindBits = 7,
        EndingsKeepSenseA = 8,
        HasCues = 16,
        BiasShift = 5;

    // The endings a word of the table may have, marked: -s, -'s, -ed, -er, -ing, -ly.
    private static ReadOnlySpan<byte> Endings => "Ss A's Ded Rer Iing Lly."u8;

    // At most Window words are looked at. Edge marks stand in front of them and behind them, so that neighbours can be
    // read without a check.
    private const int Window = 48,
        Edge = 4;

    // Score for "verb": the word before a bare form / an -s form, then the word after a bare form / an -s form.
    private static ReadOnlySpan<sbyte> Scores =>
        [
            // the these this to of will we you he is have in and me not very Ns adj X past . ,
            -7,
            -5,
            -3,
            7,
            -6,
            7,
            5,
            5,
            3,
            -5,
            -5,
            -6,
            0,
            2,
            0,
            -5,
            2,
            -4,
            -1,
            -1,
            1,
            -1,
            -7,
            -5,
            4,
            -3,
            -6,
            -3,
            5,
            6,
            6,
            -5,
            -5,
            -6,
            0,
            0,
            0,
            -4,
            -3,
            -4,
            -1,
            -1,
            -1,
            -1,
            4,
            4,
            1,
            0,
            -6,
            -5,
            0,
            3,
            0,
            -5,
            -4,
            0,
            0,
            4,
            2,
            0,
            1,
            1,
            1,
            1,
            0,
            0,
            4,
            4,
            1,
            0,
            -6,
            -5,
            0,
            3,
            0,
            -5,
            -4,
            -1,
            0,
            4,
            0,
            0,
            1,
            1,
            1,
            1,
            -1,
            -1,
        ];

    private static int Score(int row, int wordClass) => Scores[(row * 22) + wordClass - 'A'];

    private readonly void SayInContext(ReadOnlySpan<byte> low, int at)
    {
        Span<byte> phonemes = stackalloc byte[64];
        int n = ReadHomograph(low, at, phonemes, WordReader.MaxPhonemes);
        if (n == 0)
            Say(low);
        else
            SayPhonemes(phonemes[..n]);
    }

    /// <summary>Appends a table symbol: a phoneme, or from 53 up a pair of others.</summary>
    private static int Expand(byte symbol, Span<byte> output, int length, int capacity)
    {
        if (symbol < P.Count)
        {
            if (length < capacity)
                output[length++] = symbol;
            return length;
        }
        int pair = (symbol - P.Count) * 2;
        if (pair >= Tables.CxPairs.Length)
            return length;
        length = Expand(Tables.CxPairs[pair], output, length, capacity);
        return Expand(Tables.CxPairs[pair + 1], output, length, capacity);
    }

    /// <summary>Phonemes of the zero-terminated word when it is in the table, else 0.</summary>
    /// <remarks>
    /// An entry of Tables.CxTab is its length, then the word, the head byte, the symbols of sense A, those of sense B and the
    /// cue list. Bit 7 marks the last byte of the word and of each sense.
    /// </remarks>
    private readonly int ReadHomograph(
        ReadOnlySpan<byte> low,
        int at,
        Span<byte> output,
        int capacity
    )
    {
        ReadOnlySpan<byte> table = Tables.CxTab;
        for (int entry = 0; table[entry] != 0; entry += table[entry] + 1)
        {
            int q = entry + 1,
                r = 0,
                unit,
                last;
            while (true)
            {
                unit = table[q++];
                last = unit & 0x7F;
                if (low[r] != last || (unit & 0x80) != 0)
                    break;
                r++;
            }
            if (low[r] == last)
                r++;
            else if (unit != ('e' | 0x80) || low[r] != 'i')
                continue; // no match; but us-ing, separat-ing
            int head = table[q++],
                kind = head & KindBits,
                ending = 0;
            if (low[r] == last && kind == NounOrVerb)
                r++; // permit-t-ed, rebel-l-ing
            if (low[r] != 0)
            {
                if (last == 'e' && (low[r] is (byte)'d' or (byte)'r'))
                    r--; // use-d -> ed
                ending = WordList.Find(Endings, low[r..]);
                if (
                    ending == 0
                    || (kind != NounOrVerb && ending > 'D' && ending != 'S')
                    || (kind != NounOrVerb && ending == 'D')
                    || (ending == 'R' && low[2] == 'v')
                )
                    continue; // Dover
            }
            int b = q,
                n = 0; // q = sense A, b = sense B, then cues
            while ((table[b++] & 0x80) == 0) { }
            while ((table[b + n++] & 0x80) == 0) { }
            bool verb = ending switch
            {
                'D' or 'I' or 'R' => (head & EndingsKeepSenseA) == 0
                    && !(ending == 'R' && low[1] == 'l'), // clos-er
                'L' or 'A' => false,
                not 0 when kind != NounOrVerb || (head & EndingsKeepSenseA) != 0 => false,
                _ => IsVerb(
                    kind,
                    (head >> BiasShift) - 4,
                    ending == 'S',
                    (head & HasCues) != 0 ? table[(b + n)..] : default,
                    at
                ),
            };
            bool fullAte = verb && table[b] == 0x80; // sense B = sense A with a full "ate"
            if (verb && !fullAte)
                q = b;
            n = 0;
            do
            {
                unit = table[q++];
                if ((unit & 0x7F) != 0)
                    n = Expand((byte)(unit & 0x7F), output, n, capacity - WordReader.EndingRoom);
            } while ((unit & 0x80) == 0);
            if (n == 0)
                return 0; // sense A is what the dictionary says
            if (fullAte)
            {
                output[n - 2] = P.Stress2;
                output[n - 1] = P.E;
                output[n++] = P.Ih;
                output[n++] = P.T;
            }
            return AppendEnding(ending, output, n, capacity);
        }
        return 0;
    }

    /// <summary>Adds the sound of the ending with this mark in Endings. Returns the new length.</summary>
    private static int AppendEnding(int ending, Span<byte> output, int n, int capacity)
    {
        switch (ending)
        {
            case 'S' or 'A':
                return P.AppendPlural(output, n, capacity);
            case 'D':
                return P.AppendPast(output, n, capacity);
            case 'R':
                output[n++] = P.Er;
                break;
            case 'L':
                output[n++] = P.L;
                output[n++] = P.I;
                break;
            case 'I':
                output[n++] = P.Ih;
                output[n++] = P.Ng;
                break;
            default:
                break;
        }
        return n;
    }

    /// <summary>Which sense has the word at <paramref name="at"/>? True = B, mostly the verb.</summary>
    /// <remarks>
    /// The marks in a word's cue list say where the words behind them count, and what a hit adds to the bias toward sense B:
    /// S (+20) and T (-40) any other word of the text, N (+20) and M (-40) the next word, P (-40) the word before. For a
    /// CueOnly word a P hit decides for sense A.
    /// </remarks>
    private readonly bool IsVerb(int kind, int bias, bool sForm, ReadOnlySpan<byte> cue, int at)
    {
        Span<byte> c = stackalloc byte[Window + (2 * Edge)];
        Span<int> w = stackalloc int[Window + (2 * Edge)];
        int me = ClassifyWords(c, w, cue, at, ref bias);

        int after = c[me + 1],
            a = me - 1,
            auxiliary = 0;
        while (a > 2 && c[a] == WordClass.Not)
            a--; // step over adverbs
        for (int i = 1; i < 4 && a > i; i++)
        {
            if (c[a - i] == WordClass.Will)
                auxiliary = 5;
        }
        int second = c[a - 1];
        if (!cue.IsEmpty && after < WordClass.Mark)
        {
            int k = Find(cue, w[me + 1], WordList.Match.Start);
            if (k == 'N')
                bias += 20;
            if (k == 'M')
                bias -= 40;
        }
        int previous = w[a],
            stepped = a < me - 1 ? 1 : 0;
        int before =
            c[a] == WordClass.To
            && Find("Adue according thanks prior access comes."u8, w[a - 1]) != 0
                ? WordClass.In
                : c[a]; // "due to import laws"
        bool cued =
            !cue.IsEmpty
            && before < WordClass.Mark
            && Find(cue, previous, WordList.Match.Start) == 'P';
        switch (kind)
        {
            case NounOrVerb:
                break;
            case UsedKind: // "I used to live", "am used to the noise", but "is used to cut"
                return after == WordClass.To
                    && (
                        before != WordClass.Is
                        || c[me + 2] <= WordClass.This
                        || c[me + 2] is WordClass.You or WordClass.Me
                        || Find("Aing."u8, w[me + 2], WordList.Match.End) != 0
                    );
            case DoesKind: // "the does", "two does"
                return before == WordClass.The;
            case CapitalKind:
                return IsUpper(_text[at]) && (at != 0 || Score(2, after) < 3);
            case ReadKind: // past tense: "she read", "has read", "I read it yesterday"
                if (before is WordClass.Have or WordClass.Is)
                    return true;
                if (
                    before == WordClass.Other
                    && after >= WordClass.Mark
                    && second <= WordClass.These
                )
                    return false; // "a good read."
                if (before is WordClass.He or WordClass.Other or WordClass.This)
                    return auxiliary == 0;
                return auxiliary == 0
                    && before is > WordClass.To and < WordClass.Mark and not WordClass.Will
                    && bias > 0;
            case LeadKind
                when (
                    before is WordClass.In or WordClass.Of
                    || (before == WordClass.And && _text[previous + 1] == 's')
                )
                    && after != WordClass.Other:
                return true; // made of lead
            case AdjectiveKind
                when (before is WordClass.Is or WordClass.Very)
                    && after is not (WordClass.Other or WordClass.Nouns):
                return true;
            case CueOnly when cued:
                return false;
            default:
                return bias > 0;
        }

        if (cued)
            bias -= 40;
        if (sForm && bias < 0 && cue.IsEmpty)
            bias = 0; // that bias is for the adjective
        return bias
                + ScoreNounOrVerb(c, w, me, at, before, previous, second, auxiliary, bias, sForm)
                + stepped
            > 0;
    }

    /// <summary>
    /// Fills the classes and places of the words of the text (a clause mark is a Mark, and so is all in front of the first and
    /// behind the last word), of a long text only those near the word at <paramref name="at"/>,
    /// and returns the index of that word. Cue words anywhere in the text change the bias.
    /// </summary>
    private readonly int ClassifyWords(
        Span<byte> c,
        Span<int> w,
        ReadOnlySpan<byte> cue,
        int at,
        ref int bias
    )
    {
        c.Fill(WordClass.Mark);
        w.Fill(_end);
        int n = Edge,
            me = 0,
            p = 0;
        while (_text[p] != 0)
        {
            int start = p,
                k;
            if (!IsWordCharacter(_text[p]) || _text[p] == '\'')
            {
                k =
                    _text[p] == ',' ? WordClass.Comma
                    : _text[p] is (byte)'.' or (byte)'!' or (byte)'?' or (byte)':' or (byte)';'
                        ? WordClass.Mark
                    : 0;
                p++;
            }
            else
            {
                while (IsWordCharacter(_text[p]))
                    p++;
                if (at >= start && at < p)
                {
                    me = n;
                    start = at;
                }
                else if (!cue.IsEmpty)
                {
                    int topic = Find(cue, start, WordList.Match.Start);
                    if (topic == 'S')
                        bias += 20;
                    if (topic == 'T')
                        bias -= 40;
                }
                k = IsDigit(_text[start]) ? WordClass.The : Find(Tables.CxWords, start);
                if (k == 0)
                    k = Find(Tables.CxEnds, start, WordList.Match.End);
                if (k == 0)
                    k = WordClass.Other;
            }
            if (k != 0 && n < Window + Edge)
            {
                w[n] = start;
                c[n++] = (byte)k;
            }
            if (n > Window && me == 0) // long text: the last words become the front edge
            {
                c.Slice(n - Edge, Edge).CopyTo(c);
                w.Slice(n - Edge, Edge).CopyTo(w);
                n = Edge;
                c[Edge..].Fill(WordClass.Mark);
            }
        }
        return me;
    }

    /// <summary>Noun or verb: the score of the neighbours. Above 0, together with the bias, means verb.</summary>
    /// <param name="c">Classes of the words.</param>
    /// <param name="w">Where each of them starts in the text.</param>
    /// <param name="me">The index of the word itself.</param>
    /// <param name="at">Where the word itself starts.</param>
    /// <param name="before">Class of the word before, adverbs stepped over.</param>
    /// <param name="previous">Where that word starts.</param>
    /// <param name="second">Class of the second word before.</param>
    /// <param name="auxiliary">Score for a "will" close before.</param>
    /// <param name="bias">Of the word, toward the verb.</param>
    /// <param name="sForm">The word has an -s ending.</param>
    private readonly int ScoreNounOrVerb(
        ReadOnlySpan<byte> c,
        ReadOnlySpan<int> w,
        int me,
        int at,
        int before,
        int previous,
        int second,
        int auxiliary,
        int bias,
        bool sForm
    )
    {
        int after = c[me + 1];
        bool finite = false,
            subject = false; // does the clause have another verb?
        int lead = me;
        for (
            ;
            lead > 1
                && c[lead - 1] < WordClass.Mark
                && c[lead - 1] is not (WordClass.And or WordClass.This);
            lead--
        )
        {
            finite |= WordClass.IsFinite(c[lead - 1]);
            subject |= c[lead - 1] is >= WordClass.We and <= WordClass.He;
        }
        int ahead = me + 1;
        while (
            c[ahead] is WordClass.In or WordClass.The
            || ((c[ahead] is WordClass.Other or WordClass.Nouns) && ahead > me + 1)
        )
            ahead++;
        finite |= WordClass.IsFinite(c[ahead]);
        bool relative = c[lead - 1] == WordClass.And && Find("Awhere."u8, w[lead - 1]) != 0;
        lead = me - lead; // words of the clause before this one

        bool upper = IsUpper(_text[previous]),
            upperAfter = IsUpper(_text[w[me + 1]]);
        int score = Score(sForm ? 1 : 0, before);
        if (score < 5 || after is not (WordClass.Is or WordClass.Will or WordClass.Have))
            score += Score(sForm ? 3 : 2, after);
        if (before == WordClass.Other && second <= WordClass.This)
            score += sForm ? 2 : -1; // "my sister lives", "the world record"
        else if (
            sForm
            && (before is WordClass.Other or WordClass.Nouns)
            && upper
            && second != WordClass.Mark
        )
            score += before == WordClass.Other ? 2 : 5; // a name
        if (sForm && before == WordClass.Other)
        {
            if (finite && !(relative && upper))
                score -= 3; // "the tax increases hurt us", not "where Ann lives in Rome is"
            else if (
                lead < 6
                && !subject
                && c[me - lead] != WordClass.In
                && after is not (WordClass.We or WordClass.Comma)
                && (after != WordClass.Mark || second <= WordClass.This)
                && Find(
                    "Aincrease decrease conduct convert produce extract contrast conflict alternate separate live."u8,
                    at,
                    WordList.Match.Start
                ) != 0
            )
            {
                score += 3; // "demand increases in winter"
            }
        }
        if (!sForm && before == WordClass.This && second == WordClass.Nouns)
            score += 8; // "rules that permit"
        if (
            IsUpper(_text[at])
            && before < WordClass.Mark
            && upper
            && (after >= WordClass.Mark || !upperAfter)
        )
            score -= 4; // "Delphian Records"
        if (
            !sForm
            && before >= WordClass.Mark
            && bias < 0
            && after == WordClass.Other
            && IsUpper(_text[at])
            && upperAfter
        )
            score -= 6; // "Project Management"
        if (
            !sForm
            && after == WordClass.Nouns
            && (
                (before >= WordClass.Mark && bias < 0)
                || (
                    WordClass.IsFinite(c[me + 2])
                    && (
                        before is >= WordClass.Mark or WordClass.And
                        || (before == WordClass.Nouns && c[me + 2] != WordClass.Past)
                    )
                )
            )
        )
            score -= 6; // "import duties went up", "contest winners"
        if (!sForm && before > WordClass.This && before is not (WordClass.In or WordClass.Of))
            score += auxiliary; // "why did the soldiers rebel"
        return score;
    }
}

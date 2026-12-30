using P = Kanti.Tts.Text.Phoneme;

namespace Kanti.Tts.Text;

/// <summary>"What time is it?" ends low, like a statement; "Is it late?" ends high.</summary>
internal static class Questions
{
    // What an opening word does. Asks: the question ends low. When: the same, but only if no comma or other clause mark
    // follows ("When is it?", not "When you leave, will you call?"). Joins: the next word opens instead ("And why?").
    private const int Asks = 1,
        When = 2,
        Joins = 3;

    private static readonly (int Kind, byte[] Word)[] Openers =
    [
        (Asks, [P.W, P.Ah, P.T]), // what
        (Asks, [P.W, P.Eh, P.R]), // where
        (Asks, [P.W, P.Ih, P.T, P.Sh]), // which
        (Asks, [P.W, P.A, P.Ih]), // why
        (Asks, [P.H, P.U, P.Long]), // who
        (Asks, [P.H, P.A, P.Uh]), // how
        (When, [P.W, P.Eh, P.N]), // when
        (Joins, [P.Ae, P.N, P.D]), // and
        (Joins, [P.S, P.O, P.Uh]), // so
        (Joins, [P.B, P.Ah, P.T]), // but
    ];

    /// <summary>Gives questions that open with a word like "what" a full stop in place of their question mark.</summary>
    public static void LowerEnds(Span<byte> ids)
    {
        bool opening = true;
        int kind = 0;
        Span<byte> word = stackalloc byte[7];
        for (int i = 0; i < ids.Length; )
        {
            int id = ids[i++];
            if (P.IsSentenceEnd(id))
            {
                if (id == P.Question && kind != 0)
                    ids[i - 1] = P.Dot;
                opening = true;
                kind = 0;
            }
            else if (id is >= P.Comma and < P.Question) // a new clause, with its own opening word
            {
                opening = true;
                if (kind == When)
                    kind = 0;
            }
            else if (id > P.Question) // a word: collect its sounds, without the stresses
            {
                int n = 0;
                for (i--; i < ids.Length && ids[i] > P.Question; i++)
                {
                    if (ids[i] is not (P.Stress1 or P.Stress2) && n < word.Length)
                        word[n++] = ids[i];
                }
                if (!opening)
                    continue;
                opening = false;
                foreach ((int opener, byte[] sounds) in Openers)
                {
                    if (!IsOpener(word[..n], sounds, opener != Joins))
                        continue;
                    if (opener == Joins)
                        opening = true;
                    else
                        kind = opener;
                }
            }
        }
    }

    /// <summary>The word itself, or with an s behind it (what's, who's).</summary>
    private static bool IsOpener(ReadOnlySpan<byte> word, ReadOnlySpan<byte> sounds, bool allowS) =>
        word.StartsWith(sounds)
        && (
            word.Length == sounds.Length
            || (
                allowS
                && word.Length == sounds.Length + 1
                && word[^1] == (sounds[^1] == P.T ? P.S : P.Z)
            )
        );
}

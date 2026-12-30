namespace Kanti.Tts.Text;

/// <summary>A correction to the spelling rules: the letter, and the sound it has.</summary>
internal readonly record struct SpellingFix(byte At, byte Sound);

/// <summary>
/// Spelling rules learned from CMUdict. One decision tree per letter, read from the last letter to the first. A tree asks for
/// the letters around it, the number of vowels before and after, and whether the stress is already placed; a leaf names the sound.
/// </summary>
internal static class SpellingRules
{
    // A sound is a phoneme, or from Complex up one of the sounds in Pairs, or Weak: a vowel that its letter decides.
    private const int Complex = 53,
        Oh = Complex + 5,
        LongU = Complex + 7,
        LongEr = Complex + 8,
        LongI = Complex + 9,
        Weak = 63;

    // A byte of Tables.WxUnits holds a sound and two bits.
    private const int SoundBits = 63,
        Stressed = 0x40,
        LastOfGroup = 0x80;

    // While a word is put together, a sound has its stress in the two high bits.
    private const int MainStress = 0x40,
        SecondStress = 0x80;

    // What a tree node asks. Below EndLetter: is the letter at LetterOffsets this one? Then three nodes each about one letter
    // counted from the end of the word, the sets of letters at SetOffsets, the vowel groups before and behind the letter, the
    // stress, a silent letter behind it, and the vowels up to the stress. Jump stands in front of a node with a long branch.
    private const int Leaf = 0,
        EndLetter = 10,
        LetterSet = 13,
        VowelsBefore = 43,
        VowelsAfter = 46,
        StressPlaced = 50,
        NextSilent = 51,
        Distance = 52,
        Jump = 60;

    private const int MaxLetters = 30,
        Margin = 5;

    private static ReadOnlySpan<sbyte> LetterOffsets => [-4, -3, -2, -1, 1, 2, 3, 4, 5];

    private static ReadOnlySpan<sbyte> SetOffsets => [-2, -1, 1, 2, 3];

    // The two phonemes of the sounds from Complex up to LongI.
    private static ReadOnlySpan<byte> Pairs =>
        [
            Phoneme.Aa,
            Phoneme.Long,
            Phoneme.Ao,
            Phoneme.Long,
            Phoneme.A,
            Phoneme.Uh,
            Phoneme.A,
            Phoneme.Ih,
            Phoneme.E,
            Phoneme.Ih,
            Phoneme.O,
            Phoneme.Uh,
            Phoneme.Ao,
            Phoneme.Ih,
            Phoneme.U,
            Phoneme.Long,
            Phoneme.Er3,
            Phoneme.Long,
            Phoneme.I,
            Phoneme.Long,
        ];

    private static bool IsIn(int letter, int set) => ((Tables.WxSets[set] >> letter) & 1) != 0;

    private static bool IsVowelSound(int sound) => sound >= Complex || Phoneme.IsVowel(sound);

    private static void Push(Span<byte> output, ref int length, int capacity, int id)
    {
        if (length < capacity)
            output[length++] = (byte)id;
    }

    /// <summary>The next node of a tree. A jump is the length of the node's "yes" branch in bits.</summary>
    private static int Node(ref BitReader bits, int vowel, out int jump)
    {
        int s = bits.Symbol(BitReader.NodeBook + vowel);
        jump = 0;
        if (s != Jump)
            return s;
        jump = (int)(bits.Peek() >> 18);
        bits.Move(14);
        return bits.Symbol(BitReader.NodeBook + vowel);
    }

    /// <summary>Where the phonemes of sound c of this letter (1 to 26) start.</summary>
    private static int UnitAt(int letter, int c)
    {
        ReadOnlySpan<byte> units = Tables.WxUnits;
        int q = Tables.WxUnitAt[letter - 1];
        while (c > 0 && q < units.Length - 1)
        {
            if ((units[q++] & LastOfGroup) != 0)
                c--;
        }
        return q;
    }

    /// <summary>Phonemes of the lower-case letters w[0..length], with corrections sorted from the last letter.</summary>
    public static int Read(
        ReadOnlySpan<byte> w,
        int length,
        ReadOnlySpan<SpellingFix> fixes,
        Span<byte> output,
        int capacity
    )
    {
        ReadOnlySpan<byte> units = Tables.WxUnits;
        Span<byte> letters = stackalloc byte[44]; // 1..26, with room on both sides
        Span<byte> sounds = stackalloc byte[32]; // the one chosen for each letter
        Span<byte> u = stackalloc byte[76]; // then those of the whole word in order, with their stress
        Span<byte> from = stackalloc byte[76]; // and the letter each of them is from
        letters.Clear();
        u.Clear();
        from.Clear();
        int vowelsBefore = 0,
            vowelsAfter = 0,
            distance = 0,
            first = -1,
            n = 0,
            fix = 0;
        bool stress = false,
            silent = false;
        uint vowels = 0;
        length = Math.Min(length, MaxLetters);
        for (int i = 0; i < length; i++)
            letters[Margin + i] = (byte)(w[i] - 'a' + 1);
        for (int i = 0; i < length; i++)
        {
            if (IsIn(letters[Margin + i], 0) && !(w[i] == 'u' && i > 0 && w[i - 1] == 'q'))
                vowels |= 1u << i;
        }
        if (length > 2 && w[length - 1] == 'e' && ((vowels >> (length - 2)) & 1) == 0)
            vowels &= ~(1u << (length - 1));
        for (int i = 0; i < length; i++)
        {
            if (((vowels >> i) & 3) == 1)
                vowelsBefore++;
        }

        for (int i = length - 1; i >= 0; i--)
        {
            int at = Margin + i,
                letter = letters[at],
                vowel = IsIn(letter, 0) ? 1 : 0,
                sound;
            if (((vowels >> i) & 3) == 1)
                vowelsBefore--; // groups that end before this letter
            if (fix < fixes.Length && fixes[fix].At == i)
            {
                sound = fixes[fix++].Sound;
            }
            else
            {
                BitReader bits = new(Tables.WxTrees, Tables.WxTreeAt[letter - 1]);
                while (true)
                {
                    int s = Node(ref bits, vowel, out int jump);
                    if (s == Leaf)
                    {
                        sound = bits.Symbol(BitReader.LeafBook + vowel);
                        break;
                    }
                    bool yes;
                    if (s < LetterSet)
                    {
                        int fromEnd = s - EndLetter; // 0 = the last letter
                        int asked =
                            s < EndLetter ? letters[at + LetterOffsets[s - 1]]
                            : length > fromEnd ? letters[Margin + length - 1 - fromEnd]
                            : 0;
                        yes = asked == bits.Symbol(BitReader.LetterBook);
                    }
                    else if (s < VowelsBefore)
                    {
                        int k = s - LetterSet; // every set at every offset
                        yes = IsIn(
                            letters[at + SetOffsets[k % SetOffsets.Length]],
                            k / SetOffsets.Length
                        );
                    }
                    else if (s < VowelsAfter)
                        yes = vowelsBefore > s - VowelsBefore;
                    else if (s < StressPlaced)
                        yes = vowelsAfter > s - VowelsAfter;
                    else if (s == StressPlaced)
                        yes = stress;
                    else if (s == NextSilent)
                        yes = silent;
                    else
                        yes = distance > s - Distance;
                    if (!yes)
                        SkipBranch(ref bits, vowel, jump);
                }
            }
            sounds[i] = (byte)sound;
            if (((vowels >> i) & 1) != 0 && !(i > 0 && ((vowels >> (i - 1)) & 1) != 0))
                vowelsAfter++;
            int q = UnitAt(letter, sound),
                unit;
            silent = units[q] == LastOfGroup; // no phoneme at all
            do // what later letters may ask: stress placed, vowels since
            {
                unit = units[q++];
                if ((unit & Stressed) != 0)
                {
                    stress = true;
                    distance = 0;
                }
                else if (IsVowelSound(unit & SoundBits))
                    distance++;
            } while ((unit & LastOfGroup) == 0);
            distance = Math.Min(distance, 3);
        }

        for (int i = 0; i < length; i++) // all sounds in order; exactly one main stress
        {
            int q = UnitAt(letters[Margin + i], sounds[i]),
                unit;
            do
            {
                unit = units[q++];
                int k = unit & ~LastOfGroup; // the sound and its stress
                if (k != 0 && n < 71)
                {
                    if ((k & Stressed) != 0)
                    {
                        if (first < 0)
                            first = n; // keeps the bit, which is MainStress in u
                        else
                        {
                            k &= SoundBits;
                            if (k is LongEr or LongI)
                                k = k == LongEr ? Phoneme.Er : Phoneme.I;
                        }
                    }
                    u[n] = (byte)k;
                    from[n++] = (byte)i;
                }
            } while ((unit & LastOfGroup) == 0);
        }
        for (int k = 0; first < 0 && k < 2; k++) // no stress: the first full vowel, else the first vowel
        {
            for (int i = 0; i < n && first < 0; i++)
            {
                bool stressable =
                    u[i] >= Complex
                        ? k > 0 || u[i] != Weak
                        : Phoneme.IsVowel(u[i])
                            && (k > 0 || (u[i] != Phoneme.Er && u[i] != Phoneme.I));
                if (!stressable)
                    continue;
                first = i;
                u[i] |= MainStress;
            }
        }
        PlaceSecondStress(w, u, from, n, first);
        return Spell(w, u, from, n, output, capacity);
    }

    private static void SkipBranch(ref BitReader bits, int vowel, int jump)
    {
        for (int open = 1; ; )
        {
            if (jump != 0)
            {
                bits.Move(jump);
                open--;
            }
            if (open == 0)
                return;
            int s = Node(ref bits, vowel, out jump);
            if (s == Leaf)
            {
                bits.Symbol(BitReader.LeafBook + vowel);
                open--;
            }
            else
            {
                if (s < LetterSet)
                    bits.Symbol(BitReader.LetterBook);
                open++;
            }
        }
    }

    /// <summary>
    /// Second stress, where CMUdict mostly has it: a full vowel two or more vowels away from the main stress, or right
    /// behind it inside the word (under-stand, down-load; not win-dow, vid-e-o, val-ue-s).
    /// </summary>
    private static void PlaceSecondStress(
        ReadOnlySpan<byte> w,
        Span<byte> u,
        ReadOnlySpan<byte> from,
        int n,
        int first
    )
    {
        int k = 0; // this vowel, counted from the main stress
        for (int i = 0; i < first; i++)
        {
            if (IsVowelSound(u[i]))
                k--;
        }
        for (int i = 0; i < n; i++)
        {
            int p = u[i] & SoundBits;
            if (!IsVowelSound(p))
                continue;
            if (p == Phoneme.I && (u[i] & MainStress) != 0)
                u[i] = MainStress | LongI; // a stressed i is long
            bool full =
                p >= Complex
                    ? p != Weak || (k < -1 && w[from[i]] == 'i')
                    : p is Phoneme.Ae or Phoneme.Eh or Phoneme.Uh or Phoneme.Ah;
            bool far =
                k < -1 || (k > 0 && (u[i + 1] != 0 ? k > 1 || p != LongU : k > 1 && p != Oh));
            if (full && far)
                u[i] |= SecondStress;
            k++;
        }
    }

    private static int Spell(
        ReadOnlySpan<byte> w,
        ReadOnlySpan<byte> u,
        ReadOnlySpan<byte> from,
        int n,
        Span<byte> output,
        int capacity
    )
    {
        int length = 0;
        for (int i = 0; i < n; i++)
        {
            int p = u[i] & SoundBits,
                next = u[i + 1] & SoundBits,
                previous = i > 0 ? u[i - 1] & SoundBits : 0;
            byte letter = w[from[i]];
            bool longU = p == Weak && letter == 'u' && next == Phoneme.W && w[from[i + 1]] == 'u'; // us-u-al: one long u, no w
            if (longU)
                p = LongU;
            if ((u[i] & (MainStress | SecondStress)) != 0)
            {
                Push(
                    output,
                    ref length,
                    capacity,
                    (u[i] & MainStress) != 0 ? Phoneme.Stress1 : Phoneme.Stress2
                );
            }
            if (p == Weak)
            {
                p = WeakVowel(u, from, i, letter, next, previous);
            }
            else if (p == LongI && next == Phoneme.R && (u[i] & MainStress) != 0)
            {
                p = Phoneme.Ih; // here, zero: like ear
            }
            else if (p >= Complex)
            {
                Push(output, ref length, capacity, Pairs[(p - Complex) * 2]);
                p = Pairs[((p - Complex) * 2) + 1];
            }
            else if (
                p == Phoneme.T
                && i > 0
                && (u[i + 1] & (MainStress | SecondStress)) == 0
                && (previous == Phoneme.R || IsVowelSound(previous))
                && IsVowelSound(next)
                && !(next == Weak && (u[i + 2] & SoundBits) == Phoneme.N)
            )
            {
                p = Phoneme.Flap;
            }
            if (
                p == Phoneme.T
                && i > 0
                && next == Weak
                && u[i + 2] == Phoneme.N
                && (previous == Phoneme.R || (u[i - 1] & MainStress) != 0)
                && previous != Phoneme.N
                && !IsVowelSound(u[i + 3])
            )
            {
                p = Phoneme.Glottal; // button, certain
                i++;
            }
            Push(output, ref length, capacity, p);
            if ((p == Phoneme.Er || (u[i] & SoundBits) == LongEr) && IsVowelSound(next))
                Push(output, ref length, capacity, Phoneme.R);
            if (longU)
                i++;
        }
        return length;
    }

    /// <summary>The weak vowel, by its letter.</summary>
    private static byte WeakVowel(
        ReadOnlySpan<byte> u,
        ReadOnlySpan<byte> from,
        int i,
        byte letter,
        int next,
        int previous
    )
    {
        if ((u[i] & MainStress) != 0)
            return Phoneme.Ah;
        if ((u[i] & SecondStress) != 0)
            return Phoneme.Ih;
        switch (letter)
        {
            case (byte)'u':
                return from[i] == 0 ? Phoneme.Ah : Phoneme.Schwa; // un-, up-
            case (byte)'e':
                if (
                    (next == Phoneme.D && u[i + 2] != Phoneme.Zh)
                    || next == Phoneme.Z
                    || (
                        from[i] == 1
                        && (previous is Phoneme.B or Phoneme.D or Phoneme.R or Phoneme.S)
                    )
                )
                    return Phoneme.IhBar;
                return
                    from[i] == 0
                    || next == Phoneme.D
                    || next is not (0 or Phoneme.L or Phoneme.M or Phoneme.N or Phoneme.S)
                    ? Phoneme.Ih
                    : Phoneme.Schwa;
            case (byte)'i' or (byte)'y':
                return next != Phoneme.L || u[i + 2] != 0 ? Phoneme.Ih : Phoneme.Schwa;
            case (byte)'a':
                return next == Phoneme.D && u[i + 2] == Phoneme.Zh ? Phoneme.Ih : Phoneme.Schwa;
            default:
                return Phoneme.Schwa;
        }
    }
}

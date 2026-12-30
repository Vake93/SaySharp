namespace Kanti.Tts.Text;

/// <summary>The 53 symbols of the voice, in the order the network was trained on.</summary>
internal static class Phoneme
{
    public const byte Pad = 0,
        Space = 1,
        Exclamation = 2,
        Quote = 3,
        Comma = 4,
        Dot = 5,
        Colon = 6,
        Semicolon = 7,
        Question = 8;
    public const byte A = 9,
        B = 10,
        D = 11,
        E = 12,
        F = 13,
        H = 14,
        I = 15,
        J = 16,
        K = 17,
        L = 18,
        M = 19,
        N = 20,
        O = 21,
        P = 22;
    public const byte S = 23,
        T = 24,
        U = 25,
        V = 26,
        W = 27,
        Z = 28,
        Ae = 29,
        Dh = 30,
        Ng = 31,
        TurnA = 32,
        Aa = 33,
        Ao = 34;
    public const byte Schwa = 35,
        Er = 36,
        Eh = 37,
        Er3 = 38,
        G = 39,
        Ih = 40,
        R = 41,
        Flap = 42,
        Sh = 43,
        Uh = 44,
        Ah = 45;
    public const byte Zh = 46,
        Glottal = 47,
        Stress1 = 48,
        Stress2 = 49,
        Long = 50,
        Th = 51,
        IhBar = 52;
    public const int Count = 53;

    /// <summary>A mark that ends a clause or a sentence: ! " , . : ; ?</summary>
    public static bool IsMark(int id) => id is >= Exclamation and <= Question;

    public static bool IsSentenceEnd(int id) => id is Dot or Question or Exclamation;

    public static bool IsVowel(int id) =>
        id
            is A
                or E
                or I
                or O
                or U
                or Ae
                or TurnA
                or Aa
                or Ao
                or Schwa
                or Er
                or Eh
                or Er3
                or Ih
                or Uh
                or Ah
                or IhBar;

    private static bool IsSibilant(int id) => id is S or Z or Sh or Zh;

    private static bool IsVoiceless(int id) => id is P or T or K or F or Th or S or Sh;

    /// <summary>Adds the sound of a plural or possessive s. Returns the new length.</summary>
    public static int AppendPlural(Span<byte> ids, int length, int capacity)
    {
        if (length <= 0)
            return length;
        byte last = ids[length - 1];
        if (IsSibilant(last))
        {
            if (length < capacity)
                ids[length++] = IhBar;
            if (length < capacity)
                ids[length++] = Z;
        }
        else if (length < capacity)
        {
            ids[length++] = IsVoiceless(last) ? S : Z;
        }
        return length;
    }

    /// <summary>Adds the sound of a past tense -ed. Returns the new length.</summary>
    public static int AppendPast(Span<byte> ids, int length, int capacity)
    {
        if (length <= 0)
            return length;
        byte last = ids[length - 1];
        if (last is T or D or Flap)
        {
            if (last == T && length >= 2 && IsVowel(ids[length - 2]))
                ids[length - 1] = Flap;
            if (length < capacity)
                ids[length++] = IhBar;
            if (length < capacity)
                ids[length++] = D;
        }
        else if (length < capacity)
        {
            ids[length++] = IsVoiceless(last) ? T : D;
        }
        return length;
    }
}

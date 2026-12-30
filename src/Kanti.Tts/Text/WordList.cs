namespace Kanti.Tts.Text;

/// <summary>
/// Searches lists written as one string: "Kword word Kword ... .", where the capital K marks the words behind it.
/// </summary>
internal static class WordList
{
    public enum Match
    {
        Whole,

        /// <summary>An item may be only the start of the word.</summary>
        Start,

        /// <summary>An item may be only the end of the word.</summary>
        End,
    }

    /// <summary>The mark of the word at the start of <paramref name="word"/>, or 0 when the list does not have it.</summary>
    /// <remarks>
    /// The word ends at the first byte that is not a letter, digit or apostrophe, and there must be one in the span. Its
    /// capitals match the lower-case items of the list.
    /// </remarks>
    public static int Find(
        ReadOnlySpan<byte> list,
        ReadOnlySpan<byte> word,
        Match match = Match.Whole
    )
    {
        int mark = 0,
            n = 0,
            p = 0;
        while (Letters.IsWordCharacter(word[n]))
            n++;
        while (true)
        {
            byte c = list[p];
            if (c == ' ')
                c = list[++p];
            if (c == '.')
                return 0;
            if (Letters.IsUpper(c))
            {
                mark = c;
                p++;
            }
            int i = 0;
            while (list[p + i] >= 'a' || list[p + i] == '\'')
                i++;
            if (match == Match.Whole ? i == n : i <= n)
            {
                int from = match == Match.End ? n - i : 0,
                    k = i;
                while (k > 0 && Letters.ToLower(word[from + k - 1]) == list[p + k - 1])
                    k--;
                if (k == 0)
                    return mark;
            }
            p += i;
        }
    }
}

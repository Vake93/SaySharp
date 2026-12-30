using System.Text;
using Kanti.Tts.Engine;

namespace Kanti.Tts.Text;

/// <summary>
/// Cuts text into pieces the voice can speak in one go. Up to MaxBytes of text, what the C version speaks in full gives the same
/// pieces. Text with more bytes, or with more than the 1,023 phonemes where C cuts it off, is first split, behind a sentence when
/// possible, and every part is read as a text of its own.
/// </summary>
internal sealed class SpokenText
{
    // Far more than 1,023 phonemes of ordinary text take up. Looking no further keeps the time for long text in proportion to
    // its length.
    private const int MaxBytes = 4096;

    private readonly PhonemeBuffer _phonemes = new();
    private readonly byte[] _text = new byte[MaxBytes + TextNormalizer.Padding];
    private readonly byte[] _ids = new byte[PhonemeBuffer.Capacity + 1];

    /// <summary>Calls <paramref name="speak"/> with the phonemes of every piece, between edge symbols, and what to add to the seed.</summary>
    public void Read(string text, Action<ReadOnlySpan<byte>, uint> speak)
    {
        // A zero would end the text, as in C.
        byte[] bytes = Encoding.UTF8.GetBytes(text.Replace('\0', ' '));
        for (int at = 0; at < bytes.Length; )
            at += ReadPart(bytes.AsSpan(at), speak);
    }

    /// <summary>The phonemes of a whole text with edge symbols, as the C version finds them: what does not fit is lost. For tests.</summary>
    public ReadOnlySpan<byte> GetPhonemes(string text)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(text);
        byte[] padded = new byte[bytes.Length + TextNormalizer.Padding];
        bytes.CopyTo(padded, 0);
        TextNormalizer reader = new(padded, _phonemes);
        reader.Read();
        return _phonemes.Ids;
    }

    private int ReadPart(ReadOnlySpan<byte> text, Action<ReadOnlySpan<byte>, uint> speak)
    {
        int length = Math.Min(text.Length, MaxBytes);
        bool mustSplit = length < text.Length;
        while (true)
        {
            Array.Clear(_text);
            text[..length].CopyTo(_text);
            TextNormalizer reader = new(
                _text.AsSpan(0, length + TextNormalizer.Padding),
                _phonemes
            );
            if (reader.Read() && !mustSplit)
                break;
            mustSplit = false;
            length =
                reader.SentenceSplit > 0 ? reader.SentenceSplit
                : reader.ClauseSplit > 0 ? reader.ClauseSplit
                : reader.SpaceSplit > 0 ? reader.SpaceSplit
                : reader.TokenSplit > 0 ? reader.TokenSplit
                : Math.Max(1, length / 2); // one endless token, such as a number of 5,000 digits
        }
        SpeakPart(speak);
        return length;
    }

    private void SpeakPart(Action<ReadOnlySpan<byte>, uint> speak)
    {
        if (_phonemes.Length < 3)
            return; // nothing but edge symbols
        Span<byte> ids = _ids;
        _phonemes.Ids.CopyTo(ids);
        int n = _phonemes.Length - 1; // the phonemes are ids[1..n], without the edge symbols
        if (!Phoneme.IsMark(ids[n - 1]))
            ids[n++] = Phoneme.Dot; // without a mark the last sound runs into noise
        Questions.LowerEnds(ids[..n]);

        const int most = Synthesizer.MaxPhonemes - 2; // a piece gets edge symbols of its own
        Span<byte> piece = stackalloc byte[Synthesizer.MaxPhonemes];
        for (int start = 1; start < n; )
        {
            int end = n - start > most ? FindSplit(ids, start, start + most) : n;
            piece.Clear();
            ids[start..end].CopyTo(piece[1..]);
            speak(piece[..(end - start + 2)], (uint)start);
            start = end;
            while (start < n && ids[start] == Phoneme.Space)
                start++;
        }
    }

    /// <summary>The last sentence end, else clause mark, else space, that fits.</summary>
    private static int FindSplit(ReadOnlySpan<byte> ids, int start, int end)
    {
        int sentence = 0,
            clause = 0,
            space = 0;
        for (int i = start + 20; i < end; i++) // no split that leaves a very short piece
        {
            if (Phoneme.IsSentenceEnd(ids[i]))
                sentence = i + 1;
            if (ids[i] is >= Phoneme.Comma and <= Phoneme.Question)
                clause = i + 1;
            if (ids[i] == Phoneme.Space)
                space = i + 1;
        }
        return sentence > 0 ? sentence
            : clause > 0 ? clause
            : space > 0 ? space
            : end;
    }
}

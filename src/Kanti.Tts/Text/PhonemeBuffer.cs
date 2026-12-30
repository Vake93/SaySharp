namespace Kanti.Tts.Text;

/// <summary>The phonemes of one stretch of text. It holds as many as the buffer of the C version.</summary>
internal sealed class PhonemeBuffer
{
    public const int Capacity = 1023;

    private readonly byte[] _ids = new byte[Capacity + 1]; // one more for the closing symbol
    private bool _needSpace;

    public int Length { get; private set; }

    public bool IsFull => Length >= Capacity;

    /// <summary>A phoneme did not fit and was lost.</summary>
    public bool Overflowed { get; private set; }

    public ReadOnlySpan<byte> Ids => _ids.AsSpan(0, Length);

    public void Clear()
    {
        Length = 0;
        _needSpace = false;
        Overflowed = false;
    }

    public void Push(byte id)
    {
        if (Length < Capacity)
            _ids[Length++] = id;
        else
            Overflowed = true;
    }

    public void BeginWord()
    {
        if (_needSpace && Length > 1 && _ids[Length - 1] != Phoneme.Space)
            Push(Phoneme.Space);
        _needSpace = true;
    }

    public void PushMark(byte id)
    {
        if (Length > 1 && _ids[Length - 1] == Phoneme.Space)
            Length--;
        // "..." and "!!" count once.
        if (Length <= 1 || _ids[Length - 1] != id)
            Push(id);
        _needSpace = true;
    }

    public void PushPlural()
    {
        if (Length == 0)
            return;
        // The sound depends on the last one. It is added to a copy and then pushed, so that Push sees what does not fit.
        Span<byte> end = [_ids[Length - 1], 0, 0];
        int n = Phoneme.AppendPlural(end, 1, end.Length);
        for (int i = 1; i < n; i++)
            Push(end[i]);
    }

    /// <summary>Drops a space at the end and adds the closing symbol.</summary>
    public void Close()
    {
        if (Length > 1 && _ids[Length - 1] == Phoneme.Space)
            Length--;
        _ids[Length++] = Phoneme.Pad;
    }
}

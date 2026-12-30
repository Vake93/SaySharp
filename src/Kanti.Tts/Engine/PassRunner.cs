namespace Kanti.Tts.Engine;

/// <summary>
/// Runs a stack of passes over rows that come in a few at a time. A pass answers a row only when it has the Reach rows after it,
/// so it answers Reach rows late, and it keeps the last 2 * Reach rows of its input for the next call.
/// </summary>
/// <remarks>
/// The rows that come out are therefore behind the rows that went in by the sum of the passes' Reach. To get the last rows of a
/// sentence, the caller pushes zero rows after it until <c>total</c> rows have come out.
/// </remarks>
internal sealed class PassRunner
{
    private readonly PassStack _stack;
    private readonly LayerRunner _layers;
    private readonly float[][] _history;
    private readonly float[] _rows,
        _filtered,
        _hidden; // _rows: a pass's history, then the new rows
    private readonly int[] _received,
        _sent; // per pass: rows taken in and answered since Reset

    public PassRunner(PassStack stack, LayerRunner layers)
    {
        _stack = stack;
        _layers = layers;
        int channels = stack.Channels;
        _history = [.. stack.Passes.Select(p => new float[2 * p.Reach * channels])];
        _rows = new float[((2 * stack.Passes.Max(p => p.Reach)) + Synthesizer.MaxRows) * channels];
        _filtered = new float[Synthesizer.MaxRows * channels];
        _hidden = new float[Synthesizer.MaxRows * stack.Passes.Max(p => p.Up.Outputs)];
        _received = new int[stack.Passes.Length];
        _sent = new int[stack.Passes.Length];
    }

    public void Reset()
    {
        foreach (float[] h in _history)
            Array.Clear(h);
        Array.Clear(_received);
        Array.Clear(_sent);
    }

    /// <summary>
    /// Takes <paramref name="count"/> rows from x (rows after the end of the sentence are zero) and leaves in x the rows that became
    /// ready, normalised and scaled by the stack's last gain. Returns their count, which at the end of the sentence can be larger
    /// than what was left of it: the caller drops the rest.
    /// </summary>
    public int Push(Span<float> x, int count, int total)
    {
        int channels = _stack.Channels;
        for (int i = 0; i < _stack.Passes.Length; i++)
        {
            Pass pass = _stack.Passes[i];
            float[] history = _history[i];
            // The pass sees its history and then the new rows; the last of these are its history next time.
            history.CopyTo(_rows, 0);
            x[..(count * channels)].CopyTo(_rows.AsSpan(history.Length));
            _rows.AsSpan(count * channels, history.Length).CopyTo(history);
            // The first answer is for the sentence's row `first`; rows before row 0 have none.
            int first = _received[i] - pass.Reach,
                skip = first < 0 ? Math.Min(-first, count) : 0;
            int ready = Math.Max(0, Math.Min(count - skip, total - _sent[i]));
            if (ready > 0)
                Run(pass, (pass.Reach + skip) * channels, x, ready);
            _received[i] += count;
            _sent[i] += ready;
            count -= skip; // the next pass gets this many rows, zeros after the ready ones
            if (count <= 0)
                return 0;
            x[(ready * channels)..(count * channels)].Clear();
        }
        for (int j = 0; j < count; j++)
        {
            Span<float> row = x.Slice(j * channels, channels);
            VoiceMath.Normalize(row);
            for (int i = 0; i < channels; i++)
                row[i] *= _stack.Gain[i];
        }
        return count;
    }

    /// <summary>The rows from index <paramref name="start"/> of _rows (in values, not rows) go through the pass into y.</summary>
    private void Run(Pass pass, int start, Span<float> y, int count)
    {
        int channels = _stack.Channels,
            taps = pass.Taps,
            step = pass.Dilation * channels;
        for (int j = 0; j < count; j++)
        {
            Span<float> t = _filtered.AsSpan(j * channels, channels);
            int first = start + (j * channels) - (taps / 2 * step);
            VectorMath.Filter(t, pass.Filter, _rows.AsSpan(first), step, taps, pass.FilterScale);
            VoiceMath.Normalize(t);
            VectorMath.MultiplyAdd(t, pass.Gain, pass.Offset);
        }
        int hidden = pass.Up.Outputs; // from here on _filtered takes what the matrices add to the input
        _layers.Run(pass.Up, _filtered, count, channels, _hidden, hidden);
        VoiceMath.Gelu(_hidden.AsSpan(0, count * hidden));
        _layers.Run(pass.Down, _hidden, count, hidden, _filtered, channels);
        for (int j = 0; j < count; j++)
        {
            int at = j * channels;
            VectorMath.AddScaled(
                y.Slice(at, channels),
                _rows.AsSpan(start + at),
                _filtered.AsSpan(at),
                pass.OutputGain
            );
        }
    }
}

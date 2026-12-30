using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kanti.Tts.Engine;

/// <summary>
/// Loops over many values at once. Each value goes through the same steps in the same order as in the C version, so the results are
/// the same bits. Sums over a row are not done here: their order matters.
/// </summary>
internal static class VectorMath
{
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static float MaxMagnitude(ReadOnlySpan<float> x)
    {
        ReadOnlySpan<Vector<float>> v = MemoryMarshal.Cast<float, Vector<float>>(x);
        Vector<float> most = Vector<float>.Zero;
        foreach (Vector<float> part in v)
            most = Vector.Max(most, Vector.Abs(part));
        float max = 0.0f;
        for (int i = 0; i < Vector<float>.Count; i++)
            max = MathF.Max(max, most[i]);
        for (int i = v.Length * Vector<float>.Count; i < x.Length; i++)
            max = MathF.Max(max, MathF.Abs(x[i]));
        return max;
    }

    /// <summary>x = x * factor</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Multiply(Span<float> x, float factor)
    {
        Span<Vector<float>> v = MemoryMarshal.Cast<float, Vector<float>>(x);
        for (int i = 0; i < v.Length; i++)
            v[i] *= factor;
        for (int i = v.Length * Vector<float>.Count; i < x.Length; i++)
            x[i] *= factor;
    }

    /// <summary>x = x * gain + offset</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void MultiplyAdd(
        Span<float> x,
        ReadOnlySpan<float> gain,
        ReadOnlySpan<float> offset
    )
    {
        gain = gain[..x.Length];
        offset = offset[..x.Length];
        Span<Vector<float>> v = MemoryMarshal.Cast<float, Vector<float>>(x);
        ReadOnlySpan<Vector<float>> g = MemoryMarshal.Cast<float, Vector<float>>(gain),
            o = MemoryMarshal.Cast<float, Vector<float>>(offset);
        for (int i = 0; i < v.Length; i++)
            v[i] = (v[i] * g[i]) + o[i];
        for (int i = v.Length * Vector<float>.Count; i < x.Length; i++)
            x[i] = (x[i] * gain[i]) + offset[i];
    }

    /// <summary>y = a + b * gain</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void AddScaled(
        Span<float> y,
        ReadOnlySpan<float> a,
        ReadOnlySpan<float> b,
        ReadOnlySpan<float> gain
    )
    {
        a = a[..y.Length];
        b = b[..y.Length];
        gain = gain[..y.Length];
        Span<Vector<float>> to = MemoryMarshal.Cast<float, Vector<float>>(y);
        ReadOnlySpan<Vector<float>> va = MemoryMarshal.Cast<float, Vector<float>>(a),
            vb = MemoryMarshal.Cast<float, Vector<float>>(b);
        ReadOnlySpan<Vector<float>> vg = MemoryMarshal.Cast<float, Vector<float>>(gain);
        for (int i = 0; i < to.Length; i++)
            to[i] = va[i] + (vb[i] * vg[i]);
        for (int i = to.Length * Vector<float>.Count; i < y.Length; i++)
            y[i] = a[i] + (b[i] * gain[i]);
    }

    /// <summary>
    /// A filter over time for each channel: y[i] = (sum over n of filter[n][i] * rows[n * step + i]) * scale[i].
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Filter(
        Span<float> y,
        ReadOnlySpan<float> filter,
        ReadOnlySpan<float> rows,
        int step,
        int taps,
        ReadOnlySpan<float> scale
    )
    {
        int channels = y.Length,
            i = 0;
        for (; i <= channels - Vector<float>.Count; i += Vector<float>.Count)
        {
            Vector<float> sum = Vector<float>.Zero;
            for (int n = 0; n < taps; n++)
                sum +=
                    new Vector<float>(filter[((n * channels) + i)..])
                    * new Vector<float>(rows[((n * step) + i)..]);
            (sum * new Vector<float>(scale[i..])).CopyTo(y[i..]);
        }
        for (; i < channels; i++)
        {
            float sum = 0.0f;
            for (int n = 0; n < taps; n++)
                sum += filter[(n * channels) + i] * rows[(n * step) + i];
            y[i] = sum * scale[i];
        }
    }
}

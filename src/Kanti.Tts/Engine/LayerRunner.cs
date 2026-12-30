using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Kanti.Tts.Engine;

/// <summary>Matrix products: the input is rounded to 8 bits per row, the sums are whole numbers.</summary>
/// <remarks>The buffers fit up to <see cref="Synthesizer.MaxRows"/> rows of any layer of the model.</remarks>
internal sealed class LayerRunner(VoiceModel model)
{
    private readonly short[] _input = new short[Synthesizer.MaxRows * model.WidestInput];
    private readonly sbyte[] _inputBytes = new sbyte[
        DotProduct.UsesBytes ? Synthesizer.MaxRows * model.WidestInput : 0
    ];
    private readonly float[] _scale = new float[Synthesizer.MaxRows];

    /// <summary>y[row] = layer x[row] + offset, for rows that stand xStride and yStride values apart.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Run(
        Layer layer,
        ReadOnlySpan<float> x,
        int rows,
        int xStride,
        Span<float> y,
        int yStride
    )
    {
        int stride = layer.Stride;
        for (int j = 0; j < rows; j++)
            Quantize(
                x.Slice(j * xStride, layer.Inputs),
                _input.AsSpan(j * stride, stride),
                out _scale[j]
            );
        ReadOnlySpan<short> input = _input.AsSpan(0, rows * stride);
        ReadOnlySpan<sbyte> inputBytes = default;
        if (DotProduct.UsesBytes)
        {
            Span<sbyte> bytes = _inputBytes.AsSpan(0, rows * stride);
            for (int i = 0; i < bytes.Length; i++)
                bytes[i] = (sbyte)input[i];
            inputBytes = bytes;
        }
        Span<int> sums = stackalloc int[Synthesizer.MaxRows];
        sums = sums[..rows];
        ReadOnlySpan<float> inputScale = _scale.AsSpan(0, rows),
            scales = layer.Scale,
            offsets = layer.Offset;
        for (int o = 0; o < layer.Outputs; o++)
        {
            if (DotProduct.UsesBytes)
                DotProduct.WithDotInstruction(layer.Row(o), inputBytes, sums);
            else
                DotProduct.Run(layer.Row(o), input, sums);
            float scale = scales[o],
                offset = offsets[o];
            for (int j = 0, at = o; j < sums.Length; j++, at += yStride)
                y[at] = (sums[j] * (inputScale[j] * scale)) + offset;
        }
    }

    /// <summary>
    /// q = x / scale rounded, within -127..127 as <see cref="DotProduct"/> requires; the rest of q, the padding of the row, becomes 0.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Quantize(ReadOnlySpan<float> x, Span<short> q, out float scale)
    {
        float max = MathF.Max(1e-20f, VectorMath.MaxMagnitude(x)),
            inverse = 127.0f * VoiceMath.Reciprocal(max);
        ReadOnlySpan<Vector<float>> from = MemoryMarshal.Cast<float, Vector<float>>(x);
        Span<Vector<short>> to = MemoryMarshal.Cast<short, Vector<short>>(q);
        int done = 0;
        for (int k = 0; (2 * k) + 1 < from.Length; k++)
        {
            to[k] = Vector.Narrow(Round(from[2 * k], inverse), Round(from[(2 * k) + 1], inverse));
            done += Vector<short>.Count;
        }
        for (int i = done; i < x.Length; i++)
            q[i] = (sbyte)
                BitConverter.SingleToInt32Bits((x[i] * inverse) + VoiceMath.RoundingShift);
        q[x.Length..].Clear();
        scale = max * (1.0f / 127.0f);
    }

    /// <summary>As VoiceMath.Round for values within a byte: the low byte of the sum's bits, with its sign.</summary>
    private static Vector<int> Round(Vector<float> x, float inverse) =>
        Vector.ShiftRightArithmetic(
            Vector.ShiftLeft(
                Vector.AsVectorInt32((x * inverse) + new Vector<float>(VoiceMath.RoundingShift)),
                24
            ),
            24
        );
}

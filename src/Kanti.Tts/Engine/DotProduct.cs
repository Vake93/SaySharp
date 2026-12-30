using System.Diagnostics;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;

namespace Kanti.Tts.Engine;

/// <summary>
/// The innermost loop of the voice: one row of weights times several rows of input. The input rows are as long as the weights and
/// follow each other; sums[j] is the product with row j. The sums are whole numbers, so every way to add them up gives the same
/// result. The length of a row is a multiple of 16. Inputs are within -127..127, so a product fits in 16 bits.
/// </summary>
internal static class DotProduct
{
    /// <summary>Whether <see cref="WithDotInstruction"/> works here; it takes its input in 8 bits, the others take 16.</summary>
    public static bool UsesBytes => Dp.IsSupported;

    /// <summary>The fastest way for processors without the dot instruction.</summary>
    public static void Run(ReadOnlySpan<sbyte> weights, ReadOnlySpan<short> rows, Span<int> sums)
    {
        if (Avx2.IsSupported)
            WithAvx2(weights, rows, sums);
        else if (Vector128.IsHardwareAccelerated)
            WithVector128(weights, rows, sums);
        else
            Plain(weights, rows, sums);
    }

    public static void Plain(ReadOnlySpan<sbyte> weights, ReadOnlySpan<short> rows, Span<int> sums)
    {
        for (int j = 0; j < sums.Length; j++)
        {
            ReadOnlySpan<short> row = rows.Slice(j * weights.Length, weights.Length);
            int sum = 0;
            for (int i = 0; i < weights.Length; i++)
                sum += weights[i] * row[i];
            sums[j] = sum;
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void WithAvx2(
        ReadOnlySpan<sbyte> weights,
        ReadOnlySpan<short> rows,
        Span<int> sums
    )
    {
        nuint length = Check(weights.Length, rows.Length, sums.Length);
        ref sbyte w = ref MemoryMarshal.GetReference(weights);
        ref short x = ref MemoryMarshal.GetReference(rows);
        int j = 0;
        for (; j <= sums.Length - 4; j += 4, x = ref Unsafe.Add(ref x, 4 * length))
        {
            Vector256<int> a = default,
                b = default,
                c = default,
                d = default;
            for (nuint i = 0; i < length; i += 16)
            {
                Vector256<short> v = Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref w, i));
                a += Avx2.MultiplyAddAdjacent(v, Vector256.LoadUnsafe(ref x, i));
                b += Avx2.MultiplyAddAdjacent(v, Vector256.LoadUnsafe(ref x, i + length));
                c += Avx2.MultiplyAddAdjacent(v, Vector256.LoadUnsafe(ref x, i + (2 * length)));
                d += Avx2.MultiplyAddAdjacent(v, Vector256.LoadUnsafe(ref x, i + (3 * length)));
            }
            Vector256<int> all = Avx2.HorizontalAdd(
                Avx2.HorizontalAdd(a, b),
                Avx2.HorizontalAdd(c, d)
            );
            (all.GetLower() + all.GetUpper()).CopyTo(sums[j..]);
        }
        for (; j < sums.Length; j++, x = ref Unsafe.Add(ref x, length))
        {
            Vector256<int> a = default;
            for (nuint i = 0; i < length; i += 16)
            {
                a += Avx2.MultiplyAddAdjacent(
                    Avx2.ConvertToVector256Int16(Vector128.LoadUnsafe(ref w, i)),
                    Vector256.LoadUnsafe(ref x, i)
                );
            }
            sums[j] = Vector256.Sum(a);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void WithVector128(
        ReadOnlySpan<sbyte> weights,
        ReadOnlySpan<short> rows,
        Span<int> sums
    )
    {
        nuint length = Check(weights.Length, rows.Length, sums.Length);
        ref sbyte w = ref MemoryMarshal.GetReference(weights);
        ref short x = ref MemoryMarshal.GetReference(rows);
        int j = 0;
        for (; j <= sums.Length - 2; j += 2, x = ref Unsafe.Add(ref x, 2 * length))
        {
            Vector128<int> a = default,
                b = default;
            for (nuint i = 0; i < length; i += 16)
            {
                (Vector128<short> low, Vector128<short> high) = Vector128.Widen(
                    Vector128.LoadUnsafe(ref w, i)
                );
                a +=
                    MultiplyAndPair(low, Vector128.LoadUnsafe(ref x, i))
                    + MultiplyAndPair(high, Vector128.LoadUnsafe(ref x, i + 8));
                b +=
                    MultiplyAndPair(low, Vector128.LoadUnsafe(ref x, i + length))
                    + MultiplyAndPair(high, Vector128.LoadUnsafe(ref x, i + length + 8));
            }
            sums[j] = Vector128.Sum(a);
            sums[j + 1] = Vector128.Sum(b);
        }
        if (j == sums.Length)
            return;
        Vector128<int> last = default;
        for (nuint i = 0; i < length; i += 16)
        {
            (Vector128<short> low, Vector128<short> high) = Vector128.Widen(
                Vector128.LoadUnsafe(ref w, i)
            );
            last +=
                MultiplyAndPair(low, Vector128.LoadUnsafe(ref x, i))
                + MultiplyAndPair(high, Vector128.LoadUnsafe(ref x, i + 8));
        }
        sums[j] = Vector128.Sum(last);
    }

    /// <summary>Eight products, added in pairs. Which ones form a pair differs between processors and does not matter.</summary>
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static Vector128<int> MultiplyAndPair(Vector128<short> a, Vector128<short> b)
    {
        if (Sse2.IsSupported)
            return Sse2.MultiplyAddAdjacent(a, b);
        Vector128<short> products = a * b; // at most 128 * 127: fits
        return Vector128.WidenLower(products) + Vector128.WidenUpper(products);
    }

    /// <summary>With the 8-bit dot product of ARM64 (Apple silicon, and most ARM servers and phones since 2018).</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void WithDotInstruction(
        ReadOnlySpan<sbyte> weights,
        ReadOnlySpan<sbyte> rows,
        Span<int> sums
    )
    {
        nuint length = Check(weights.Length, rows.Length, sums.Length);
        ref sbyte w = ref MemoryMarshal.GetReference(weights);
        ref sbyte x = ref MemoryMarshal.GetReference(rows);
        int j = 0;
        for (; j <= sums.Length - 4; j += 4, x = ref Unsafe.Add(ref x, 4 * length))
        {
            Vector128<int> a = default,
                b = default,
                c = default,
                d = default;
            for (nuint i = 0; i < length; i += 16)
            {
                Vector128<sbyte> v = Vector128.LoadUnsafe(ref w, i);
                a = Dp.DotProduct(a, v, Vector128.LoadUnsafe(ref x, i));
                b = Dp.DotProduct(b, v, Vector128.LoadUnsafe(ref x, i + length));
                c = Dp.DotProduct(c, v, Vector128.LoadUnsafe(ref x, i + (2 * length)));
                d = Dp.DotProduct(d, v, Vector128.LoadUnsafe(ref x, i + (3 * length)));
            }
            sums[j] = Vector128.Sum(a);
            sums[j + 1] = Vector128.Sum(b);
            sums[j + 2] = Vector128.Sum(c);
            sums[j + 3] = Vector128.Sum(d);
        }
        for (; j < sums.Length; j++, x = ref Unsafe.Add(ref x, length))
        {
            Vector128<int> a = default;
            for (nuint i = 0; i < length; i += 16)
                a = Dp.DotProduct(
                    a,
                    Vector128.LoadUnsafe(ref w, i),
                    Vector128.LoadUnsafe(ref x, i)
                );
            sums[j] = Vector128.Sum(a);
        }
    }

    /// <summary>The loops above read without bounds checks, so the sizes are checked here.</summary>
    private static nuint Check(int weights, int rows, int sums)
    {
        if (weights % 16 != 0 || rows < weights * sums)
            throw new UnreachableException();
        return (nuint)weights;
    }
}

using System.Runtime.CompilerServices;

namespace Kanti.Tts.Engine;

/// <summary>A 1024-point radix-4 FFT that takes two real frames at a time.</summary>
internal sealed class Fourier
{
    public const int Size = 1024,
        Bins = 513;

    private static readonly ushort[] Reversed = MakeReversed();

    /// <summary>The first and the second frame, or the real and the imaginary part.</summary>
    public float[] A { get; } = new float[Size];

    public float[] B { get; } = new float[Size];

    public void Forward() => Transform(A, B);

    /// <summary>Splits the transform of two real frames into their one-sided spectra. The real parts may be left out, both together.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Split(
        Span<float> aReal,
        Span<float> aImaginary,
        Span<float> bReal,
        Span<float> bImaginary
    )
    {
        for (int k = 0; k < Bins; k++)
        {
            int m = (Size - k) & (Size - 1);
            float zr = A[k],
                zi = B[k],
                cr = A[m],
                ci = -B[m];
            if (!aReal.IsEmpty)
            {
                aReal[k] = 0.5f * (zr + cr);
                bReal[k] = 0.5f * (zi - ci);
            }
            aImaginary[k] = 0.5f * (zi + ci);
            bImaginary[k] = -0.5f * (zr - cr);
        }
    }

    /// <summary>Two one-sided spectra to two real frames times 1024, in A and B. Without imaginary parts the spectra are real and even.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Join(
        ReadOnlySpan<float> aReal,
        ReadOnlySpan<float> aImaginary,
        ReadOnlySpan<float> bReal,
        ReadOnlySpan<float> bImaginary
    )
    {
        for (int k = 0; k < Size; k++)
        {
            int m = k < Bins ? k : Size - k;
            float ai = 0.0f,
                bi = 0.0f;
            if (!aImaginary.IsEmpty && m is not 0 and < Bins - 1)
            {
                ai = k < Bins ? aImaginary[m] : -aImaginary[m];
                bi = k < Bins ? bImaginary[m] : -bImaginary[m];
            }
            A[k] = aReal[m] - bi;
            B[k] = ai + bReal[m];
        }
        Transform(B, A); // the inverse is the forward transform with the parts swapped
    }

    /// <summary>Every index with its five base-4 digits in reverse order, as the radix-4 transform wants its input.</summary>
    private static ushort[] MakeReversed()
    {
        ushort[] reversed = new ushort[Size];
        for (int i = 0; i < Size; i++)
        {
            int j = 0,
                v = i;
            for (int d = 0; d < 5; d++)
            {
                j = (j << 2) | (v & 3);
                v >>= 2;
            }
            reversed[i] = (ushort)j;
        }
        return reversed;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static void Transform(Span<float> re, Span<float> im)
    {
        for (int i = 0; i < Size; i++)
        {
            int j = Reversed[i];
            if (j <= i)
                continue;
            (re[i], re[j]) = (re[j], re[i]);
            (im[i], im[j]) = (im[j], im[i]);
        }
        for (int p = 0; p < Size; p += 4)
        {
            float a0r = re[p],
                a0i = im[p],
                b1r = re[p + 1],
                b1i = im[p + 1],
                b2r = re[p + 2],
                b2i = im[p + 2],
                b3r = re[p + 3],
                b3i = im[p + 3];
            float t0r = a0r + b2r,
                t0i = a0i + b2i,
                t1r = a0r - b2r,
                t1i = a0i - b2i,
                t2r = b1r + b3r,
                t2i = b1i + b3i,
                t3r = b1r - b3r,
                t3i = b1i - b3i;
            re[p] = t0r + t2r;
            im[p] = t0i + t2i;
            re[p + 2] = t0r - t2r;
            im[p + 2] = t0i - t2i;
            re[p + 1] = t1r + t3i;
            im[p + 1] = t1i - t3r;
            re[p + 3] = t1r - t3i;
            im[p + 3] = t1i + t3r;
        }
        float[] sine = VoiceMath.Sine; // Size steps to the cycle; 256 steps on is the cosine
        for (int length = 16; length <= Size; length <<= 2)
        {
            int q = length >> 2,
                step = Size / length;
            for (int k = 0; k < q; k++)
            {
                float w1r = sine[(k * step) + 256],
                    w1i = -sine[k * step];
                float w2r = sine[(2 * k * step) + 256],
                    w2i = -sine[2 * k * step];
                float w3r = sine[(3 * k * step) + 256],
                    w3i = -sine[3 * k * step];
                for (int p = k; p < Size; p += length)
                {
                    float a0r = re[p],
                        a0i = im[p],
                        x1r = re[p + q],
                        x1i = im[p + q];
                    float x2r = re[p + (2 * q)],
                        x2i = im[p + (2 * q)],
                        x3r = re[p + (3 * q)],
                        x3i = im[p + (3 * q)];
                    float b1r = (x1r * w1r) - (x1i * w1i),
                        b1i = (x1r * w1i) + (x1i * w1r);
                    float b2r = (x2r * w2r) - (x2i * w2i),
                        b2i = (x2r * w2i) + (x2i * w2r);
                    float b3r = (x3r * w3r) - (x3i * w3i),
                        b3i = (x3r * w3i) + (x3i * w3r);
                    float t0r = a0r + b2r,
                        t0i = a0i + b2i,
                        t1r = a0r - b2r,
                        t1i = a0i - b2i;
                    float t2r = b1r + b3r,
                        t2i = b1i + b3i,
                        t3r = b1r - b3r,
                        t3i = b1i - b3i;
                    re[p] = t0r + t2r;
                    im[p] = t0i + t2i;
                    re[p + (2 * q)] = t0r - t2r;
                    im[p + (2 * q)] = t0i - t2i;
                    re[p + q] = t1r + t3i;
                    im[p + q] = t1i - t3r;
                    re[p + (3 * q)] = t1r - t3i;
                    im[p + (3 * q)] = t1i + t3r;
                }
            }
        }
    }
}

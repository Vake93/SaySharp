using System.Runtime.CompilerServices;

namespace Kanti.Tts.Engine;

/// <summary>
/// The float functions of the voice. Only adds and multiplies in a fixed order, so every computer gives the same bits: do not
/// reorder them, and do not use fused multiply-add.
/// </summary>
/// <remarks>
/// The hot loops of the engine ask for full optimisation at once. Without that the first sentence would run in slow, provisional code.
/// </remarks>
internal static class VoiceMath
{
    /// <summary>
    /// Added to a float below 2^22 in magnitude, it leaves the value rounded to a whole number (ties to even) in the low bits of
    /// the sum.
    /// </summary>
    public const float RoundingShift = 12582912.0f; // 1.5 * 2^23

    public const float Ln2 = 0.693147182f;

    private const int GeluSteps = 768; // on [-6, 6], steps of 1/64, linear between

    /// <summary>One sine table: 1024 steps a cycle, a quarter more for the cosine.</summary>
    public static readonly float[] Sine = MakeSine();

    private static readonly float[] GeluTable = MakeGelu();

    public static float ReciprocalSqrt(float x)
    {
        float y = BitConverter.UInt32BitsToSingle(
                0x5F3759DFu - (BitConverter.SingleToUInt32Bits(x) >> 1)
            ),
            h = 0.5f * x;
        for (int i = 0; i < 3; i++)
            y = y * (1.5f - (h * y * y));
        return y;
    }

    public static float Reciprocal(float x)
    {
        float y = BitConverter.UInt32BitsToSingle(0x7EF311C7u - BitConverter.SingleToUInt32Bits(x));
        for (int i = 0; i < 3; i++)
            y = y * (2.0f - (x * y));
        return y;
    }

    /// <summary>For |x| below 2^22, ties to even.</summary>
    public static int Round(float x) =>
        BitConverter.SingleToInt32Bits(x + RoundingShift) - 0x4B400000;

    /// <summary>Relative error 4e-6.</summary>
    public static float Exp(float x)
    {
        float kf = x * 1.44269504f;
        int k = Round(kf);
        float r = (kf - k) * Ln2;
        float p =
            1.0f
            + (
                r
                * (
                    1.0f
                    + (
                        r
                        * (
                            0.5f
                            + (r * (0.166666672f + (r * (0.0416666679f + (r * 0.00833333377f)))))
                        )
                    )
                )
            );
        return p * BitConverter.UInt32BitsToSingle((uint)(k + 127) << 23);
    }

    public static float Log(float x)
    {
        uint bits = BitConverter.SingleToUInt32Bits(x);
        int e = (int)((bits >> 23) & 0xFF) - 127;
        float m = BitConverter.UInt32BitsToSingle((bits & 0x007FFFFFu) | 0x3F800000u);
        if (m > 1.41421356f)
        {
            m *= 0.5f;
            e++;
        }
        float t = (m - 1.0f) * Reciprocal(m + 1.0f),
            t2 = t * t;
        return (
                2.0f
                * t
                * (
                    1.0f
                    + (
                        t2
                        * (
                            0.333333343f
                            + (t2 * (0.2f + (t2 * (0.142857149f + (t2 * 0.111111112f)))))
                        )
                    )
                )
            ) + (e * Ln2);
    }

    /// <summary>Sine of a phase where a cycle is 2^32.</summary>
    public static float Sin(uint phase)
    {
        int i = (int)(phase >> 22);
        float a = Sine[i];
        return a + ((Sine[i + 1] - a) * ((int)(phase & 0x3FFFFFu) * 2.38418579e-7f));
    }

    /// <summary>For |x| below 400, in steps of 1/65536 cycle.</summary>
    public static (float Sin, float Cos) SinCos(float x)
    {
        uint phase = (uint)Round(x * 10430.3784f) << 16;
        return (Sin(phase), Sin(phase + 0x40000000u));
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Gelu(Span<float> x)
    {
        float[] table = GeluTable;
        for (int k = 0; k < x.Length; k++)
        {
            float u = x[k];
            if (u >= 6.0f)
                continue;
            if (u <= -6.0f)
            {
                x[k] = 0.0f;
                continue;
            }
            float t = (u + 6.0f) * 64.0f;
            int i = (int)t;
            float a = table[i];
            x[k] = a + ((t - i) * (table[i + 1] - a));
        }
    }

    /// <summary>To mean 0 and variance 1.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public static void Normalize(Span<float> x)
    {
        float mean = 0.0f,
            variance = 0.0f,
            r = Reciprocal(x.Length);
        for (int i = 0; i < x.Length; i++)
            mean += x[i];
        mean *= r;
        for (int i = 0; i < x.Length; i++)
        {
            float d = x[i] - mean;
            x[i] = d;
            variance += d * d;
        }
        variance = ReciprocalSqrt((variance * r) + 1e-6f);
        VectorMath.Multiply(x, variance);
    }

    private static float[] MakeSine()
    {
        float[] sine = new float[1024 + 257];
        for (int i = 0; i <= 256; i++)
        {
            float x = i * 0.00613592315f,
                y = x * x; // 2 pi / 1024
            float s =
                x
                * (
                    1.0f
                    + (
                        y
                        * (
                            -0.166666672f
                            + (
                                y
                                * (0.00833333377f + (y * (-0.000198412701f + (y * 2.75573188e-6f))))
                            )
                        )
                    )
                );
            sine[i] = sine[1024 + i] = s;
            sine[512 - i] = s;
            sine[512 + i] = -s;
            if (i > 0)
                sine[1024 - i] = -s;
        }
        sine[1024] = 0.0f;
        return sine;
    }

    private static float[] MakeGelu()
    {
        // One entry more than the steps need: u + 6 rounds up to 12 for the largest u below 6, and Gelu then looks behind the end.
        float[] table = new float[GeluSteps + 2];
        for (int i = 0; i <= GeluSteps; i++)
        {
            float u = -6.0f + (i * 0.015625f),
                z = 0.797884561f * (u + (0.044715f * u * u * u));
            float e = z > 9.0f ? 1.0f : 0.0f;
            if (z is <= 9.0f and > -30.0f)
            {
                float q = Exp(2.0f * z);
                e = q * Reciprocal(q + 1.0f);
            }
            table[i] = u * e;
        }
        return table;
    }
}

using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
using Kanti.Tts.Engine;

namespace Kanti.Tts.Tests;

/// <summary>Every way to compute the matrix products gives the sums of the plain loop.</summary>
public sealed class DotProductTests
{
    private delegate void Kernel(
        ReadOnlySpan<sbyte> weights,
        ReadOnlySpan<short> rows,
        Span<int> sums
    );

    [Fact]
    public void Vector128() => Compare(DotProduct.WithVector128);

    [Fact]
    public void Chosen() => Compare(DotProduct.Run);

    [Fact]
    public void Avx2Instructions()
    {
        Assert.SkipUnless(Avx2.IsSupported, "This processor has no AVX2.");
        Compare(DotProduct.WithAvx2);
    }

    [Fact]
    public void ArmDotInstruction()
    {
        Assert.SkipUnless(Dp.IsSupported, "This processor has no ARM dot product.");
        Compare(
            (weights, rows, sums) =>
            {
                sbyte[] bytes = new sbyte[rows.Length];
                for (int i = 0; i < bytes.Length; i++)
                    bytes[i] = (sbyte)rows[i];
                DotProduct.WithDotInstruction(weights, bytes, sums);
            }
        );
    }

    private static void Compare(Kernel kernel)
    {
        Random random = new(7);
        foreach (int length in (int[])[16, 32, 48, 128, 144, 160, 336, 656])
        {
            for (int rows = 1; rows <= 9; rows++)
            {
                for (int round = 0; round < 6; round++)
                {
                    sbyte[] weights = new sbyte[length];
                    short[] input = new short[length * rows];
                    // The first rounds have only the largest values, where a sum in too few bits would show.
                    for (int i = 0; i < length; i++)
                        weights[i] = round < 2 ? sbyte.MinValue : (sbyte)random.Next(-128, 128);
                    for (int i = 0; i < input.Length; i++)
                        input[i] = round switch
                        {
                            0 => 127,
                            1 => -127,
                            _ => (short)random.Next(-127, 128),
                        };
                    int[] expected = new int[rows],
                        actual = new int[rows];
                    DotProduct.Plain(weights, input, expected);
                    kernel(weights, input, actual);
                    Assert.Equal(expected, actual);
                }
            }
        }
    }
}

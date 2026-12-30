using Kanti.Tts.Engine;

namespace Kanti.Tts.Tests;

public sealed class VoiceMathTests
{
    [Fact]
    public void GeluTakesEveryValueNearTheEndsOfItsTable()
    {
        float[] x = [MathF.BitDecrement(6.0f), 6.0f, MathF.BitIncrement(-6.0f), -6.0f];
        VoiceMath.Gelu(x);
        Assert.Equal(6.0f, x[0]);
        Assert.Equal(6.0f, x[1]);
        Assert.InRange(x[2], -1e-6f, 0.0f);
        Assert.Equal(0.0f, x[3]);
    }
}

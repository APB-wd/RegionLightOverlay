using RegionLightOverlay.Overlay;

namespace RegionLightOverlay.Tests;

public sealed class GammaBrightnessTests
{
    private static ushort[] BuildRamp()
    {
        var ramp = new ushort[768];
        for (var i = 0; i < ramp.Length; i++)
        {
            ramp[i] = (ushort)(i * 257);
        }

        return ramp;
    }

    private static ushort[] Scale(ushort[] source, double gain)
    {
        var scaled = new ushort[source.Length];
        for (var i = 0; i < source.Length; i++)
        {
            scaled[i] = (ushort)Math.Clamp(source[i] * gain, 0, 65535);
        }

        return scaled;
    }

    [Fact]
    public void EstimateGain_RecoversAppliedMultiplier()
    {
        var original = BuildRamp();
        var scaled = Scale(original, 1.43);

        var gain = GammaBrightness.EstimateGain(original, scaled);

        Assert.InRange(gain, 1.40, 1.46);
    }

    [Fact]
    public void EstimateGain_IgnoresSaturatedSamples()
    {
        var original = BuildRamp();
        var scaled = Scale(original, 1.9);

        var gain = GammaBrightness.EstimateGain(original, scaled);

        // 顶部已经触顶到 65535 的采样点必须排除，否则会低估
        Assert.InRange(gain, 1.85, 1.95);
    }

    [Fact]
    public void EstimateGain_ReturnsOneForIdenticalRamps()
    {
        var original = BuildRamp();

        Assert.Equal(1.0, GammaBrightness.EstimateGain(original, original), 3);
    }

    [Fact]
    public void EstimateGain_ReturnsLowGainWhenRampIsDarkerThanBase()
    {
        var original = BuildRamp();
        var dark = new ushort[768];
        for (var i = 0; i < original.Length; i++)
        {
            dark[i] = (ushort)Math.Min((int)original[i], 1024);
        }

        // 曲线比基准暗说明不是本程序调亮的，不能被判定为需要还原
        Assert.True(GammaBrightness.EstimateGain(original, dark) < 1.02);
    }
}

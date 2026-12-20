using RegionLightOverlay.Native;
using RegionLightOverlay.Selection;

namespace RegionLightOverlay.Tests;

public sealed class RegionSelectorTests
{
    [Fact]
    public void Normalize_SortsDraggedRectangle()
    {
        var rect = RegionSelector.Normalize(new POINT { X = 400, Y = 300 }, new POINT { X = 100, Y = 600 });

        Assert.Equal(100, rect.Left);
        Assert.Equal(300, rect.Top);
        Assert.Equal(400, rect.Right);
        Assert.Equal(600, rect.Bottom);
        Assert.Equal(300, rect.Width);
        Assert.Equal(300, rect.Height);
    }

    [Fact]
    public void Normalize_HandlesReversedDrag()
    {
        var rect = RegionSelector.Normalize(new POINT { X = 100, Y = 100 }, new POINT { X = 250, Y = 180 });

        Assert.Equal(new RECT(100, 100, 250, 180), rect);
    }
}

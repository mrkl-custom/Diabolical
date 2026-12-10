using Diabolical.Services;

namespace Diabolical.Tests;

public class ScreenRegionCaptureTests
{
    [Fact]
    public void FitWithin_SmallerThanLimit_IsUnchanged()
    {
        Assert.Equal((600, 900), ScreenRegionCapture.FitWithin(600, 900, 1280));
    }

    [Fact]
    public void FitWithin_ExactlyAtLimit_IsUnchanged()
    {
        Assert.Equal((1280, 400), ScreenRegionCapture.FitWithin(1280, 400, 1280));
    }

    [Fact]
    public void FitWithin_TallTooltipFrom5K2K_ScalesLongEdgeToLimitKeepingAspect()
    {
        // A tooltip crop at 150% on a 5120x2160 display.
        Assert.Equal((498, 1280), ScreenRegionCapture.FitWithin(700, 1800, 1280));
    }

    [Fact]
    public void FitWithin_WideCapture_ScalesWidth()
    {
        Assert.Equal((1280, 540), ScreenRegionCapture.FitWithin(5120, 2160, 1280));
    }

    [Fact]
    public void FitWithin_ExtremeAspect_NeverReturnsZero()
    {
        Assert.Equal((1280, 1), ScreenRegionCapture.FitWithin(5000, 1, 1280));
    }
}

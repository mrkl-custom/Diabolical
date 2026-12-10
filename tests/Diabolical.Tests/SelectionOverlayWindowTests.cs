using System.Windows;
using Diabolical.Views;

namespace Diabolical.Tests;

public class SelectionOverlayWindowTests
{
    [Fact]
    public void ToPhysicalRect_NoScalingOnSecondMonitor_OffsetsByMonitorOrigin()
    {
        var monitor = new Int32Rect(1920, 0, 1920, 1080);

        var result = SelectionOverlayWindow.ToPhysicalRect(monitor, 1.0, 1.0, new Point(100, 150), new Point(300, 400));

        Assert.Equal(new Int32Rect(2020, 150, 200, 250), result);
    }

    [Fact]
    public void ToPhysicalRect_150PercentUltrawide_ScalesDipsByThatMonitorsScale()
    {
        // 5120x2160 at 150% is 3413.33x1440 DIPs.
        var monitor = new Int32Rect(0, 0, 5120, 2160);

        var result = SelectionOverlayWindow.ToPhysicalRect(monitor, 1.5, 1.5, new Point(2000, 600), new Point(2400, 1100));

        Assert.Equal(new Int32Rect(3000, 900, 600, 750), result);
    }

    [Fact]
    public void ToPhysicalRect_MixedDpi_EachMonitorUsesItsOwnScale()
    {
        // 150% ultrawide as primary, a 100% 1080p monitor to its right.
        var ultrawide = new Int32Rect(0, 0, 5120, 2160);
        var side = new Int32Rect(5120, 0, 1920, 1080);
        var start = new Point(100, 100);
        var end = new Point(300, 200);

        var onUltrawide = SelectionOverlayWindow.ToPhysicalRect(ultrawide, 1.5, 1.5, start, end);
        var onSide = SelectionOverlayWindow.ToPhysicalRect(side, 1.0, 1.0, start, end);

        Assert.Equal(new Int32Rect(150, 150, 300, 150), onUltrawide);
        Assert.Equal(new Int32Rect(5220, 100, 200, 100), onSide);
    }

    [Fact]
    public void ToPhysicalRect_MonitorAtNegativeOrigin_MapsIntoNegativeVirtualScreenCoordinates()
    {
        // 125% monitor to the left of and slightly above the primary.
        var monitor = new Int32Rect(-2560, -200, 2560, 1440);

        var result = SelectionOverlayWindow.ToPhysicalRect(monitor, 1.25, 1.25, new Point(400, 80), new Point(800, 400));

        Assert.Equal(new Int32Rect(-2060, -100, 500, 400), result);
    }

    [Fact]
    public void ToPhysicalRect_DraggedUpAndLeft_NormalizesToTopLeftOrigin()
    {
        var monitor = new Int32Rect(0, 0, 1920, 1080);

        var result = SelectionOverlayWindow.ToPhysicalRect(monitor, 1.0, 1.0, new Point(300, 400), new Point(100, 150));

        Assert.Equal(new Int32Rect(100, 150, 200, 250), result);
    }

    [Fact]
    public void ToPhysicalRect_DragRunsPastMonitorEdge_IsClampedToMonitor()
    {
        // Mouse capture lets the drag leave the overlay; positions go beyond it or negative.
        var monitor = new Int32Rect(-1920, 0, 1920, 1080);

        var result = SelectionOverlayWindow.ToPhysicalRect(monitor, 1.0, 1.0, new Point(1800, 1000), new Point(2500, -50));

        Assert.Equal(new Int32Rect(-120, 0, 120, 1000), result);
    }
}

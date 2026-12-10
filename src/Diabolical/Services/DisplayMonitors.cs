using System.Runtime.InteropServices;
using System.Windows;

namespace Diabolical.Services;

/// <summary>
/// Enumerates the attached monitors' bounds in physical virtual-screen pixels. The process
/// is Per-Monitor V2 DPI aware (app.manifest), so Win32 reports real device pixels here —
/// the same coordinate space GDI's CopyFromScreen uses — with no DPI virtualization.
/// </summary>
internal static class DisplayMonitors
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdcMonitor, ref Rect lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    public static IReadOnlyList<Int32Rect> GetPhysicalBounds()
    {
        var bounds = new List<Int32Rect>();
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr _, IntPtr _, ref Rect r, IntPtr _) =>
        {
            bounds.Add(new Int32Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top));
            return true;
        }, IntPtr.Zero);
        return bounds;
    }
}

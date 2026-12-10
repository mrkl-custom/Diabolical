using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace Diabolical.Views;

/// <summary>
/// Transparent window covering exactly one monitor that lets the user drag a rectangle over
/// the item tooltip. OverlayCaptureSession opens one per monitor: a single WPF window spanning
/// monitors of different DPI is unreliable under Per-Monitor V2 awareness, whereas a window
/// that lives entirely on one monitor always has that monitor's DPI. No fixed coordinates or
/// window lookups — the user marks the region themselves each time, since the tooltip's
/// on-screen position varies (see CLAUDE.md).
///
/// Set WS_EX_NOACTIVATE so showing this window never steals OS focus/foreground from the
/// game — many games (Diablo 4 included) hide item tooltips the instant they lose focus,
/// which would defeat the whole capture flow. A non-activating window still receives mouse
/// input normally (that's independent of keyboard/activation focus), so drag-select keeps
/// working; it just means the window can never receive keyboard input, hence right-click
/// (not Escape) to cancel.
///
/// The window never closes itself: it only raises SelectionCompleted/SelectionCancelled,
/// and the session closes every overlay at once.
/// </summary>
public partial class SelectionOverlayWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoOwnerZOrder = 0x0200;

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    private readonly Int32Rect _monitorBounds;
    private Point? _startPoint;

    /// <summary>Raised with the selection in physical virtual-screen pixels.</summary>
    public event EventHandler<Int32Rect>? SelectionCompleted;
    public event EventHandler? SelectionCancelled;

    /// <param name="monitorBounds">The monitor to cover, in physical virtual-screen pixels.</param>
    public SelectionOverlayWindow(Int32Rect monitorBounds)
    {
        InitializeComponent();
        _monitorBounds = monitorBounds;
        Loaded += (_, _) => ApplyMonitorBounds();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var exStyle = GetWindowLong(hwnd, GwlExStyle);
        SetWindowLong(hwnd, GwlExStyle, exStyle | WsExNoActivate);
        ApplyMonitorBounds();
    }

    /// <summary>
    /// Moving the window onto a monitor with a different DPI makes WPF resize it to the
    /// "suggested" rect from WM_DPICHANGED (scaled from where it was), so put it back to the
    /// monitor's exact physical bounds afterward.
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        ApplyMonitorBounds();
    }

    /// <summary>Positions the window in physical pixels, bypassing WPF's DIP-based Left/Top/Width/Height.</summary>
    private void ApplyMonitorBounds()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, IntPtr.Zero, _monitorBounds.X, _monitorBounds.Y, _monitorBounds.Width, _monitorBounds.Height,
            SwpNoZOrder | SwpNoActivate | SwpNoOwnerZOrder);
    }

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = e.GetPosition(RootCanvas);
        Canvas.SetLeft(SelectionRectangle, _startPoint.Value.X);
        Canvas.SetTop(SelectionRectangle, _startPoint.Value.Y);
        SelectionRectangle.Width = 0;
        SelectionRectangle.Height = 0;
        SelectionRectangle.Visibility = Visibility.Visible;
        CaptureMouse();
    }

    private void Window_MouseMove(object sender, MouseEventArgs e)
    {
        if (_startPoint is null)
        {
            return;
        }

        var current = e.GetPosition(RootCanvas);
        var x = Math.Min(current.X, _startPoint.Value.X);
        var y = Math.Min(current.Y, _startPoint.Value.Y);
        var width = Math.Abs(current.X - _startPoint.Value.X);
        var height = Math.Abs(current.Y - _startPoint.Value.Y);

        Canvas.SetLeft(SelectionRectangle, x);
        Canvas.SetTop(SelectionRectangle, y);
        SelectionRectangle.Width = width;
        SelectionRectangle.Height = height;
    }

    private void Window_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (_startPoint is null)
        {
            return;
        }

        ReleaseMouseCapture();
        var start = _startPoint.Value;
        _startPoint = null;

        var dpi = VisualTreeHelper.GetDpi(this);
        var physical = ToPhysicalRect(_monitorBounds, dpi.DpiScaleX, dpi.DpiScaleY, start, e.GetPosition(RootCanvas));

        if (physical.Width < 2 || physical.Height < 2)
        {
            SelectionCancelled?.Invoke(this, EventArgs.Empty);
            return;
        }

        SelectionCompleted?.Invoke(this, physical);
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        _startPoint = null;
        ReleaseMouseCapture();
        SelectionCancelled?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Converts a drag between two window-local DIP points into absolute physical
    /// virtual-screen pixels, for an overlay covering exactly <paramref name="monitorBounds"/>
    /// at that monitor's own DPI scale. The result is clamped to the monitor: with mouse
    /// capture a drag can run past the edge, but spanning monitors isn't supported.
    /// </summary>
    internal static Int32Rect ToPhysicalRect(Int32Rect monitorBounds, double dpiScaleX, double dpiScaleY, Point startDips, Point endDips)
    {
        int ToX(double dips) => Math.Clamp(
            monitorBounds.X + (int)Math.Round(dips * dpiScaleX), monitorBounds.X, monitorBounds.X + monitorBounds.Width);
        int ToY(double dips) => Math.Clamp(
            monitorBounds.Y + (int)Math.Round(dips * dpiScaleY), monitorBounds.Y, monitorBounds.Y + monitorBounds.Height);

        var x1 = ToX(startDips.X);
        var x2 = ToX(endDips.X);
        var y1 = ToY(startDips.Y);
        var y2 = ToY(endDips.Y);

        var left = Math.Min(x1, x2);
        var top = Math.Min(y1, y2);
        return new Int32Rect(left, top, Math.Max(x1, x2) - left, Math.Max(y1, y2) - top);
    }
}

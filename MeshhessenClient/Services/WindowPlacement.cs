using System.Runtime.InteropServices;
using System.Windows;

namespace MeshhessenClient.Services;

/// <summary>
/// Save and restore a window rectangle in WPF device-independent pixels.
/// A minimized window is stored as its restored rectangle and comes back Normal.
/// The rectangle is applied only when it overlaps a connected monitor's working area.
/// Monitor rectangles are physical pixels, so both that monitor's DPI and the system DPI
/// are tried. That covers 150% scaling without SetWindowPlacement, and a gap between
/// two monitors does not count as on-screen.
/// </summary>
public static class WindowPlacement
{
    public readonly record struct Snapshot(double Left, double Top, double Width, double Height, bool Maximized);

    public static bool TryCapture(Window window, out Snapshot snapshot)
    {
        bool maximized = window.WindowState == WindowState.Maximized;
        Rect b = window.WindowState == WindowState.Normal
            ? new Rect(window.Left, window.Top, window.Width, window.Height)
            : window.RestoreBounds;
        if (b.IsEmpty || b.Width < 200 || b.Height < 150
            || !double.IsFinite(b.Left) || !double.IsFinite(b.Top)
            || !double.IsFinite(b.Width) || !double.IsFinite(b.Height))
        {
            snapshot = default;
            return false;
        }
        snapshot = new Snapshot(b.Left, b.Top, b.Width, b.Height, maximized);
        return true;
    }

    /// <summary>Apply the normal rectangle, then maximized. Off-screen or unset values leave the window alone.</summary>
    public static void Apply(Window window, double left, double top, double width, double height, bool maximized)
    {
        if (!double.IsFinite(left) || !double.IsFinite(top) || !double.IsFinite(width) || !double.IsFinite(height))
            return;
        if (width < 200 || height < 150)
            return;
        if (!OverlapsWorkArea(left, top, width, height))
            return;

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = left;
        window.Top = top;
        window.Width = width;
        window.Height = height;
        if (maximized)
            window.WindowState = WindowState.Maximized;
    }

    public static bool OverlapsWorkArea(double left, double top, double width, double height)
    {
        uint systemDpi = 96;
        try
        {
            uint sys = GetDpiForSystem();
            if (sys >= 96) systemDpi = sys;
        }
        catch { /* older host: 96 */ }

        bool hit = false;
        MonitorEnumProc callback = (IntPtr hMonitor, IntPtr hdc, IntPtr lprc, IntPtr data) =>
        {
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(hMonitor, ref info)) return true;
            uint dpiX = systemDpi, dpiY = systemDpi;
            try
            {
                if (GetDpiForMonitor(hMonitor, 0, out uint mx, out uint my) == 0 && mx >= 96 && my >= 96)
                {
                    dpiX = mx;
                    dpiY = my;
                }
            }
            catch { /* use system DPI */ }

            if (Hits(left, top, width, height, dpiX, dpiY, info.rcWork)
                || Hits(left, top, width, height, systemDpi, systemDpi, info.rcWork))
                hit = true;
            return true;
        };
        try { EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero); }
        catch { return false; }
        return hit;
    }

    private static bool Hits(double left, double top, double width, double height, uint dpiX, uint dpiY, RECT work)
    {
        double sx = dpiX / 96.0;
        double sy = dpiY / 96.0;
        double l = left * sx;
        double t = top * sy;
        double r = (left + width) * sx;
        double b = (top + height) * sy;
        double il = Math.Max(l, work.Left);
        double it = Math.Max(t, work.Top);
        double ir = Math.Min(r, work.Right);
        double ib = Math.Min(b, work.Bottom);
        return ir - il > 1 && ib - it > 1;
    }

    private delegate bool MonitorEnumProc(IntPtr hMonitor, IntPtr hdc, IntPtr lprcMonitor, IntPtr dwData);

    [DllImport("user32.dll")]
    private static extern bool EnumDisplayMonitors(IntPtr hdc, IntPtr lprcClip, MonitorEnumProc lpfnEnum, IntPtr dwData);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }
}

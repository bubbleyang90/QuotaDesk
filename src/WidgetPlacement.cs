using System;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Forms = System.Windows.Forms;

namespace QuotaDesk
{
    internal static class WidgetPlacement
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(System.Drawing.Point point, uint flags);
        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint horizontal, out uint vertical);

        internal static Rect Bounds(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            NativeRect rect;
            return hwnd != IntPtr.Zero && GetWindowRect(hwnd, out rect)
                ? new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top) : Rect.Empty;
        }

        private static Forms.Screen ScreenFor(IntPtr hwnd, string savedMonitor)
        {
            if (!string.IsNullOrEmpty(savedMonitor))
            {
                var saved = Forms.Screen.AllScreens.FirstOrDefault(s => s.DeviceName == savedMonitor);
                if (saved != null) return saved;
            }
            return hwnd == IntPtr.Zero ? Forms.Screen.PrimaryScreen : Forms.Screen.FromHandle(hwnd);
        }

        private static System.Windows.Size InDips(Window window, Forms.Screen screen, double width, double height)
        {
            // The destination may be on a different DPI from the window's current monitor.
            try
            {
                uint x, y;
                IntPtr monitor = MonitorFromPoint(screen.Bounds.Location, 2);
                if (GetDpiForMonitor(monitor, 0, out x, out y) == 0 && x > 0 && y > 0)
                    return new System.Windows.Size(width * 96 / x, height * 96 / y);
            }
            catch (DllNotFoundException) { }
            catch (EntryPointNotFoundException) { }
            var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
            return new System.Windows.Size(width / dpi.DpiScaleX, height / dpi.DpiScaleY);
        }

        internal static System.Windows.Size WorkArea(Window window, string savedMonitor)
        {
            var screen = ScreenFor(new WindowInteropHelper(window).Handle, savedMonitor);
            return InDips(window, screen, screen.WorkingArea.Width, screen.WorkingArea.Height);
        }

        internal static System.Windows.Size CurrentSize(Window window, Rect bounds)
        {
            var screen = ScreenFor(new WindowInteropHelper(window).Handle, null);
            return InDips(window, screen, bounds.Width, bounds.Height);
        }

        internal static void Remember(Window window, Preferences prefs)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            NativeRect rect;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out rect)) return;
            var screen = Forms.Screen.FromHandle(hwnd);
            var area = screen.WorkingArea;
            prefs.WidgetMonitor = screen.DeviceName;
            prefs.WidgetX = Fraction(rect.Left - area.Left, area.Width - (rect.Right - rect.Left));
            prefs.WidgetY = Fraction(rect.Top - area.Top, area.Height - (rect.Bottom - rect.Top));
        }

        private static double Fraction(int offset, int available)
        {
            return available <= 0 ? 0 : Math.Max(0, Math.Min(1, (double)offset / available));
        }

        internal static void Place(Window window, Preferences prefs, bool compact)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            NativeRect rect;
            if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out rect)) return;
            var screen = ScreenFor(hwnd, compact ? prefs.WidgetMonitor : null);
            Rectangle area = screen.WorkingArea;
            int width = rect.Right - rect.Left, height = rect.Bottom - rect.Top;
            var current = Forms.Screen.FromHandle(hwnd);
            bool changesScreen = screen.DeviceName != current.DeviceName;
            if (changesScreen)
            {
                var logical = InDips(window, current, width, height);
                var work = InDips(window, screen, area.Width, area.Height);
                width = (int)Math.Round(Math.Min(area.Width, logical.Width * area.Width / work.Width));
                height = (int)Math.Round(Math.Min(area.Height, logical.Height * area.Height / work.Height));
            }
            width = Math.Min(area.Width, width);
            height = Math.Min(area.Height, height);
            int roomX = area.Width - width;
            int roomY = area.Height - height;
            int x = Math.Max(0, Math.Min(roomX, rect.Left - area.Left));
            int y = Math.Max(0, Math.Min(roomY, rect.Top - area.Top));
            if (compact)
            {
                x = Position(prefs.WidgetX, roomX, Math.Max(0, roomX - 20));
                y = Position(prefs.WidgetY, roomY, Math.Min(20, roomY));
            }
            x += area.Left; y += area.Top;
            if (changesScreen)
            {
                // Let WPF handle the DPI transition before applying bounds expressed in destination pixels.
                SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, 0x15);
                if (!GetWindowRect(hwnd, out rect)) return;
            }
            bool sameSize = rect.Right - rect.Left == width && rect.Bottom - rect.Top == height;
            if (sameSize && x == rect.Left && y == rect.Top) return;
            // Preserve keyboard focus and Z order. Constrain oversize windows to this monitor's work area.
            SetWindowPos(hwnd, IntPtr.Zero, x, y, width, height, sameSize ? 0x15u : 0x14u);
        }

        private static int Position(double? ratio, int room, int fallback)
        {
            if (!ratio.HasValue || double.IsNaN(ratio.Value) || double.IsInfinity(ratio.Value)) return fallback;
            return (int)Math.Round(room * Math.Max(0, Math.Min(1, ratio.Value)));
        }
    }
}

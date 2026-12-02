using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QuotaDesk
{
    internal static class ResidentTests
    {
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr hwnd);

        public static void Run()
        {
            var window = new Window();
            using (var resident = new Resident(window, true))
            {
                var native = new WindowInteropHelper(window);
                resident.EnsureToolWindow();
                if (window.ShowInTaskbar || native.Handle != IntPtr.Zero)
                    throw new Exception("A background window must start without a shell surface");

                IntPtr hwnd = native.EnsureHandle();
                CheckHiddenToolWindow(hwnd);
                window.WindowStyle = WindowStyle.None;
                window.ResizeMode = ResizeMode.NoResize;
                resident.EnsureToolWindow();
                CheckHiddenToolWindow(hwnd);
                window.ResizeMode = ResizeMode.CanResize;
                window.WindowStyle = WindowStyle.SingleBorderWindow;
                resident.EnsureToolWindow();
                CheckHiddenToolWindow(hwnd);

                bool closed = false;
                window.Closed += delegate { closed = true; };
                window.Close();
                if (closed || IsWindowVisible(hwnd)) throw new Exception("Dismissal must leave the resident window alive");
                resident.CloseForExit();
                if (!closed) throw new Exception("Explicit exit must release the resident window");
            }
        }

        private static void CheckHiddenToolWindow(IntPtr hwnd)
        {
            const int toolWindow = 0x80, appWindow = 0x40000;
            int style = GetWindowLong(hwnd, -20);
            if ((style & toolWindow) == 0 || (style & appWindow) != 0 || IsWindowVisible(hwnd))
                throw new Exception("Resident HWND must retain tool-window styles and remain hidden");
        }
    }
}

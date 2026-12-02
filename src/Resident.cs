using System;
using System.ComponentModel;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace QuotaDesk
{
    internal sealed class Resident : IDisposable
    {
        private const int ExtendedStyle = -20;
        private const int ToolWindow = 0x00000080;
        private const int AppWindow = 0x00040000;
        private const int SystemCommand = 0x0112;
        private const int MinimizeCommand = 0xF020;
        private readonly Window window;
        private readonly bool trayEnabled;
        private HwndSource source;
        private WindowState restoredState = WindowState.Normal;
        private bool exiting;

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr hwnd, int index);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

        public Resident(Window window, bool trayEnabled)
        {
            this.window = window;
            this.trayEnabled = trayEnabled;
            window.ShowInTaskbar = false;
            window.SourceInitialized += OnSourceInitialized;
            if (!trayEnabled) return;
            window.Closing += OnClosing;
            window.StateChanged += OnStateChanged;
        }

        private void OnSourceInitialized(object sender, EventArgs args)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            EnsureToolWindow();
            if (!trayEnabled) return;
            source = HwndSource.FromHwnd(hwnd);
            source.AddHook(OnMessage);
        }

        public void EnsureToolWindow()
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int style = GetWindowLong(hwnd, ExtendedStyle);
            int expected = (style | ToolWindow) & ~AppWindow;
            if (style != expected) SetWindowLong(hwnd, ExtendedStyle, expected);
        }

        private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (!exiting && message == SystemCommand && (wParam.ToInt64() & 0xFFF0) == MinimizeCommand)
            {
                handled = true;
                Hide();
            }
            return IntPtr.Zero;
        }

        private void OnClosing(object sender, CancelEventArgs e)
        {
            if (exiting) return;
            e.Cancel = true;
            Hide();
        }

        private void OnStateChanged(object sender, EventArgs args)
        {
            if (window.WindowState != WindowState.Minimized) restoredState = window.WindowState;
            else if (!exiting) Hide();
        }

        public void Hide()
        {
            if (!exiting) window.Hide();
        }

        public void Open()
        {
            if (exiting) return;
            if (window.WindowState == WindowState.Minimized) window.WindowState = restoredState;
            window.Show();
            var dialog = window.OwnedWindows.OfType<Window>().LastOrDefault(w => w.IsVisible);
            (dialog ?? window).Activate();
        }

        public void CloseForExit()
        {
            if (exiting) return;
            exiting = true;
            window.Close();
        }

        public void Dispose()
        {
            exiting = true;
            window.SourceInitialized -= OnSourceInitialized;
            window.Closing -= OnClosing;
            window.StateChanged -= OnStateChanged;
            if (source != null && !source.IsDisposed) source.RemoveHook(OnMessage);
        }
    }
}

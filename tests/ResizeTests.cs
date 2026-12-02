using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuotaDesk
{
    internal static class ResizeTests
    {
        [StructLayout(LayoutKind.Sequential)]
        private struct NativeRect { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr handle, out NativeRect bounds);
        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr handle, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr handle, int index);

        internal static void Run(string images)
        {
            CheckLayout(images);
            CheckNativeWindow();
        }

        internal static void CheckLayout(string images)
        {
            var prefs = new Preferences();
            for (int index = 0; index < 7; index++)
            {
                prefs.Accounts.Add(new Account { Provider = "opencode-go", Name = "账户 " + (index + 1),
                    Last = new Snapshot { Metrics = new List<Metric> {
                        new Metric { Label = "5 小时剩余", Unit = "%", Value = 77, Limit = 100 },
                        new Metric { Label = "本周剩余", Unit = "%", Value = 41, Limit = 100 } } } });
            }
            var widget = WidgetView.Build(prefs, a => false, a => null, a => { }, delegate { }, delegate { },
                delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            Layout(widget, 216, 128);
            var scroll = Children<ScrollViewer>(widget).Single();
            Assert(scroll.ViewportHeight >= 48 && scroll.ScrollableHeight > 0 && scroll.ScrollableWidth == 0,
                "Minimum size keeps a complete row and scrolls vertically");
            var footerButton = FindButton(widget, "打开完整账户面板");
            Rect footer = Bounds(footerButton, widget);
            foreach (string name in new[] { "打开完整账户面板", "刷新自动查询的账户", "取消窗口置顶", "收起到系统托盘" })
            {
                var bounds = Bounds(FindButton(widget, name), widget);
                Assert(bounds.Width >= 24 && bounds.Height >= 18 && bounds.Left >= 0 && bounds.Top >= 0 &&
                    bounds.Right <= widget.ActualWidth && bounds.Bottom <= widget.ActualHeight, "Control reachable at minimum size: " + name);
            }
            scroll.ScrollToBottom();
            widget.UpdateLayout();
            var last = Bounds(FindButton(widget, "查看 账户 7 的额度明细"), widget);
            Assert(last.Bottom <= footer.Top + 1 && last.Top >= Bounds(scroll, widget).Top - 1, "Last account scrolls fully into view");
            Assert(Bounds(footerButton, widget) == footer, "Footer stays fixed while scrolling");
            SaveImage(widget, images, "widget-narrow");

            Layout(widget, 650, 440);
            Assert(scroll.ScrollableWidth == 0, "Wide cards never scroll horizontally");
            var first = FindButton(widget, "查看 账户 1 的额度明细");
            var second = FindButton(widget, "查看 账户 2 的额度明细");
            var third = FindButton(widget, "查看 账户 3 的额度明细");
            Assert(Bounds(first, widget).Top == Bounds(second, widget).Top && Bounds(first, widget).Right <= Bounds(second, widget).Left &&
                Bounds(first, widget).Bottom <= Bounds(third, widget).Top, "Wide viewport arranges accounts in two columns");
            Assert(Children<TextBlock>(first).Single(t => t.Text == "41%").ActualWidth > 0, "Wide cards show secondary windows");
            SaveImage(widget, images, "widget-wide");
            Layout(widget, 1100, 390);
            first = FindButton(widget, "查看 账户 1 的额度明细"); third = FindButton(widget, "查看 账户 3 的额度明细");
            second = FindButton(widget, "查看 账户 2 的额度明细");
            Assert(Bounds(first, widget).Top == Bounds(second, widget).Top && Bounds(first, widget).Bottom <= Bounds(third, widget).Top,
                "An extra-wide viewport retains exactly two columns");
            Layout(widget, (int)TileLayout.TwoColumnWidth + 2, 390);
            first = FindButton(widget, "查看 账户 1 的额度明细"); second = FindButton(widget, "查看 账户 2 的额度明细");
            Assert(Bounds(first, widget).Top == Bounds(second, widget).Top, "Cards share a row at the common breakpoint");
            Layout(widget, 240, 200);
            first = FindButton(widget, "查看 账户 1 的额度明细");
            var secondary = Children<TextBlock>(first).Single(t => t.Text == "41%");
            Assert(((StackPanel)secondary.Parent).Visibility == Visibility.Collapsed && scroll.ScrollableHeight > 0,
                "Shrinking the same widget returns to its compact one-reading row");
        }

        private static void CheckNativeWindow()
        {
            var store = new Store(Path.Combine(Path.GetTempPath(), "QuotaDesk-resize-" + Guid.NewGuid().ToString("N")));
            var prefs = store.Load();
            Vector widgetSize, panelSize;
            using (var dashboard = new Dashboard(store, prefs, false))
            {
                var window = dashboard.Window;
                window.Left = 100; window.Top = 100;
                RealizeWithoutActivation(window);
                IntPtr hwnd = new WindowInteropHelper(window).EnsureHandle();
                NativeRect bounds;
                Assert(GetWindowRect(hwnd, out bounds), "Read isolated HWND geometry");
                int x = (bounds.Left + bounds.Right) / 2, y = (bounds.Top + bounds.Bottom) / 2;
                int left = bounds.Left + 2, right = bounds.Right - 3, top = bounds.Top + 2, bottom = bounds.Bottom - 3;
                Hit(hwnd, left, y, 10); Hit(hwnd, right, y, 11);
                Hit(hwnd, x, top, 12); Hit(hwnd, x, bottom, 15);
                Hit(hwnd, left, top, 13); Hit(hwnd, right, top, 14);
                Hit(hwnd, left, bottom, 16); Hit(hwnd, right, bottom, 17); Hit(hwnd, x, y, 1);

                AssertToolWindow(hwnd);
                widgetSize = Resize(hwnd, window, bounds.Right - bounds.Left + 85, bounds.Bottom - bounds.Top + 69);
                ShowPanel(window);
                AssertToolWindow(hwnd);
                Assert(GetWindowRect(hwnd, out bounds), "Read account panel geometry");
                panelSize = Resize(hwnd, window, bounds.Right - bounds.Left + 47, bounds.Bottom - bounds.Top - 37);
                ((Button)window.FindName("WidgetMode")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert(Math.Abs(window.Width - widgetSize.X) <= 1 && Math.Abs(window.Height - widgetSize.Y) <= 1,
                    "Switching back keeps widget dimensions after independent panel resize");
                AssertToolWindow(hwnd);
                window.Close();
            }
            using (var restored = new Dashboard(store, store.Load(), false))
            {
                Assert(Math.Abs(restored.Window.Width - widgetSize.X) <= 1 && Math.Abs(restored.Window.Height - widgetSize.Y) <= 1,
                    "New dashboard restores user-selected width and height");
                RealizeWithoutActivation(restored.Window);
                ShowPanel(restored.Window);
                Assert(Math.Abs(restored.Window.Width - panelSize.X) <= 1 && Math.Abs(restored.Window.Height - panelSize.Y) <= 1,
                    "New dashboard restores independent account panel dimensions");
                restored.Window.Close();
            }
        }

        private static void RealizeWithoutActivation(Window window)
        {
            // Switching WindowChrome requires WPF's real presentation source and Window template.
            // Fully transparent, out of the taskbar and non-activating, this test surface stays invisible.
            window.Opacity = 0;
            window.Topmost = false;
            window.ShowActivated = false;
            window.Show();
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            window.Hide();
        }

        private static void ShowPanel(Window window)
        {
            var widget = (FrameworkElement)window.Content;
            Layout(widget, (int)window.Width, (int)window.Height);
            FindButton(widget, "打开完整账户面板").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
        }

        private static void AssertToolWindow(IntPtr hwnd)
        {
            int style = GetWindowLong(hwnd, -20);
            Assert((style & 0x80) != 0 && (style & 0x40000) == 0, "Tool window stays out of taskbar");
        }

        private static Vector Resize(IntPtr hwnd, Window window, int width, int height)
        {
            SendMessage(hwnd, 0x0231, IntPtr.Zero, IntPtr.Zero); // WM_ENTERSIZEMOVE
            Assert(SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height, 0x16), "Resize isolated HWND without showing it");
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            SendMessage(hwnd, 0x0232, IntPtr.Zero, IntPtr.Zero); // WM_EXITSIZEMOVE
            window.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            var device = HwndSource.FromHwnd(hwnd).CompositionTarget.TransformFromDevice;
            return device.Transform(new Vector(width, height));
        }

        private static void Hit(IntPtr handle, int x, int y, int expected)
        {
            var point = new IntPtr(unchecked((int)(((uint)y & 0xFFFF) << 16 | ((uint)x & 0xFFFF))));
            int actual = SendMessage(handle, 0x0084, IntPtr.Zero, point).ToInt32();
            Assert(actual == expected, "WM_NCHITTEST expected " + expected + " and returned " + actual);
        }

        private static void Layout(FrameworkElement widget, int width, int height)
        {
            widget.Measure(new Size(width, height)); widget.Arrange(new Rect(0, 0, width, height)); widget.UpdateLayout();
        }

        private static Rect Bounds(FrameworkElement control, FrameworkElement root)
        {
            return control.TransformToAncestor(root).TransformBounds(new Rect(control.RenderSize));
        }

        private static Button FindButton(FrameworkElement widget, string name)
        {
            return Children<Button>(widget).Single(b => AutomationProperties.GetName(b) == name);
        }

        private static IEnumerable<T> Children<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var next = VisualTreeHelper.GetChild(root, i);
                if (next is T) yield return (T)next;
                foreach (var child in Children<T>(next)) yield return child;
            }
        }

        private static void SaveImage(FrameworkElement widget, string directory, string name)
        {
            var bitmap = new RenderTargetBitmap((int)widget.ActualWidth, (int)widget.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(widget);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var file = File.Create(Path.Combine(directory, name + ".png"))) png.Save(file);
        }

        private static void Assert(bool value, string what)
        {
            if (!value) throw new Exception("Widget resizing failed: " + what);
        }
    }
}

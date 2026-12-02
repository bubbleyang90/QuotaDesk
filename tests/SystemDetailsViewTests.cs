using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuotaDesk
{
    internal static class SystemDetailsViewTests
    {
        internal static WidgetReading Example()
        {
            const long gib = 1024L * 1024 * 1024;
            var cpu = new WidgetReading { Id = "cpu", Summary = "23%", Fraction = .23,
                History = new List<double> { 28, 18, 23, 37, 26, 17, 22, 31, 24, 20, 23 },
                SystemData = new SystemDetailData { CpuName = "示例处理器", LogicalProcessors = 12,
                    UserFraction = .15, KernelFraction = .08, IdleFraction = .77, IntervalSeconds = 2 } };
            var memory = new WidgetReading { Id = "memory", Summary = "37.5%", Fraction = .375,
                History = new List<double> { 34, 35, 36, 36, 37, 38, 38, 37.5 },
                SystemData = new SystemDetailData { PhysicalTotalBytes = (ulong)(32 * gib), PhysicalAvailableBytes = (ulong)(20 * gib),
                    CommitBytes = (ulong)(17 * gib), CommitLimitBytes = (ulong)(48 * gib) } };
            var disk = new WidgetReading { Id = "disk", Summary = "384 GiB 可用", Fraction = .625,
                SystemData = new SystemDetailData { Volumes = new List<VolumeReading> {
                    new VolumeReading { Name = @"C:\", TotalBytes = 512 * gib, FreeBytes = 128 * gib },
                    new VolumeReading { Name = @"D:\", TotalBytes = 512 * gib, FreeBytes = 256 * gib } } } };
            var net = new WidgetReading { Id = "network", Summary = "↓ 246 KiB/s  ↑ 32 KiB/s", Status = "网络速率",
                History = new List<double> { 40, 110, 82, 244, 210, 278 },
                SystemData = new SystemDetailData { DownloadBytesPerSecond = 246 * 1024, UploadBytesPerSecond = 32 * 1024,
                    IntervalSeconds = 2, Interfaces = new List<NetworkPortReading> {
                        new NetworkPortReading { Id = "sample1", Name = "Ethernet 1", Type = "以太网", LinkBitsPerSecond = 1000000000,
                            ReceivedBytes = 9 * gib, SentBytes = gib, DownloadBytesPerSecond = 230 * 1024, UploadBytesPerSecond = 28 * 1024,
                            IPv4 = "192.0.2.14", IPv6 = "2001:db8::14", Gateway = "192.0.2.1", Dns = "192.0.2.53" },
                        new NetworkPortReading { Id = "sample2", Name = "Wi-Fi", Type = "Wi-Fi", LinkBitsPerSecond = 300000000,
                            ReceivedBytes = 24 * 1024 * 1024, SentBytes = 3 * 1024 * 1024,
                            DownloadBytesPerSecond = 16 * 1024, UploadBytesPerSecond = 4 * 1024,
                            IPv4 = "198.51.100.23", Gateway = "198.51.100.1" } } } };
            return SystemWidgets.SystemReading(new List<WidgetReading> { cpu, memory, net, disk });
        }

        internal static void Run(string images)
        {
            var sample = Example();
            var view = new SystemDetailsView();
            var host = new Border { Child = view.Root, Padding = new Thickness(8) };
            host.SetResourceReference(Border.BackgroundProperty, "Canvas");
            System.Windows.Documents.TextElement.SetFontFamily(host, new FontFamily("Microsoft YaHei UI"));
            view.Update(sample);
            Layout(host, 610);
            var cpu = Card(view, "处理器");
            var memory = Card(view, "内存");
            var disk = Card(view, "磁盘");
            var network = Card(view, "网络");
            Point pc = Position(cpu, host), pm = Position(memory, host), pd = Position(disk, host), pn = Position(network, host);
            Check(Math.Abs(pc.Y - pm.Y) < 1 && pm.X > pc.X + 200 && Math.Abs(pd.Y - pn.Y) < 1 && pd.Y > pc.Y,
                "Two rows of system cards at 610 DIP");
            Has(cpu, "用户 15%", "内核 8%", "空闲 77%", "示例处理器", "12 个逻辑处理器", "采样间隔 2 秒");
            var split = Desc<Grid>(cpu).Single(g => g.Height == 5 && g.ColumnDefinitions.Count == 3);
            Check(split.ActualWidth > 150 && Math.Abs(split.ColumnDefinitions[0].ActualWidth / split.ActualWidth - .15) < .01 &&
                Math.Abs(split.ColumnDefinitions[1].ActualWidth / split.ActualWidth - .08) < .01 &&
                Math.Abs(split.ColumnDefinitions[2].ActualWidth / split.ActualWidth - .77) < .01, "Measured colored CPU segments match the kernel time counters");
            Check(split.Children.OfType<Border>().Select(b => b.Background).Distinct().Count() == 3, "Three distinct CPU resource brushes");
            Has(memory, "已用 12 GiB / 32 GiB", "可用 20 GiB", "系统提交 17 GiB / 48 GiB");
            Check(!Contains(cpu, "23%") && !Contains(memory, "37.5%"), "Structured detail headlines complement the overview utilization");
            Has(disk, @"C:\", @"D:\", "128 GiB 可用", "256 GiB 可用", "已用 384 GiB / 512 GiB");
            Has(network, "246 KiB/s", "32 KiB/s", "2 个活动接口");
            Check(!Contains(view.Root, "192.0.2.14"), "Network configuration is collapsed initially");
            if (images != null) Save(host, Path.Combine(images, "system-detail-cards.png"));
            var toggle = view.NetworkToggle;
            int changes = 0; view.NetworkExpandedChanged += delegate { changes++; };
            toggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Layout(host, 610);
            Check(view.NetworkExpanded && changes == 1 && AutomationProperties.GetName(toggle) == "收起网络接口明细", "Network toggle expands and publishes one state change");
            Has(view.InterfaceDetails, "Ethernet 1", "1 Gbps", "300 Mbps", "230 KiB/s", "28 KiB/s", "IPv4  192.0.2.14", "IPv6  2001:db8::14",
                "网关  192.0.2.1", "DNS  192.0.2.53", "累计接收 9 GiB", "累计发送 1 GiB");

            var portName = Desc<TextBlock>(view.InterfaceDetails).Single(t => t.Text == "Ethernet 1");
            var wifi = Desc<TextBlock>(view.InterfaceDetails).Single(t => t.Text == "Wi-Fi");
            Point pe = Position(portName, host), pw = Position(wifi, host);
            Check(Math.Abs(pe.Y - pw.Y) < 1 && pw.X - pe.X > 200, "Two real network interfaces pair across a wide window");
            if (images != null)
            {
                bool previous = Palette.IsDark;
                try
                {
                    Palette.Install(Application.Current, true);
                    var dark = new SystemDetailsView();
                    dark.Update(sample); dark.SetNetworkExpanded(true);
                    var darkHost = new Border { Child = dark.Root, Background = Palette.Brush("Canvas"), Padding = host.Padding };
                    System.Windows.Documents.TextElement.SetFontFamily(darkHost, new FontFamily("Microsoft YaHei UI"));
                    Layout(darkHost, 610);
                    Check(((SolidColorBrush)Card(dark, "处理器").Background).Color == Palette.Brush("Raised").Color,
                        "Network screenshot uses the installed dark card palette");
                    Save(darkHost, Path.Combine(images, "system-detail-interfaces-dark.png"));
                }
                finally { Palette.Install(Application.Current, previous); Layout(host, 610); }
            }
            var driveName = Desc<TextBlock>(disk).Single(t => t.Text.Contains(@"C:\"));
            var net = sample.Parts.Single(p => p.Id == "network").SystemData;
            net.NetworkRatesPartial = true; net.DownloadBytesPerSecond = 0; net.Interfaces[0].IPv4 = "192.0.2.27";
            FocusManager.SetIsFocusScope(host, true);
            FocusManager.SetFocusedElement(host, toggle);
            view.Update(sample); view.SetNetworkExpanded(true); Layout(host, 610);
            Check(ReferenceEquals(toggle, FocusManager.GetFocusedElement(host)) && changes == 1 && ReferenceEquals(view.NetworkToggle, toggle) &&
                ReferenceEquals(portName, Desc<TextBlock>(view.InterfaceDetails).Single(t => t.Text == "Ethernet 1")) &&
                ReferenceEquals(driveName, Desc<TextBlock>(disk).Single(t => t.Text.Contains(@"C:\"))), "Live sample retained focused toggle, keyed rows and expanded state");
            Has(view.InterfaceDetails, "192.0.2.27");
            Has(network, "0 B/s", "部分接口速率");
            Check(!Contains(view.Root, "192.0.2.14"), "Changed interface address was removed");

            CheckNarrow(view, host, 216);
            Check(Position(wifi, host).Y > Position(portName, host).Y && Math.Abs(Position(wifi, host).X - Position(portName, host).X) < 1,
                "Both network ports become distinct single-column sections in the minimum window");
            if (images != null) Save(host, Path.Combine(images, "system-detail-narrow.png"));
            var scroller = new ScrollViewer { Content = host, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            Layout(scroller, 350, 250); scroller.ScrollToVerticalOffset(120); Layout(scroller, 350, 250);
            double before = scroller.VerticalOffset;
            view.Update(sample); Layout(scroller, 350, 250);
            Check(before > 50 && Math.Abs(scroller.VerticalOffset - before) < 1, "Sampling does not reset the viewport");
            scroller.Content = null;

            net.Interfaces.RemoveAt(0);
            view.Update(sample); Layout(host, 610);
            Check(!Contains(view.InterfaceDetails, "Ethernet 1") && !Contains(view.InterfaceDetails, "192.0.2.27") && Contains(view.InterfaceDetails, "Wi-Fi"),
                "Only the removed network port disappears");
            view.SetNetworkExpanded(false); Layout(host, 610);
            Check(changes == 2 && !Contains(view.Root, "198.51.100.23") && AutomationProperties.GetName(toggle) == "展开网络接口明细",
                "Collapse removes addresses from the accessible view");

            sample.Parts.Single(p => p.Id == "cpu").SystemData = null;
            sample.Parts.Single(p => p.Id == "cpu").Detail = "早期采样  CPU";
            var ram = sample.Parts.Single(p => p.Id == "memory");
            ram.Failed = true; ram.Summary = "暂不可用"; ram.Detail = "Windows 暂未提供此项读数。";
            var n = sample.Parts.Single(p => p.Id == "network");
            n.SystemData = null; n.Detail = "早期接口详情\nIPv4  192.0.2.31";
            view.Update(sample); view.SetNetworkExpanded(true); Layout(host, 300);
            Has(cpu, "早期采样  CPU"); Has(memory, "暂不可用", "Windows 暂未提供此项读数。"); Has(view.InterfaceDetails, n.Detail);
            Check(!Contains(memory, "20 GiB") && !Contains(view.InterfaceDetails, "Wi-Fi"), "Unavailable and legacy data clear previous structured values");
            Check(Desc<Grid>(memory).Single(g => g.Height == 4).Visibility == Visibility.Collapsed,
                "Old memory utilization is hidden when the latest query failed");
            view.Update(null); Layout(host, 300);
            Has(cpu, "暂无读数"); Has(view.InterfaceDetails, "暂无网络接口读数");
            Check(!Contains(view.Root, "早期"), "Removing all readings clears fallback data");
        }

        private static void CheckNarrow(SystemDetailsView view, FrameworkElement host, int width)
        {
            Layout(host, width);
            var cards = new[] { "处理器", "内存", "磁盘", "网络" }.Select(t => Card(view, t)).ToArray();
            for (int i = 0; i < cards.Length; i++)
            {
                Point pt = Position(cards[i], host);
                Check(pt.X >= 0 && pt.X + cards[i].ActualWidth <= width && (i == 0 || pt.Y > Position(cards[i - 1], host).Y),
                    "Narrow tiles use one column without overflow");
            }
            foreach (var text in Desc<TextBlock>(host).Where(t => t.ActualWidth > 0))
            {
                Point pt = Position(text, host);
                Check(pt.X >= -1 && pt.X + text.ActualWidth <= width + 1, "Details text is within the 216 DIP viewport: " + text.Text);
            }
        }

        private static Border Card(SystemDetailsView view, string name)
        {
            return Desc<Border>(view.Root).Single(b => AutomationProperties.GetName(b) == name + "明细");
        }
        private static Point Position(FrameworkElement item, FrameworkElement root) { return item.TranslatePoint(new Point(), root); }
        private static bool Contains(DependencyObject node, string query)
        {
            return Desc<TextBlock>(node).Any(t => t.Visibility == Visibility.Visible && t.Text.Contains(query));
        }
        private static void Has(DependencyObject root, params string[] queries)
        {
            foreach (string query in queries) Check(Contains(root, query), "Missing text " + query);
        }
        private static IEnumerable<T> Desc<T>(DependencyObject node) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is T) yield return (T)child;
                foreach (var nested in Desc<T>(child)) yield return nested;
            }
        }
        private static void Layout(FrameworkElement root, double width, double height = double.PositiveInfinity)
        {
            root.Measure(new Size(width, height));
            root.Arrange(new Rect(0, 0, width, double.IsInfinity(height) ? root.DesiredSize.Height : height));
            root.UpdateLayout();
        }
        private static void Save(FrameworkElement root, string path)
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(root);
            var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image));
            using (var stream = File.Create(path)) encoder.Save(stream);
        }
        private static void Check(bool value, string reason)
        {
            if (!value) throw new InvalidOperationException("System details: " + reason);
        }
    }
}

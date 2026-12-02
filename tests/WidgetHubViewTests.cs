using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuotaDesk
{
    internal static class WidgetHubViewTests
    {
        public static void Run(string images)
        {
            var events = new List<string>();
            var hub = new WidgetHubView(id => events.Add(id), () => events.Add("manage"), () => events.Add("accounts"),
                () => events.Add("drag"), () => events.Add("hide"));
            hub.OpenReader = () => events.Add("reader");
            string[] order = { "feed", "quota", "system", "battery", "clock" };
            var cpu = new WidgetReading { Id = "cpu", Summary = "23%", Status = "系统总占用", Detail = "逻辑处理器    12",
                Fraction = .23, History = new List<double> { 10, 20, 15, 30, 23, 40, 24, 25, 37, 28, 34, 17, 23 } };
            var memory = new WidgetReading { Id = "memory", Summary = "54%", Status = "物理内存", Detail = "已用  8.6 / 16 GiB",
                Fraction = .54, History = new List<double> { 45, 46, 44, 50, 47, 49, 54 } };
            var network = new WidgetReading { Id = "network", Summary = "↓ 246 KiB/s  ↑ 32 KiB/s", Status = "网络速率",
                Detail = "下行  246 KiB/s\n上行  32 KiB/s\n接口  以太网\n本地 IP  192.0.2.14", History = new List<double> { 40, 110, 82, 244, 210, 278 } };
            var disk = new WidgetReading { Id = "disk", Summary = "128 GiB 可用", Status = "系统盘", Detail = "C:    128 GiB 可用 / 512 GiB", Fraction = .75 };
            var group = SystemWidgets.SystemReading(new List<WidgetReading> { cpu, memory, network, disk });
            var clock = SystemWidgets.Clock(new DateTimeOffset(2026, 12, 1, 8, 43, 0, TimeSpan.Zero));
            var values = new Dictionary<string, WidgetReading> {
                { "feed", new WidgetReading { Summary = "旧文章标题", Articles = new List<WidgetArticle> {
                    new WidgetArticle { Title = "旧文章标题", Text = "这段旧正文只属于独立阅读器。" } } } },
                { "quota", new WidgetReading { Summary = "2 / 4 个账户有读数", Detail = "示例套餐 A  ·  剩余 80%\n示例套餐 B  ·  剩余 20%" } },
                { "system", group }, { "clock", clock }
            };
            hub.Update(order, values);
            Layout(hub.Root, 740, 650); Save(hub.Root, Path.Combine(images, "hub.png"));
            var viewport = Controls<ScrollViewer>(hub.Root).Single();
            var feed = Find(hub.Root, "查看订阅阅读"); var system = Find(hub.Root, "查看系统状态");
            var battery = Find(hub.Root, "查看电池"); var time = Find(hub.Root, "查看世界时钟");
            Assert(!HasDetail(hub.Root) && system.ActualWidth > battery.ActualWidth * 1.9 &&
                Math.Abs(Top(battery, viewport) - Top(time, viewport)) < 1, "Grouped system is full width and independent cards remain paired");

            Press(feed); hub.Open("feed"); Layout(hub.Root, 740, 650);
            Assert(events.SequenceEqual(new[] { "reader", "reader" }) && !HasDetail(hub.Root) &&
                !VisibleText(hub.Root).Any(v => v.Contains("旧文章") || v.Contains("旧正文")), "Feed clicks and tray launches open the separate reader without displaying its content");

            var cpuTile = Find(hub.Root, "查看处理器所在的系统状态");
            var memoryTile = Find(hub.Root, "查看内存所在的系统状态");
            var networkTile = Find(hub.Root, "展开网络详情"); var diskTile = Find(hub.Root, "查看磁盘所在的系统状态");
            var parts = new[] { cpuTile, memoryTile, networkTile, diskTile };
            for (int i = 0; i < parts.Length; i++)
                Assert(VisibleText(parts[i]).Contains(WidgetCatalog.Title(group.Parts[i].Id)) && VisibleText(parts[i]).Contains(group.Parts[i].Summary),
                    "Each system metric has its own name and measured value");
            Assert(Math.Abs(Top(cpuTile, viewport) - Top(memoryTile, viewport)) < 1 &&
                Math.Abs(Top(networkTile, viewport) - Top(diskTile, viewport)) < 1 &&
                Math.Abs(Top(cpuTile, viewport) - Top(networkTile, viewport)) < 1 &&
                Left(cpuTile, viewport) < Left(memoryTile, viewport) && Left(memoryTile, viewport) < Left(networkTile, viewport) &&
                Left(networkTile, viewport) < Left(diskTile, viewport), "All four metrics fit a single row in a wide system card");

            Press(system); Layout(hub.Root, 740, 650);
            var close = Find(hub.Root, "收起详情");
            var layer = DetailLayer(close, system);
            Assert(Shown(system) && Shown(battery) && layer.ActualWidth > battery.ActualWidth * 1.8 &&
                Top(layer, viewport) >= Top(networkTile, viewport) + networkTile.ActualHeight - 1 &&
                Top(layer, viewport) + layer.ActualHeight <= Top(battery, viewport) + 1 &&
                VisibleText(layer).Contains(cpu.Detail) && VisibleText(layer).Contains(memory.Detail) && VisibleText(layer).Contains(disk.Detail),
                "All four system sections open below the group without replacing the overview");
            Press(Find(hub.Root, "展开网络接口明细")); Layout(hub.Root, 740, 650);
            Assert(VisibleText(layer).Contains(network.Detail), "The system detail can expand its network interface section");
            Press(Find(hub.Root, "收起网络接口明细")); Press(system); Layout(hub.Root, 740, 650);
            Assert(!HasDetail(hub.Root), "Clicking the group again closes it");
            Press(networkTile); Layout(hub.Root, 740, 650);
            Assert(VisibleText(DetailLayer(Find(hub.Root, "收起详情"), system)).Contains(network.Detail) &&
                HasDetail(hub.Root), "Network opens directly from its metric in one click");
            Press(Find(hub.Root, "收起网络详情")); Layout(hub.Root, 740, 650);
            Assert(!VisibleText(hub.Root).Contains(network.Detail) && HasDetail(hub.Root), "Network can collapse independently");

            FocusManager.SetIsFocusScope(hub.Root, true); FocusManager.SetFocusedElement(hub.Root, networkTile);
            cpu.Summary = "38%"; cpu.Fraction = .38; cpu.History.Add(38);
            memory.Failed = true; memory.Summary = "暂不可用";
            hub.Update(order, values); Layout(hub.Root, 740, 650);
            Assert(ReferenceEquals(networkTile, Find(hub.Root, "展开网络详情")) && ReferenceEquals(FocusManager.GetFocusedElement(hub.Root), networkTile) &&
                VisibleText(cpuTile).Contains("38%") && VisibleText(memoryTile).Contains("暂不可用") &&
                !Controls<System.Windows.Shapes.Ellipse>(memoryTile).Any(Shown) && VisibleText(diskTile).Contains(disk.Summary),
                "Each part updates independently while preserving controls, focus and the expanded section");
            memory.Failed = false; memory.Summary = "54%"; hub.Update(order, values);

            Layout(hub.Root, 420, 360);
            Assert(Math.Abs(Top(cpuTile, viewport) - Top(memoryTile, viewport)) < 1 &&
                Top(networkTile, viewport) > Top(cpuTile, viewport) && Math.Abs(Top(networkTile, viewport) - Top(diskTile, viewport)) < 1,
                "Medium card pairs two metrics per row");
            Layout(hub.Root, 216, 175);
            Assert(Top(cpuTile, viewport) < Top(memoryTile, viewport) && Top(memoryTile, viewport) < Top(networkTile, viewport) &&
                Top(networkTile, viewport) < Top(diskTile, viewport) && viewport.ScrollableWidth == 0,
                "Narrow system card keeps each labeled part legible in one column");
            viewport.ScrollToVerticalOffset(100); hub.Root.UpdateLayout();
            double offset = viewport.VerticalOffset; hub.Update(order, values); Layout(hub.Root, 216, 175);
            Assert(Math.Abs(viewport.VerticalOffset - offset) < 1 && Controls<ScrollViewer>(hub.Root).Count() == 1, "Sampling does not reset the reader position");
            Press(Find(hub.Root, "收起详情")); Layout(hub.Root, 740, 650);
            Press(battery); Layout(hub.Root, 740, 650);
            Assert(HasDetail(hub.Root) && VisibleText(DetailLayer(Find(hub.Root, "收起详情"), battery)).Any(t => t.StartsWith("等待读取")),
                "An uninitialized battery still expands");
            Press(time); Layout(hub.Root, 740, 650);
            Assert(Controls<WorldClockView>(hub.Root).Count(Shown) == 1 && !VisibleText(hub.Root).Contains(clock.Detail),
                "World clock replaces the battery detail with analogue city clocks");
            using (var source = new HwndSource(new HwndSourceParameters("QuotaDeskInlineTest") { Width = 1, Height = 1, WindowStyle = 0 }))
            {
                var key = new KeyEventArgs(Keyboard.PrimaryDevice, source, 0, Key.Escape) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
                time.RaiseEvent(key); Layout(hub.Root, 740, 650);
                Assert(key.Handled && !HasDetail(hub.Root), "Escape closes an inline detail");
            }
            hub.Open("quota"); hub.Open("quota"); Layout(hub.Root, 740, 650);
            Assert(!HasDetail(hub.Root) && VisibleText(hub.Root).Contains(values["quota"].Detail),
                "Tray navigation reveals the complete legacy quota text in its own card");
            Press(Find(hub.Root, "打开额度小窗"));
            Press(Find(hub.Root, "管理组件")); Press(Find(hub.Root, "打开完整账户面板")); Press(Find(hub.Root, "收起到系统托盘"));
            Assert(events.SequenceEqual(new[] { "reader", "reader", "quota", "manage", "accounts", "hide" }), "Controls dispatch distinct actions");

            var widths = new HashSet<string> { "feed", "quota", "system" };
            hub.SetFull = (id, full) => { if (full) widths.Add(id); else widths.Remove(id); hub.SetTileWidths(widths); };
            var half = (MenuItem)system.ContextMenu.Items[1];
            Assert((string)half.Header == "半行并排", "System has the usual keyboard-accessible width menu");
            half.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Layout(hub.Root, 740, 650);
            Assert(Math.Abs(system.ActualWidth - battery.ActualWidth) < 1 && Math.Abs(Top(system, viewport) - Top(battery, viewport)) < 40,
                "The system group may share a row with another card");
            hub.Open("system"); hub.Update(new[] { "clock" }, values); Layout(hub.Root, 342, 180); hub.Open("feed");
            Assert(!HasDetail(hub.Root) && !Controls<Button>(hub.Root).Any(b => Name(b) == "查看系统状态") && events.Last() == "hide",
                "Disabled widgets close and cannot be reopened through the tray");

            hub.SetTileWidths(null); hub.Update(new[] { "system", "battery", "clock", "quota", "feed" }, values);
            var example = SystemDetailsViewTests.Example();
            values["system"] = example;
            values["battery"] = new WidgetReading { Id = "battery", Summary = "87%", Status = "正在充电", Fraction = .87, Detail = "外接电源" };
            hub.Update(new[] { "system", "battery", "clock", "quota", "feed" }, values);
            Layout(hub.Root, 620, 615); viewport.ScrollToTop(); hub.Root.UpdateLayout();
            Save(hub.Root, Path.Combine(images, Palette.IsDark ? "system-group-dark.png" : "system-group.png"));
            hub.Update(new[] { "system" }, values); hub.Open("system");
            Layout(hub.Root, 744, 640); viewport.ScrollToTop(); hub.Root.UpdateLayout();
            var net = Find(hub.Root, "展开网络详情");
            var netData = example.Parts.Single(p => p.Id == "network").SystemData;
            Assert(VisibleText(net).Contains("物理网卡") && VisibleText(net).Contains("↓ " + SystemWidgets.Bytes(netData.DownloadBytesPerSecond.Value) + "/s") &&
                VisibleText(net).Contains("↑ " + SystemWidgets.Bytes(netData.UploadBytesPerSecond.Value) + "/s"),
                "The home card labels physical-only rates and shows both directions separately");
            Assert(VisibleText(Find(hub.Root, "查看磁盘所在的系统状态")).Count(t => t.Contains("%")) == 1,
                "The disk overview pairs aggregate utilization with available space");
            var drawer = DetailLayer(Find(hub.Root, "收起详情"), Find(hub.Root, "查看系统状态"));
            int fittedHeight = (int)Math.Ceiling(Top(drawer, hub.Root) + drawer.ActualHeight) + 52;
            Layout(hub.Root, 744, fittedHeight);
            Save(hub.Root, Path.Combine(images, "system-status-wide.png"), 144);
            Layout(hub.Root, 318, 550); viewport.ScrollToTop(); hub.Root.UpdateLayout();
            var smallCpu = Find(hub.Root, "查看处理器所在的系统状态");
            var smallMemory = Find(hub.Root, "查看内存所在的系统状态");
            Assert(viewport.ScrollableWidth == 0 && Math.Abs(Top(smallCpu, viewport) - Top(smallMemory, viewport)) < 1 &&
                Left(smallCpu, viewport) < Left(smallMemory, viewport), "A small window fits two metrics per row above the narrow details");
            Save(hub.Root, Path.Combine(images, "system-status-narrow.png"));
            Press(Find(hub.Root, "收起详情"));
            CheckUncountedInterfaces(hub, values, example.Parts.Single(p => p.Id == "network"));
        }

        private static void CheckUncountedInterfaces(WidgetHubView hub, Dictionary<string, WidgetReading> values, WidgetReading network)
        {
            var data = network.SystemData;
            var port = data.Interfaces.Single(p => p.Kind == AdapterKind.Virtual);
            data.Interfaces = new List<NetworkPortReading> { port };
            data.DownloadBytesPerSecond = data.UploadBytesPerSecond = null;
            foreach (var kind in new[] { AdapterKind.Virtual, AdapterKind.Unknown })
            {
                port.Kind = kind;
                network.Summary = kind == AdapterKind.Virtual ? "无活动物理网卡" : "物理网卡未确认";
                network.Status = kind == AdapterKind.Virtual ? "仅虚拟接口已连接" : "接口类型待确认";
                hub.Update(new[] { "system" }, values); Layout(hub.Root, 490, 450);
                var tile = Find(hub.Root, "展开网络详情");
                var labels = VisibleText(tile).ToList();
                Assert(labels.Contains("物理网卡") && labels.Contains(network.Summary) && !labels.Any(t => t.Contains("B/s")),
                    "A virtual-only or unknown connection has a physical status and no invented zero");
                Press(tile); Layout(hub.Root, 490, 450);
                var shown = VisibleText(hub.Root).ToList();
                Assert(shown.Contains(port.Name) && shown.Any(t => t.Contains("232 KiB/s")) &&
                    shown.Any(t => t.Contains(kind == AdapterKind.Virtual ? "虚拟接口" : "类型待识别") && t.Contains("不计入概览")),
                    "The home action still reveals individual rates for an uncounted interface");
                Press(Find(hub.Root, "收起详情")); Layout(hub.Root, 490, 450);
            }
        }

        private static bool HasDetail(FrameworkElement root)
        {
            return Controls<Button>(root).Any(b => Name(b) == "收起详情" && Shown(b));
        }

        // Find the detail's branch at its common container with the selected card.
        private static FrameworkElement DetailLayer(FrameworkElement close, FrameworkElement card)
        {
            for (FrameworkElement layer = close; layer != null; )
            {
                var parent = VisualTreeHelper.GetParent(layer) as FrameworkElement;
                if (parent != null && parent.IsAncestorOf(card)) return layer;
                layer = parent;
            }
            throw new Exception("The inline detail and selected card do not share a container");
        }

        private static double Top(FrameworkElement item, FrameworkElement root) { return item.TranslatePoint(new Point(), root).Y; }
        private static double Left(FrameworkElement item, FrameworkElement root) { return item.TranslatePoint(new Point(), root).X; }
        private static string Name(Button b) { return AutomationProperties.GetName(b); }
        private static Button Find(FrameworkElement root, string name)
        {
            return Controls<Button>(root).Single(b => Name(b) == name);
        }
        private static void Press(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static IEnumerable<string> VisibleText(FrameworkElement root)
        {
            return Controls<TextBlock>(root).Where(Shown).Select(t => t.Text);
        }
        private static bool Shown(DependencyObject node)
        {
            for (; node != null; node = VisualTreeHelper.GetParent(node))
                if (node is UIElement && ((UIElement)node).Visibility != Visibility.Visible) return false;
            return true;
        }
        private static IEnumerable<T> Controls<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var item = VisualTreeHelper.GetChild(root, i);
                if (item is T) yield return (T)item;
                foreach (T nested in Controls<T>(item)) yield return nested;
            }
        }
        private static void Layout(FrameworkElement root, int width, int height)
        {
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
            root.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            root.UpdateLayout();
        }
        private static void Save(FrameworkElement root, string file, double dpi = 96)
        {
            var bmp = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth * dpi / 96),
                (int)Math.Ceiling(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            bmp.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bmp));
            using (var s = File.Create(file)) png.Save(s);
        }
        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception("Widget hub test failed: " + message);
        }
    }
}

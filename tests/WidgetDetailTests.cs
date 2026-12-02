using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuotaDesk
{
    internal static class WidgetDetailTests
    {
        internal static void Run(string images)
        {
            CheckNetwork();
            var winter = new DateTime(2026, 1, 15, 2, 30, 0, DateTimeKind.Utc);
            var summer = new DateTime(2026, 7, 1, 2, 30, 0, DateTimeKind.Utc);
            var hub = new WidgetHubView(delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            var values = new Dictionary<string, WidgetReading> { { "clock", SystemWidgets.Clock(winter) },
                { "battery", SystemWidgets.Battery(1, 8, 72, uint.MaxValue, false) } };
            var ids = new[] { "clock", "battery" };
            hub.Update(ids, values); Layout(hub.Root, 530, 575);
            Click(FindButton(hub.Root, "查看世界时钟")); Layout(hub.Root, 530, 575);
            var view = Children<WorldClockView>(hub.Root).Single();
            var faces = Children<FrameworkElement>(view).Where(e => e.ToolTip is string && AutomationProperties.GetName(e).Contains("2026-")).ToList();
            Check(faces.Count == 6, "Six analogue clocks render by default");
            Check(NameAt(view, "伦敦").EndsWith("2026-01-15 02:30 +00:00") && NameAt(view, "纽约").EndsWith("2026-01-14 21:30 -05:00"),
                "Winter offsets and date change");
            values["clock"] = SystemWidgets.Clock(summer); hub.Update(ids, values); Layout(hub.Root, 530, 575);
            Check(NameAt(view, "伦敦").EndsWith("2026-07-01 03:30 +01:00") && NameAt(view, "纽约").EndsWith("2026-06-30 22:30 -04:00") &&
                NameAt(view, "北京").EndsWith("2026-07-01 10:30 +08:00") && NameAt(view, "东京").EndsWith("2026-07-01 11:30 +09:00") &&
                NameAt(view, "UTC").EndsWith("2026-07-01 02:30 +00:00"), "Six cities share the same UTC sample and observe summer time");
            var image = Draw(hub.Root);
            using (var file = File.Create(Path.Combine(images, "world-clocks.png")))
            {
                var encoder = new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(image)); encoder.Save(file);
            }
            Hands(Face(view, "伦敦"), 105, 180);
            Hands(Face(view, "纽约"), 315, 180);
            var fixedTime = new DateTimeOffset(2026, 1, 1, 3, 15, 30, TimeSpan.Zero);
            Check(Math.Abs(WorldClockView.HourAngle(fixedTime) - 97.75) < .0001 &&
                Math.Abs(WorldClockView.MinuteAngle(fixedTime) - 93) < .0001, "Minute and second progress are reflected in hand angles");
            Check(FindButton(view, "查看其他时区").IsEnabled, "Zone picker is accessible");
            var india = TimeZoneInfo.FindSystemTimeZoneById("India Standard Time");
            var nepal = TimeZoneInfo.FindSystemTimeZoneById("Nepal Standard Time");
            view.SelectZone(india); Layout(hub.Root, 530, 600); Draw(hub.Root);
            var lookup = Face(view, india.StandardName);
            Check(AutomationProperties.GetName(lookup).EndsWith("08:00 +05:30"), "Extra time zone uses an independent half-hour offset");
            Hands(lookup, 240, 0);
            view.SelectZone(nepal); Layout(hub.Root, 530, 600); Draw(hub.Root);
            Check(ReferenceEquals(lookup, Face(view, nepal.StandardName)) && AutomationProperties.GetName(lookup).EndsWith("08:15 +05:45") &&
                Children<FrameworkElement>(view).Count(e => AutomationProperties.GetName(e).Contains("2026-")) == 7,
                "Changing the optional zone reuses a single dial");
            Hands(lookup, 247.5, 90);
            Layout(hub.Root, 216, 260);
            var scroll = Children<ScrollViewer>(hub.Root).Single();
            Check(scroll.ScrollableHeight > 0 && scroll.ScrollableWidth == 0 && Face(view, "东京").TranslatePoint(new Point(), view).Y >
                Face(view, "北京").TranslatePoint(new Point(), view).Y, "Narrow clock layout wraps into rows using the dashboard scroll viewer");
            Click(FindButton(hub.Root, "收起详情")); Layout(hub.Root, 216, 260);
            Check(!Children<WorldClockView>(hub.Root).Any() && FindButton(hub.Root, "查看电池") != null, "Clock detail collapses in place");
            CheckCityOrder(india, nepal, winter, summer);
        }

        private static void CheckCityOrder(TimeZoneInfo india, TimeZoneInfo nepal, DateTime winter, DateTime summer)
        {
            const string scope = "clock/cities";
            var saved = new Dictionary<string, List<string>> {
                { scope, new List<string> { "utc", "lookup", "newyork", "local", "london", "tokyo", "beijing" } } };
            bool allowSave = true;
            var moves = new TileReorder();
            moves.Configure(saved, delegate(string key, List<string> value) {
                Check(key == scope, "Moving a city updates only the clock group");
                if (!allowSave) return false;
                saved[key] = value.ToList();
                return true;
            });
            var clock = new WorldClockView(moves);
            clock.Update(winter); Layout(clock, 520, 600);
            var frames = Children<WrapPanel>(clock).Single().Children;
            var ny = (Border)frames[1];
            Check((string)ny.Tag == "newyork" && (string)((Border)frames[0]).Tag == "utc" && frames.Count == 6,
                "Restored city order omits an unselected lookup dial");
            Check(TileReorder.MoveRelative(ny, -1) && ReferenceEquals(frames[0], ny) && saved[scope][1] == "lookup",
                "Moving a city keeps its dial and the saved slot for an absent lookup");
            clock.SelectZone(india); Layout(clock, 520, 600);
            var lookup = (Border)frames[1];
            Check((string)lookup.Tag == "lookup" && TileReorder.MoveRelative(lookup, 1), "The selected time zone moves in its own saved slot");
            var dial = Face(clock, india.StandardName);
            clock.SelectZone(nepal); clock.Update(summer); Layout(clock, 520, 600);
            Check(ReferenceEquals(frames[2], lookup) && ReferenceEquals(Face(clock, nepal.StandardName), dial) &&
                NameAt(clock, nepal.StandardName).EndsWith("08:15 +05:45") && frames.Count == 7,
                "Changing the lookup zone and refreshing the sample preserve the reordered dial");
            allowSave = false;
            Check(!TileReorder.MoveRelative(lookup, -1) && ReferenceEquals(frames[2], lookup) && saved[scope][2] == "lookup",
                "Failed persistence leaves the city order intact");
            var reopenedMoves = new TileReorder();
            reopenedMoves.Configure(saved, null);
            var reopened = new WorldClockView(reopenedMoves);
            reopened.SelectZone(india); Layout(reopened, 520, 600);
            var keys = Children<WrapPanel>(reopened).Single().Children.Cast<Border>().Select(frame => (string)frame.Tag);
            Check(keys.SequenceEqual(saved[scope]), "Reopening the clocks restores the saved order, including the lookup slot");
        }

        private static void CheckNetwork()
        {
            var a = new TestNic("A", NetworkInterfaceType.Ethernet, 1000000000);
            var b = new TestNic("B", NetworkInterfaceType.Wireless80211, 300000000);
            var nics = new NetworkInterface[] { a, b };
            var counts = new Dictionary<string, SystemWidgets.NetCount> {
                { a.Id, new SystemWidgets.NetCount(2048, 4096) }, { b.Id, new SystemWidgets.NetCount(1024, 2048) } };
            var network = new NetworkDetails();
            string warm = network.Describe(nics, counts, 100);
            Check(warm.Contains("接口A · 以太网") && warm.Contains("接口B · Wi-Fi") && warm.Contains("1000 Mbps") &&
                warm.Contains("300 Mbps") && warm.Contains("正在采样"), "Interface names, types, link speeds and first sample");
            counts[a.Id] = new SystemWidgets.NetCount(10240, 8192); counts[b.Id] = new SystemWidgets.NetCount(3072, 14336);
            string detail = network.Describe(nics, counts, 102);
            var blocks = detail.Trim().Split(new[] { "\n\n" }, StringSplitOptions.RemoveEmptyEntries);
            Check(blocks.Length == 2 && blocks[0].Contains("下行 4 KiB/s") && blocks[0].Contains("上行 2 KiB/s") &&
                blocks[1].Contains("下行 1 KiB/s") && blocks[1].Contains("上行 6 KiB/s") && blocks[0].Contains("累计接收 10 KiB"),
                "Each network interface reports its own receive/send rate and counters");
            counts.Remove(a.Id);
            Check(!network.Describe(nics, counts, 103).Contains("接口A"), "An unplugged interface disappears");
            counts[a.Id] = new SystemWidgets.NetCount(7, 9);
            Check(network.Describe(nics, counts, 105).Trim().Split(new[] { "\n\n" }, StringSplitOptions.None)[0].Contains("正在采样"),
                "Reappearing interfaces do not report a fabricated rate");
            Check(network.Describe(nics, counts, 170).Contains("正在采样"), "A long sampling gap requires a fresh baseline");
            network.Reset();
            Check(network.Describe(nics, counts, 171).Contains("正在采样") && NetworkDetails.Rate(1, 5, 10, 4, 1, true).Contains("正在采样"),
                "Disabling the group and rolled-back counters reset rates");
            var hub = new WidgetHubView(delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            hub.Update(new[] { "system" }, new Dictionary<string, WidgetReading> { { "system",
                SystemWidgets.SystemReading(new List<WidgetReading> { new WidgetReading { Id = "network", Summary = "↓ 5 KiB/s", Detail = detail } }) } });
            Layout(hub.Root, 550, 400); Click(FindButton(hub.Root, "展开网络详情")); Layout(hub.Root, 550, 400);
            Check(Children<TextBlock>(hub.Root).Any(t => t.Text == detail), "One network click exposes the individual interface blocks");
            Click(FindButton(hub.Root, "收起网络接口明细")); Layout(hub.Root, 550, 400);
            Check(!Children<TextBlock>(hub.Root).Any(t => t.Text == detail) && FindButton(hub.Root, "收起详情") != null,
                "Closing interface detail keeps the system part group open");
        }

        private sealed class TestNic : NetworkInterface
        {
            private readonly string id;
            private readonly NetworkInterfaceType type;
            private readonly long speed;
            internal TestNic(string id, NetworkInterfaceType type, long speed) { this.id = id; this.type = type; this.speed = speed; }
            public override string Id { get { return id; } }
            public override string Name { get { return "接口" + id; } }
            public override NetworkInterfaceType NetworkInterfaceType { get { return type; } }
            public override long Speed { get { return speed; } }
            public override IPInterfaceProperties GetIPProperties() { throw new NotSupportedException(); }
        }

        private static FrameworkElement Face(FrameworkElement root, string city)
        {
            return Children<FrameworkElement>(root).Single(e => AutomationProperties.GetName(e).StartsWith(city + " ", StringComparison.Ordinal));
        }
        private static string NameAt(FrameworkElement root, string city) { return AutomationProperties.GetName(Face(root, city)); }
        private static void Hands(FrameworkElement face, double hour, double minute)
        {
            var lines = VisualTreeHelper.GetDrawing(face).Children.OfType<GeometryDrawing>()
                .Where(d => d.Geometry is LineGeometry && d.Pen != null).ToArray();
            Tip((LineGeometry)lines.Single(d => Math.Abs(d.Pen.Thickness - 3) < .01).Geometry, hour, 17);
            Tip((LineGeometry)lines.Single(d => Math.Abs(d.Pen.Thickness - 2) < .01).Geometry, minute, 26);
        }
        private static void Tip(LineGeometry line, double degrees, double length)
        {
            double angle = (degrees - 90) * Math.PI / 180;
            var expected = new Point(36 + length * Math.Cos(angle), 36 + length * Math.Sin(angle));
            Check((line.EndPoint - expected).Length < .01, "Rendered clock hand points to the displayed city's sampled time");
        }
        private static RenderTargetBitmap Draw(FrameworkElement root)
        {
            var image = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
            image.Render(root); return image;
        }
        private static void Layout(FrameworkElement root, double width, double height)
        {
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
        }
        private static Button FindButton(FrameworkElement root, string name)
        {
            return Children<Button>(root).Single(b => AutomationProperties.GetName(b) == name);
        }
        private static void Click(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static IEnumerable<T> Children<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var next = VisualTreeHelper.GetChild(parent, i);
                if (next is T) yield return (T)next;
                foreach (var descendant in Children<T>(next)) yield return descendant;
            }
        }
        private static void Check(bool ok, string what) { if (!ok) throw new Exception("Widget detail test failed: " + what); }
    }
}

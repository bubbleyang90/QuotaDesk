using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaDesk
{
    internal sealed class WorldClockView : StackPanel
    {
        private sealed class City
        {
            public string Id, Name;
            public TimeZoneInfo Zone;
            public Dial Face;
            public Border Frame;
            public TextBlock Title, Time, Date;
        }
        private readonly List<City> cities = new List<City>();
        private readonly WrapPanel faces = new WrapPanel();
        private const string OrderScope = "clock/cities";
        private readonly TileReorder moves;
        private City lookup;
        private DateTime lastUtc;
        private static readonly CultureInfo Format = CultureInfo.InvariantCulture;

        public WorldClockView(TileReorder moves = null)
        {
            this.moves = moves;
            Margin = new Thickness(0, 3, 0, 1);
            Children.Add(faces);
            faces.SizeChanged += delegate {
                double width = faces.ActualWidth;
                if (width < 1) return;
                int columns = width >= 780 ? 6 : width >= 390 ? 3 : width >= 248 ? 2 : 1;
                faces.ItemWidth = Math.Floor(width / columns);
            };
            AddZone("local", "本地", TimeZoneInfo.Local); AddZone("beijing", "北京", Find("China Standard Time"));
            AddZone("tokyo", "东京", Find("Tokyo Standard Time")); AddZone("london", "伦敦", Find("GMT Standard Time"));
            AddZone("newyork", "纽约", Find("Eastern Standard Time")); AddZone("utc", "UTC", TimeZoneInfo.Utc);
            RestoreOrder();
            var choose = Ui.Button("查看其他时区 ⌄", "查看其他时区", delegate(object sender, RoutedEventArgs e) {
                var button = (Button)sender;
                var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
                var offsets = new SortedDictionary<TimeSpan, MenuItem>();
                foreach (var zone in TimeZoneInfo.GetSystemTimeZones())
                {
                    MenuItem group;
                    if (!offsets.TryGetValue(zone.BaseUtcOffset, out group))
                    {
                        var offset = zone.BaseUtcOffset;
                        group = new MenuItem { Header = "UTC" + (offset < TimeSpan.Zero ? "−" : "+") + offset.Duration().ToString(@"hh\:mm") };
                        offsets.Add(offset, group);
                    }
                    TimeZoneInfo choice = zone;
                    var select = new MenuItem { Header = choice.DisplayName };
                    select.Click += delegate { SelectZone(choice); };
                    group.Items.Add(select);
                }
                foreach (var group in offsets.Values) menu.Items.Add(group);
                menu.IsOpen = true;
            });
            choose.HorizontalAlignment = HorizontalAlignment.Left; Children.Add(choose);
        }

        internal void SelectZone(TimeZoneInfo zone)
        {
            if (lookup == null)
            {
                lookup = AddZone("lookup", zone.StandardName, zone);
                RestoreOrder();
            }
            else { lookup.Zone = zone; lookup.Name = zone.StandardName; lookup.Title.Text = lookup.Name; }
            lookup.Title.ToolTip = zone.DisplayName;
            Update(lastUtc == default(DateTime) ? DateTime.UtcNow : lastUtc);
            lookup.Face.BringIntoView();
        }

        private static TimeZoneInfo Find(string id)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { return null; }
            catch (InvalidTimeZoneException) { return null; }
        }

        private City AddZone(string id, string name, TimeZoneInfo zone)
        {
            var city = new City { Id = id, Name = name, Zone = zone, Face = new Dial { Width = 72, Height = 72, Margin = new Thickness(0, 5, 0, 3) },
                Title = Ui.Text(name, 13, Ui.Ink, true), Time = Ui.Text("", 15, Ui.Ink, true), Date = Ui.Text("", 10, Ui.Quiet, false) };
            cities.Add(city);
            var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            city.Title.MaxWidth = 116; city.Title.TextTrimming = TextTrimming.CharacterEllipsis;
            panel.Children.Add(city.Title); panel.Children.Add(city.Face);
            panel.Children.Add(city.Time); panel.Children.Add(city.Date);
            foreach (FrameworkElement element in panel.Children) element.HorizontalAlignment = HorizontalAlignment.Center;
            var frame = new Border { Tag = id, MinWidth = 104, Child = panel, CornerRadius = new CornerRadius(8),
                Padding = new Thickness(3, 7, 3, 7), Margin = new Thickness(0, 0, 6, 6),
                Background = Palette.Brush("Canvas"), BorderBrush = Ui.Line, BorderThickness = new Thickness(1) };
            city.Frame = frame; faces.Children.Add(frame);
            string label = id == "lookup" ? "查询时区时钟" : name + "时钟";
            AutomationProperties.SetName(frame, label);
            if (moves != null) moves.Attach(frame, frame, () => OrderScope, id, VisibleOrder, ApplyOrder, label);
            return city;
        }

        private List<string> VisibleOrder()
        {
            return faces.Children.Cast<Border>().Select(frame => (string)frame.Tag).ToList();
        }

        private void RestoreOrder()
        {
            if (moves != null) ApplyOrder(moves.Ordered(OrderScope, cities.Select(city => city.Id)));
        }

        private void ApplyOrder(List<string> order)
        {
            int index = 0;
            foreach (string id in order)
            {
                City city = cities.Find(item => item.Id == id);
                if (city != null) WidgetHubView.Place(faces, city.Frame, index++);
            }
        }

        public void Update(DateTime utc)
        {
            lastUtc = utc.ToUniversalTime();
            var instant = new DateTimeOffset(lastUtc);
            DateTime today = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Local).Date;
            foreach (var city in cities)
            {
                if (city.Zone == null) { city.Face.Visibility = Visibility.Hidden; city.Time.Text = "时区不可用"; continue; }
                var time = TimeZoneInfo.ConvertTime(instant, city.Zone);
                city.Face.SetTime(time);
                city.Time.Text = time.ToString("HH:mm", Format);
                int days = (time.Date - today).Days;
                string day = days == 0 ? "今天" : days == -1 ? "昨天" : days == 1 ? "明天" : time.ToString("MM-dd", Format);
                city.Date.Text = day + " · UTC" + time.ToString("zzz", Format);
                string label = city.Name + " " + time.ToString("yyyy-MM-dd HH:mm zzz", Format);
                city.Face.ToolTip = label; AutomationProperties.SetName(city.Face, label);
            }
        }

        internal static double HourAngle(DateTimeOffset time) { return (time.Hour % 12 + time.Minute / 60d + time.Second / 3600d) * 30; }
        internal static double MinuteAngle(DateTimeOffset time) { return (time.Minute + time.Second / 60d) * 6; }

        private sealed class Dial : FrameworkElement
        {
            private DateTimeOffset time;
            internal void SetTime(DateTimeOffset value)
            {
                if (value.EqualsExact(time)) return;
                time = value; InvalidateVisual();
            }
            private static Point Tip(double degrees, double radius)
            {
                double radians = (degrees - 90) * Math.PI / 180;
                return new Point(36 + Math.Cos(radians) * radius, 36 + Math.Sin(radians) * radius);
            }
            protected override void OnRender(DrawingContext dc)
            {
                var center = new Point(36, 36);
                var tick = new Pen(Ui.Quiet, 1);
                dc.DrawEllipse(Palette.Brush("Raised"), new Pen(Ui.Line, 1), center, 34, 34);
                for (int i = 0; i < 60; i++)
                {
                    bool hour = i % 5 == 0;
                    if (hour || i % 2 == 0) dc.DrawLine(tick, Tip(i * 6, hour ? 27 : 30.5), Tip(i * 6, 32));
                }
                var hand = new Pen(Ui.Ink, 3) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                var minute = new Pen(Ui.Accent, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
                dc.DrawLine(hand, center, Tip(HourAngle(time), 17));
                dc.DrawLine(minute, center, Tip(MinuteAngle(time), 26));
                dc.DrawEllipse(Ui.Accent, null, center, 2.8, 2.8);
            }
        }
    }
}

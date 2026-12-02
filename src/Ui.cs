using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Markup;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class Ui
    {
        internal static Brush Ink { get { return Palette.Brush("Ink"); } }
        internal static Brush Quiet { get { return Palette.Brush("Secondary"); } }
        internal static Brush Accent { get { return Palette.Brush("Accent"); } }
        internal static Brush Meter { get { return Palette.Brush("Meter"); } }
        internal static Brush TabFill { get { return Palette.Brush("TabFill"); } }
        internal static Brush Track { get { return Palette.Brush("Track"); } }
        internal static Brush Surface { get { return Palette.Brush("Surface"); } }
        internal static Brush Line { get { return Palette.Brush("Line"); } }
        internal static Brush Warning { get { return Palette.Brush("Warning"); } }

        internal static Brush Paint(string hex)
        {
            var result = (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
            result.Freeze();
            return result;
        }

        internal static object LoadXaml(string name)
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return XamlReader.Load(stream);
        }

        internal static TextBlock Text(string value, double size, Brush color, bool bold)
        {
            return new TextBlock { Text = value, FontSize = size, Foreground = color, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        }

        internal static Button Button(string label, string accessible, RoutedEventHandler click)
        {
            var btn = new Button { Content = label, ToolTip = accessible };
            AutomationProperties.SetName(btn, accessible);
            btn.Click += click;
            return btn;
        }

        internal static Border Badge(Provider p)
        {
            var symbol = Text(p == null ? "?" : p.Mark, 15, Ink, true);
            symbol.FontFamily = new FontFamily("Segoe UI");
            symbol.HorizontalAlignment = HorizontalAlignment.Center;
            return new Border { Background = Palette.Brush(p == null ? "BadgeSlate" : p.BadgeRole), Width = 34, Height = 34,
                CornerRadius = new CornerRadius(10), Child = symbol, VerticalAlignment = VerticalAlignment.Center };
        }

        internal static string Number(decimal value, bool money)
        {
            decimal abs = Math.Abs(value);
            string format = money ? "#,0.00####" : "#,0.####";
            if (abs != 0 && abs < 0.0001m) format = "0.############################";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        internal static Border Card(Account account, Provider p, bool pending, string error, Action<Button> options, bool expanded, Action toggle)
        {
            var stack = new StackPanel();
            var head = new DockPanel();
            var menu = Button("\uE712", "管理 " + account.Name, delegate(object sender, RoutedEventArgs e) { options((Button)sender); });
            menu.FontFamily = new FontFamily("Segoe MDL2 Assets");
            menu.Width = 30; menu.Height = 30; menu.FontSize = 15; menu.Padding = new Thickness(0);
            menu.VerticalAlignment = VerticalAlignment.Center; menu.Foreground = Quiet;
            DockPanel.SetDock(menu, Dock.Right); head.Children.Add(menu);
            var badge = Badge(p); badge.Margin = new Thickness(0, 0, 10, 0);
            DockPanel.SetDock(badge, Dock.Left); head.Children.Add(badge);
            var meta = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = Text(account.Name, 16, Ink, true);
            title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis; title.ToolTip = account.Name;
            meta.Children.Add(title);
            var snapshot = account.Last;
            string subtitle = p == null ? "未知数据源" : p.Manual ? "手动记录" : p.Id == "codex" ? "本机 Codex" : "自动查询";
            if (p != null && account.Name != p.Name) subtitle = p.Name + " · " + subtitle;
            string fullSource = subtitle;
            if (snapshot != null)
            {
                DateTime local = snapshot.FetchedUtc.ToLocalTime();
                subtitle += " · " + (local.Date == DateTime.Today ? "今天 " + local.ToString("HH:mm") : local.ToString("MM-dd HH:mm"));
                fullSource += " · " + (p != null && p.Manual ? "记录于 " : "读取于 ") + local.ToString("yyyy-MM-dd HH:mm");
            }
            var source = Text(subtitle, 11.5, Quiet, false);
            source.TextTrimming = TextTrimming.CharacterEllipsis; source.TextWrapping = TextWrapping.NoWrap; source.ToolTip = fullSource;
            meta.Children.Add(source); head.Children.Add(meta);
            stack.Children.Add(head);

            if (snapshot != null && snapshot.Metrics != null && snapshot.Metrics.Count > 0)
            {
                stack.Children.Add(new Border { Height = 1, Background = Track, Margin = new Thickness(0, 11, 0, 0) });
                foreach (var metric in snapshot.Metrics.Take(expanded ? int.MaxValue : 3))
                    if (metric != null) stack.Children.Add(MetricRow(metric, p != null && p.Manual));
                if (snapshot.Metrics.Count > 3)
                {
                    string caption = expanded ? "收起明细" : "展开其余 " + (snapshot.Metrics.Count - 3) + " 项";
                    var more = Button(caption, caption, delegate { toggle(); });
                    more.HorizontalAlignment = HorizontalAlignment.Left; more.Foreground = Accent;
                    more.Padding = new Thickness(3, 3, 3, 3); more.Margin = new Thickness(0, 7, 0, 0);
                    stack.Children.Add(more);
                }
            }

            string state = pending ? "正在查询…" : error != null ? "刷新失败 · " + error :
                snapshot == null ? "等待首次查询" : "";
            if (state.Length > 0)
            {
                var status = Text(state, 12, error == null ? Quiet : Warning, false);
                status.Margin = new Thickness(0, 10, 0, 0);
                stack.Children.Add(status);
            }
            return new Border { Child = stack, CornerRadius = new CornerRadius(12), Background = Surface, BorderBrush = Line,
                BorderThickness = new Thickness(1), Padding = new Thickness(15, 12, 15, 13), Margin = new Thickness(0, 0, 0, 10) };
        }

        private static FrameworkElement MetricRow(Metric m, bool manual)
        {
            var row = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
            var top = new Grid();
            bool money = m.Unit == "USD" || m.Unit == "CNY";
            bool raw = m.Unit == "原始单位";
            string number = raw ? m.Value.ToString("0.############################", CultureInfo.InvariantCulture) : Number(m.Value, money);
            string unit = raw ? "" : m.Unit ?? "";
            bool stacked = number.Length + unit.Length > 17;
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            if (stacked)
            {
                top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                top.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            else top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = Text(m.Label, 13, Quiet, false);
            label.Margin = new Thickness(0, 0, 8, 0); top.Children.Add(label);
            bool exhausted = m.Value <= 0 && !(m.Label ?? "").Contains("已用");
            var value = Text("", stacked ? 18 : money || raw ? 25 : 21, exhausted ? Warning : Ink, true);
            value.Inlines.Add(new Run(number));
            if (unit.Length > 0)
                value.Inlines.Add(new Run((unit == "%" ? "" : "\u00a0") + unit)
                    { FontSize = 12, FontWeight = FontWeights.Medium, Foreground = exhausted ? Warning : Quiet });
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            value.ToolTip = (m.Label + " · " + number + " " + unit).TrimEnd();
            if (stacked) Grid.SetRow(value, 1);
            else { Grid.SetColumn(value, 1); value.TextAlignment = TextAlignment.Right; }
            top.Children.Add(value);
            row.Children.Add(top);
            if (m.Limit.HasValue && m.Limit.Value > 0)
            {
                double pct = Math.Max(0, Math.Min(1, (double)m.Value / (double)m.Limit.Value));
                var track = new Grid { Height = 5, Margin = new Thickness(0, 5, 0, 1),
                    ToolTip = number + " / " + Number(m.Limit.Value, money) + " " + unit };
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(pct, GridUnitType.Star) });
                track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - pct, GridUnitType.Star) });
                var bg = new Border { Background = Track, CornerRadius = new CornerRadius(2.5) };
                Grid.SetColumnSpan(bg, 2); track.Children.Add(bg);
                track.Children.Add(new Border { Background = pct <= 0.1 ? Warning : Meter, CornerRadius = new CornerRadius(2.5) });
                row.Children.Add(track);
            }
            string extra = m.Limit.HasValue && !(m.Unit == "%" && m.Limit == 100m) ?
                "总额 " + Number(m.Limit.Value, money) + " " + m.Unit : "";
            if (m.ResetUtc.HasValue)
            {
                DateTime local = m.ResetUtc.Value.ToLocalTime();
                string reset = local.ToString("MM-dd HH:mm") + " 重置";
                if (local <= DateTime.Now) reset += manual ? " · 请核对" : " · 待读取新窗口";
                extra += (extra.Length > 0 ? "  ·  " : "") + reset;
            }
            if (extra.Length > 0)
            {
                var detail = Text(extra, 11.5, Quiet, false); detail.Margin = new Thickness(0, 3, 0, 0); row.Children.Add(detail);
            }
            return row;
        }
    }
}

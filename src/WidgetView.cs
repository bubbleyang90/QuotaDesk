using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class WidgetView
    {
        internal sealed class LayoutState
        {
            internal bool ErrorsExpanded;
        }

        // Measure the viewport, independently of scrollbar visibility or the size of the content.
        private sealed class ResponsiveBody : Decorator
        {
            internal Action<int> ChangeColumns;
            private int columns;

            protected override Size MeasureOverride(Size available)
            {
                int next = available.Width >= TileLayout.TwoColumnWidth ? 2 : 1;
                if (next != columns)
                {
                    columns = next;
                    ChangeColumns(columns);
                }
                return base.MeasureOverride(available);
            }
        }

        internal static FrameworkElement Build(Preferences prefs, Func<Account, bool> pending,
            Func<Account, string> error, Action<Account> openAccount, Action add, Action expand,
            Action refresh, Action pin, Action hide, Action drag, Action changePalette, Action home = null, LayoutState layout = null,
            Action fitHeight = null, Action<string, bool> setFull = null)
        {
            var grid = new Grid { Background = Ui.Surface, ClipToBounds = true, UseLayoutRounding = true };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.Children.Add(Header(prefs.Topmost, pin, hide, drag, changePalette, home));

            var accounts = prefs.Accounts.Select(a => new Reading(a, pending(a), error(a), prefs, setFull)).ToList();
            var state = layout ?? new LayoutState();
            var scroll = new ScrollViewer {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            var responsive = new ResponsiveBody { Child = scroll };
            var fit = Command("适应内容", "按内容调整窗口高度", fitHeight ?? delegate { });
            fit.Visibility = Visibility.Collapsed;
            responsive.ChangeColumns = delegate(int columns)
            {
                scroll.Background = columns == 1 ? Ui.Surface : Palette.Brush("Canvas");
                fit.Visibility = columns > 1 && fitHeight != null ? Visibility.Visible : Visibility.Collapsed;
                if (accounts.Count == 0) scroll.Content = Empty(add);
                else if (columns > 1) scroll.Content = WideAccounts(accounts, columns, state, openAccount);
                else
                {
                    var list = new StackPanel();
                    foreach (var reading in accounts) list.Children.Add(AccountRow(reading, openAccount));
                    scroll.Content = list;
                }
            };
            Grid.SetRow(responsive, 1); grid.Children.Add(responsive);

            var footer = new DockPanel { Margin = new Thickness(7, 2, 7, 2) };
            var manage = Command("账户面板 ↗", "打开完整账户面板", expand);
            DockPanel.SetDock(manage, Dock.Left); footer.Children.Add(manage);
            var sizeGrip = new System.Windows.Shapes.Path {
                Data = Geometry.Parse("M 1,9 L 9,1 M 5,9 L 9,5"), Stroke = Ui.Quiet, StrokeThickness = 1,
                Width = 10, Height = 10, Margin = new Thickness(3, 0, 0, 2), Opacity = 0.7,
                VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false
            };
            DockPanel.SetDock(sizeGrip, Dock.Right); footer.Children.Add(sizeGrip);
            var reload = Command("↻ 刷新", "刷新自动查询的账户", refresh);
            reload.IsEnabled = prefs.Accounts.Any(a => Catalog.Find(a.Provider) != null && !Catalog.Find(a.Provider).Manual && !pending(a));
            DockPanel.SetDock(reload, Dock.Right); footer.Children.Add(reload);
            DockPanel.SetDock(fit, Dock.Right); footer.Children.Add(fit);
            var cadence = Line(prefs.IntervalMinutes == 0 ? "定时已关闭" : "每 " + prefs.IntervalMinutes + " 分钟", 10.5, Ui.Quiet, false);
            cadence.HorizontalAlignment = HorizontalAlignment.Center;
            footer.Children.Add(cadence);
            var bottom = new Border { Background = Palette.Brush("Canvas"), BorderBrush = Ui.Line,
                BorderThickness = new Thickness(0, 1, 0, 0), Height = 34, Child = footer };
            Grid.SetRow(bottom, 2); grid.Children.Add(bottom);
            return new Border { Child = grid, BorderBrush = Palette.Brush("Frame"), BorderThickness = new Thickness(1),
                SnapsToDevicePixels = true };
        }

        private static FrameworkElement Empty(Action add)
        {
            var empty = new StackPanel { Margin = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Center };
            empty.Children.Add(Line("还没有账户", 12, Ui.Quiet, false));
            var setup = Command("＋ 添加账户", "添加第一个账户", add);
            setup.Background = Palette.Brush("Primary"); setup.Foreground = Palette.Brush("OnPrimary");
            setup.Margin = new Thickness(0, 4, 0, 0);
            empty.Children.Add(setup);
            return empty;
        }

        private static Border Header(bool pinned, Action pin, Action hide, Action drag, Action changePalette, Action home)
        {
            var head = new DockPanel { Margin = new Thickness(10, 4, 5, 4) };
            var toTray = Command("\uE921", "收起到系统托盘", hide);
            toTray.FontFamily = new FontFamily("Segoe MDL2 Assets");
            toTray.MinWidth = 29;
            DockPanel.SetDock(toTray, Dock.Right); head.Children.Add(toTray);
            var pinButton = Command(pinned ? "已置顶" : "置顶", pinned ? "取消窗口置顶" : "让窗口保持置顶", pin);
            pinButton.Background = pinned ? Ui.TabFill : Brushes.Transparent;
            DockPanel.SetDock(pinButton, Dock.Right); head.Children.Add(pinButton);
            string nextPalette = Palette.IsDark ? Palette.LightName : Palette.DarkName;
            var appearance = Command("\uE790", "切换到" + nextPalette, changePalette);
            appearance.FontFamily = new FontFamily("Segoe MDL2 Assets");
            appearance.Foreground = Ui.Accent; appearance.FontSize = 14; appearance.MinWidth = 28;
            DockPanel.SetDock(appearance, Dock.Right); head.Children.Add(appearance);

            // Only this area owns the drag gesture; adjacent buttons retain their ordinary clicks.
            var grip = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.SizeAll, ToolTip = "拖动小窗" };
            var bars = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 5) };
            foreach (int height in new[] { 5, 9, 13 })
                bars.Children.Add(new Border { Width = 2.5, Height = height, Background = Palette.Brush("OnMark"),
                    CornerRadius = new CornerRadius(1), Margin = new Thickness(1), VerticalAlignment = VerticalAlignment.Bottom });
            var mark = new Border { Width = 25, Height = 25, Background = Palette.Brush("Mark"), CornerRadius = new CornerRadius(6),
                Child = bars, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            if (home == null) { DockPanel.SetDock(mark, Dock.Left); grip.Children.Add(mark); }
            else
            {
                var back = Command("‹", "返回组件看板", home);
                back.FontSize = 18; back.Foreground = Ui.Accent; back.MinWidth = 27;
                DockPanel.SetDock(back, Dock.Left); head.Children.Add(back);
            }
            grip.Children.Add(Line(home == null ? "额度台" : "AI 额度", 17, Ui.Ink, true));
            grip.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                e.Handled = true;
                drag();
            };
            head.Children.Add(grip);
            return new Border { Height = 41, Background = Palette.Brush("Header"), BorderBrush = Ui.Line,
                BorderThickness = new Thickness(0, 0, 0, 1), Child = head };
        }

        private sealed class Reading
        {
            internal readonly Account Account;
            internal readonly Provider Provider;
            internal readonly List<Metric> Metrics;
            internal readonly Metric Primary;
            internal readonly string Name, State, Error, Help;
            internal readonly bool Full;
            private readonly Action<string, bool> setFull;

            internal Reading(Account account, bool pending, string error, Preferences prefs, Action<string, bool> setFull)
            {
                Account = account; Provider = Catalog.Find(account.Provider); Error = error;
                if (!string.IsNullOrWhiteSpace(account.Id))
                {
                    Full = TileLayout.AccountFull(prefs, account.Id);
                    this.setFull = setFull;
                }
                var snapshot = account.Last;
                Metrics = snapshot == null || snapshot.Metrics == null ? new List<Metric>() : snapshot.Metrics.Where(m => m != null).ToList();
                // A zero-valued wallet can precede a funded wallet in a multi-currency response.
                Primary = (account.Provider == "deepseek" ? Metrics.FirstOrDefault(m => m.Value > 0) : null) ?? Metrics.FirstOrDefault();
                bool manual = Provider != null && Provider.Manual;
                State = Status(snapshot, manual, pending, error, Primary, prefs.IntervalMinutes);
                Name = string.IsNullOrWhiteSpace(account.Name) ? (Provider == null ? "账户" : Provider.Name) : account.Name;
                var details = new List<string> { Name, (Provider == null || Provider.Name == Name ? "" : Provider.Name + " · ") + State };
                if (snapshot != null) details.Add((manual ? "记录于 " : "上次成功读取 ") + snapshot.FetchedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss"));
                if (!string.IsNullOrWhiteSpace(error)) details.Add(error);
                foreach (var metric in Metrics)
                {
                    string line = metric.Label + "  " + Amount(metric);
                    if (metric.Limit.HasValue && !(metric.Unit == "%" && metric.Limit == 100))
                        line += " / " + metric.Limit.Value.ToString("G", CultureInfo.InvariantCulture) + " " + metric.Unit;
                    if (metric.ResetUtc.HasValue) line += "  ·  " + metric.ResetUtc.Value.ToLocalTime().ToString("MM-dd HH:mm") + " 重置";
                    details.Add(line);
                }
                Help = string.Join("\n", details);
            }
            internal Button Button(Action<Account> open)
            {
                var button = Ui.Button("", "查看 " + Name + " 的额度明细", delegate { open(Account); });
                button.ToolTip = Help;
                AutomationProperties.SetHelpText(button, Help);
                button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                button.ContextMenu = WidthMenu();
                return button;
            }

            private ContextMenu WidthMenu()
            {
                if (setFull == null) return null;
                var menu = new ContextMenu();
                foreach (bool full in new[] { true, false })
                {
                    bool choice = full;
                    var item = new MenuItem { Header = choice ? "独占一行" : "半行并排", IsCheckable = true, IsChecked = choice == Full };
                    item.Click += delegate
                    {
                        if (choice != Full) setFull(Account.Id, choice);
                        else item.IsChecked = true;
                    };
                    menu.Items.Add(item);
                }
                return menu;
            }

            internal Button WidthButton()
            {
                var menu = WidthMenu();
                if (menu == null) return null;
                string help = "调整 " + Name + " 的卡片布局";
                var button = Ui.Button("布局 ⌄", help, delegate(object sender, RoutedEventArgs e)
                {
                    menu.PlacementTarget = (Button)sender; menu.Placement = PlacementMode.Bottom;
                    menu.IsOpen = true;
                });
                button.ContextMenu = menu; button.FontSize = 11; button.Foreground = Ui.Quiet;
                button.Padding = new Thickness(6, 2, 6, 2); button.Background = Palette.Brush("Raised");
                button.ToolTip = help + " · 当前" + (Full ? "独占一行" : "半行并排");
                AutomationProperties.SetHelpText(button, (string)button.ToolTip);
                return button;
            }
        }

        private static Border AccountRow(Reading data, Action<Account> openAccount)
        {
            var provider = data.Provider;
            var primary = data.Primary;
            var metrics = data.Metrics;
            var row = data.Button(openAccount);
            row.Padding = new Thickness(7, 1, 7, 1);
            row.Margin = new Thickness(2, 0, 2, 0);
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var detailColumn = new ColumnDefinition { Width = new GridLength(0) };
            grid.ColumnDefinitions.Add(detailColumn);
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var badge = Ui.Badge(provider);
            badge.Width = 25; badge.Height = 25; badge.CornerRadius = new CornerRadius(6);
            ((TextBlock)badge.Child).FontSize = 11;
            badge.Margin = new Thickness(0, 0, 7, 0);
            grid.Children.Add(badge);
            var identity = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
            identity.Children.Add(Line(data.Name, 13, Ui.Ink, true));
            identity.Children.Add(Line(data.State, 10.5, string.IsNullOrWhiteSpace(data.Error) ? Ui.Quiet : Ui.Warning, false));
            Grid.SetColumn(identity, 1); grid.Children.Add(identity);
            var reading = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var number = Line(primary == null ? "—" : Amount(primary), 16, primary == null ? Ui.Quiet : Ui.Ink, true);
            number.TextAlignment = TextAlignment.Right;
            reading.Children.Add(number);
            string caption = primary == null ? "尚无读数" : primary.Label;
            var label = Line(caption, 10.5, Ui.Quiet, false);
            label.TextAlignment = TextAlignment.Right;
            TextBlock more = null;
            StackPanel secondReading = null;
            if (metrics.Count > 1)
            {
                var detailLine = new DockPanel();
                more = Line(" +" + (metrics.Count - 1), 10.5, Ui.Accent, true);
                DockPanel.SetDock(more, Dock.Right); detailLine.Children.Add(more);
                detailLine.Children.Add(label); reading.Children.Add(detailLine);
                var second = ReferenceEquals(metrics[0], primary) ? metrics[1] : metrics[0];
                secondReading = new StackPanel { VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(6, 0, 8, 0), Visibility = Visibility.Collapsed };
                var secondAmount = Line(Amount(second), 13, Ui.Ink, false);
                secondAmount.TextAlignment = TextAlignment.Right;
                var secondLabel = Line(second.Label, 10.5, Ui.Quiet, false);
                secondLabel.TextAlignment = TextAlignment.Right;
                secondReading.Children.Add(secondAmount); secondReading.Children.Add(secondLabel);
                Grid.SetColumn(secondReading, 2); grid.Children.Add(secondReading);
            }
            else reading.Children.Add(label);
            if (primary != null && primary.Limit > 0)
            {
                var track = Rail(primary, 2);
                track.Width = 64; track.HorizontalAlignment = HorizontalAlignment.Right; track.Margin = new Thickness(0, 1, 0, 0);
                reading.Children.Add(track);
            }
            Grid.SetColumn(reading, 3); grid.Children.Add(reading);
            grid.SizeChanged += delegate(object sender, SizeChangedEventArgs e)
            {
                if (!e.WidthChanged) return;
                // Give narrow windows room for the actual account name and balance.
                badge.Visibility = e.NewSize.Width < 250 ? Visibility.Collapsed : Visibility.Visible;
                if (secondReading != null)
                {
                    bool show = e.NewSize.Width >= 500;
                    secondReading.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                    detailColumn.Width = show ? new GridLength(0.8, GridUnitType.Star) : new GridLength(0);
                    int hidden = metrics.Count - (show ? 2 : 1);
                    more.Text = hidden > 0 ? " +" + hidden : "";
                }
            };
            row.Content = grid;
            return new Border { Height = 48, BorderBrush = Ui.Line, BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
        }

        private static FrameworkElement WideAccounts(List<Reading> accounts, int columns, LayoutState state, Action<Account> open)
        {
            var page = new StackPanel { Margin = new Thickness(14, 12, 14, 12) };
            var available = accounts.Where(a => a.Primary != null).ToList();
            var pending = accounts.Where(a => a.Primary == null && string.IsNullOrWhiteSpace(a.Error)).ToList();
            var failed = accounts.Where(a => a.Primary == null && !string.IsNullOrWhiteSpace(a.Error)).ToList();
            page.Children.Add(Section("账户读数", available.Count + " / " + accounts.Count + " 个账户有读数"));
            var tiled = available.Concat(pending).ToList();
            if (tiled.Count > 0)
            {
                var cards = new Grid { Margin = new Thickness(-4, 0, -4, 0) };
                for (int i = 0; i < columns; i++) cards.ColumnDefinitions.Add(new ColumnDefinition());
                var slots = TileLayout.Place(tiled.Count, true, i => tiled[i].Full);
                for (int i = 0; i < tiled.Count; i++)
                {
                    var slot = slots[i];
                    if (cards.RowDefinitions.Count <= slot.Row) cards.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var card = AccountCard(tiled[i], open);
                    Grid.SetColumn(card, slot.Column); Grid.SetRow(card, slot.Row); Grid.SetColumnSpan(card, slot.Span);
                    cards.Children.Add(card);
                }
                page.Children.Add(cards);
            }
            if (failed.Count > 0)
            {
                var group = new StackPanel();
                var content = new StackPanel();
                var trigger = Ui.Button("", "", delegate { });
                string title = "需检查的账户 (" + failed.Count + ")";
                var header = new DockPanel();
                var arrow = Line("", 13, Ui.Quiet, true);
                arrow.FontFamily = new FontFamily("Segoe MDL2 Assets");
                DockPanel.SetDock(arrow, Dock.Right); header.Children.Add(arrow);
                var glyph = Line("\uE7BA", 15, Ui.Warning, false);
                glyph.FontFamily = new FontFamily("Segoe MDL2 Assets"); glyph.Margin = new Thickness(0, 0, 9, 0);
                DockPanel.SetDock(glyph, Dock.Left); header.Children.Add(glyph);
                header.Children.Add(Line(title, 12.5, Ui.Ink, true));
                trigger.Content = header; trigger.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                trigger.Padding = new Thickness(10, 6, 10, 6);
                Action setExpanded = delegate
                {
                    content.Visibility = state.ErrorsExpanded ? Visibility.Visible : Visibility.Collapsed;
                    arrow.Text = state.ErrorsExpanded ? "\uE70E" : "\uE70D";
                    string action = (state.ErrorsExpanded ? "收起" : "展开") + title;
                    AutomationProperties.SetName(trigger, action); trigger.ToolTip = action;
                };
                trigger.Click += delegate { state.ErrorsExpanded = !state.ErrorsExpanded; setExpanded(); };
                foreach (var account in failed) content.Children.Add(Notice(account, open));
                setExpanded(); group.Children.Add(trigger); group.Children.Add(content);
                page.Children.Add(new Border { Background = Ui.Surface, BorderBrush = Ui.Line, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 4, 0, 0), Child = group });
            }
            var now = DateTime.UtcNow;
            var resets = available.SelectMany(a => a.Metrics.Where(m => m.ResetUtc > now)
                .Select(m => new { Account = a, Metric = m })).OrderBy(item => item.Metric.ResetUtc).Take(3).ToList();
            if (resets.Count > 0)
            {
                var timeline = new StackPanel { Margin = new Thickness(0, 15, 0, 0) };
                timeline.Children.Add(Section("即将重置", "本地时间"));
                foreach (var entry in resets)
                {
                    var account = entry.Account;
                    var metric = entry.Metric;
                    var local = metric.ResetUtc.Value.ToLocalTime();
                    string when = (local.Date == DateTime.Today ? "今天" : local.Date == DateTime.Today.AddDays(1) ? "明天" : local.ToString("MM-dd"))
                        + "  " + local.ToString("HH:mm");
                    var item = Ui.Button("", "查看 " + account.Name + " 的重置窗口 " + metric.Label, delegate { open(account.Account); });
                    item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                    item.Padding = new Thickness(3, 4, 6, 4);
                    var line = new DockPanel();
                    var time = Line(when, 12, Ui.Accent, true); time.MinWidth = 89;
                    DockPanel.SetDock(time, Dock.Left); line.Children.Add(time);
                    var amount = Line(Amount(metric), 12, Ui.Ink, true);
                    DockPanel.SetDock(amount, Dock.Right); line.Children.Add(amount);
                    var label = Line(account.Name + " · " + metric.Label, 12, Ui.Quiet, false);
                    label.Margin = new Thickness(3, 0, 8, 0); line.Children.Add(label);
                    item.Content = line; timeline.Children.Add(item);
                }
                page.Children.Add(timeline);
            }
            return page;
        }

        private static FrameworkElement Section(string title, string note)
        {
            var header = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            var detail = Line(note, 11.5, Ui.Quiet, false);
            DockPanel.SetDock(detail, Dock.Right); header.Children.Add(detail);
            header.Children.Add(Line(title, 14.5, Ui.Ink, true));
            return header;
        }

        private static FrameworkElement Notice(Reading account, Action<Account> open)
        {
            var button = account.Button(open);
            button.Padding = new Thickness(9, 5, 9, 5);
            var row = new DockPanel();
            var badge = Ui.Badge(account.Provider); badge.Width = 27; badge.Height = 27;
            badge.Margin = new Thickness(0, 0, 9, 0);
            DockPanel.SetDock(badge, Dock.Left); row.Children.Add(badge);
            var detail = new StackPanel();
            detail.Children.Add(Line(account.Name, 12.5, Ui.Ink, true));
            detail.Children.Add(Line(string.IsNullOrWhiteSpace(account.Error) ? account.State : account.State + " · " + account.Error,
                11, string.IsNullOrWhiteSpace(account.Error) ? Ui.Quiet : Ui.Warning, false));
            row.Children.Add(detail);
            button.Content = row;
            var width = account.WidthButton();
            if (width == null) return button;
            var tools = new DockPanel();
            width.VerticalAlignment = VerticalAlignment.Center; width.Margin = new Thickness(3, 0, 10, 0);
            DockPanel.SetDock(width, Dock.Right); tools.Children.Add(width); tools.Children.Add(button);
            return tools;
        }

        private static FrameworkElement AccountCard(Reading account, Action<Account> open)
        {
            var button = account.Button(open);
            button.Background = Ui.Surface; button.BorderBrush = Ui.Line;
            button.BorderThickness = new Thickness(1); button.Padding = new Thickness(13, 12, 13, 12);
            button.VerticalContentAlignment = VerticalAlignment.Top;
            var tile = new Grid { Margin = new Thickness(4, 0, 4, 7) };
            tile.Children.Add(button);
            var content = new StackPanel();
            var header = new DockPanel();
            var width = account.WidthButton();
            if (width != null)
            {
                header.Margin = new Thickness(0, 0, 49, 0);
                width.VerticalAlignment = VerticalAlignment.Top; width.HorizontalAlignment = HorizontalAlignment.Right;
                width.Margin = new Thickness(0, 13, 11, 0); tile.Children.Add(width);
            }
            var badge = Ui.Badge(account.Provider);
            badge.Margin = new Thickness(0, 0, 8, 0); badge.Width = 30; badge.Height = 30;
            DockPanel.SetDock(badge, Dock.Left); header.Children.Add(badge);
            var identity = new StackPanel();
            identity.Children.Add(Line(account.Name, 14, Ui.Ink, true));
            identity.Children.Add(Line(account.State, 10.5, string.IsNullOrWhiteSpace(account.Error) ? Ui.Quiet : Ui.Warning, false));
            header.Children.Add(identity); content.Children.Add(header);

            var primary = account.Primary;
            var label = Line(primary == null ? "尚无读数" : primary.Label, 12, Ui.Quiet, false);
            label.Margin = new Thickness(0, 13, 0, 0); content.Children.Add(label);
            var amount = Line(primary == null ? "—" : Amount(primary), 28, primary == null ? Ui.Quiet : Ui.Ink, true);
            content.Children.Add(amount);
            button.Content = content;
            if (primary == null) return tile;
            if (primary.Limit > 0)
            {
                var rail = Rail(primary, 4); rail.Margin = new Thickness(0, 5, 0, 1); content.Children.Add(rail);
                if (primary.Unit != "%" || primary.Limit != 100)
                {
                    var maximum = Line("额度上限 " + Ui.Number(primary.Limit.Value, false) + " " + primary.Unit, 10.5, Ui.Quiet, false);
                    maximum.Margin = new Thickness(0, 4, 0, 0); content.Children.Add(maximum);
                }
            }
            var others = account.Metrics.Where(m => !ReferenceEquals(primary, m)).Take(3).ToList();
            for (int i = 0; i < others.Count; i++)
            {
                var metric = others[i];
                var line = new DockPanel { Margin = new Thickness(0, i == 0 ? 10 : 6, 0, 0) };
                var value = Line(Amount(metric), 12.5, Ui.Ink, true);
                DockPanel.SetDock(value, Dock.Right); line.Children.Add(value);
                line.Children.Add(Line(metric.Label, 12, Ui.Quiet, false)); content.Children.Add(line);
                if (metric.Limit > 0)
                {
                    var rail = Rail(metric, 2); rail.Margin = new Thickness(0, 3, 0, 0); content.Children.Add(rail);
                }
            }
            int extra = account.Metrics.Count - others.Count - 1;
            if (extra > 0)
            {
                var more = Line("另有 " + extra + " 项读数 ›", 11, Ui.Accent, true);
                more.Margin = new Thickness(0, 7, 0, 0); content.Children.Add(more);
            }
            return tile;
        }

        private static Grid Rail(Metric metric, double height)
        {
            double ratio = Math.Max(0, Math.Min(1, (double)metric.Value / (double)metric.Limit.Value));
            var track = new Grid { Height = height, Background = Ui.Track };
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ratio, GridUnitType.Star) });
            track.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1 - ratio, GridUnitType.Star) });
            track.Children.Add(new Border { Background = ratio <= 0.1 ? Ui.Warning : Ui.Meter });
            return track;
        }

        private static string Status(Snapshot last, bool manual, bool pending, string error, Metric metric, int interval)
        {
            string state;
            if (pending) state = "刷新中";
            else if (!string.IsNullOrWhiteSpace(error)) state = last == null ? "刷新失败" : "失败 · 上次";
            else if (last == null) state = manual ? "待记录" : "等待读取";
            else if (metric != null && metric.ResetUtc.HasValue && metric.ResetUtc.Value <= DateTime.UtcNow)
                state = manual ? "手动 · 待核对" : "待更新";
            else if (manual) state = "手动";
            else if (interval == 0 || DateTime.UtcNow - last.FetchedUtc >= TimeSpan.FromMinutes(interval * 2.0))
                state = "缓存";
            else state = "读取";
            if (last == null) return state;
            var local = last.FetchedUtc.ToLocalTime();
            return state + " " + local.ToString(local.Date == DateTime.Today ? "HH:mm" : "MM-dd HH:mm");
        }

        private static string Amount(Metric metric)
        {
            string unit = metric.Unit ?? "";
            if (unit == "原始单位")
                return metric.Value.ToString("G", CultureInfo.InvariantCulture);
            string number = Ui.Number(metric.Value, unit == "USD" || unit == "CNY");
            return number + (unit == "%" || unit == "" ? "" : " ") + unit;
        }

        private static TextBlock Line(string value, double size, Brush color, bool bold)
        {
            var text = Ui.Text(value, size, color, bold);
            text.TextWrapping = TextWrapping.NoWrap;
            text.TextTrimming = TextTrimming.CharacterEllipsis;
            return text;
        }

        private static Button Command(string caption, string help, Action action)
        {
            var button = Ui.Button(caption, help, delegate { action(); });
            button.FontSize = 11.5;
            button.Padding = new Thickness(6, 2, 6, 2);
            return button;
        }
    }
}

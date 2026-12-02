using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DrawingPath = System.Windows.Shapes.Path;
using Path = System.IO.Path;
using System.Windows.Threading;

namespace QuotaDesk
{
    internal static class QuotaDetailViewTests
    {
        private static readonly string[] Order = { "quota", "system" };

        internal static void Run(string images)
        {
            bool original = Palette.IsDark;
            var shell = (Window)Ui.LoadXaml("Panel.xaml");
            try
            {
                foreach (bool dark in new[] { false, true })
                {
                    Palette.Install(Application.Current, dark);
                    CheckView(shell, images, dark, 756, 570);
                    CheckView(shell, images, dark, 632, 620);
                    CheckView(shell, images, dark, 336, 560);
                    CheckView(shell, images, dark, 216, 420);
                    CheckHalfRowAndReferenceWindow(shell, images, dark);
                }
                CheckExtraMetricsAndRecovery(shell);
            }
            finally { shell.Content = null; shell.Close(); Palette.Install(Application.Current, original); }
        }

        private static void CheckView(Window shell, string images, bool dark, int width, int height)
        {
            DateTime sample = DateTime.Today.AddHours(12).ToUniversalTime();
            DateTime reset = sample.AddDays(1).AddHours(3).AddMinutes(16);
            var prefs = ExampleAccounts(sample, reset);
            prefs.Accounts.Add(new Account { Id = "offline", Provider = "openrouter-key", Name = "项目密钥" });
            var issues = new Dictionary<string, string> { { "router", "查询超时" }, { "offline", "密钥权限不足" } };
            var values = new Dictionary<string, WidgetReading> { { "quota", WidgetCatalog.Quotas(prefs, issues) },
                { "system", SystemDetailsViewTests.Example() } };
            int opened = 0;
            var hub = new WidgetHubView(id => { if (id == "quota") opened++; }, delegate { }, delegate { }, delegate { }, delegate { });
            // Match the widget's real inherited font and text rendering without displaying a window.
            shell.Content = hub.Root;
            hub.Update(Order, values); Layout(hub.Root, width, height);
            var tile = Card(hub.Root);
            var drawer = Visuals<QuotaDetailView>(tile).Single(Shown);
            var shortcut = FindButton(tile, "打开额度小窗");
            var viewport = Visuals<ScrollViewer>(hub.Root).Single();
            Expect(Text(drawer, "订阅套餐") != null && Text(drawer, "API 额度") != null && Text(drawer, "暂无读数") != null,
                "the initial quota card contains all three sections without opening any drawer");
            Expect(!AllText(tile).Contains("个账户有读数") && !AllText(hub.Root).Contains("账户额度明细") &&
                !Visuals<Button>(hub.Root).Any(b => Shown(b) && AutomationProperties.GetName(b) == "收起详情"),
                "the dashboard shows the actual accounts instead of duplicate summary or drawer chrome");
            hub.Open("quota"); Layout(hub.Root, width, height);
            Expect(Visuals<QuotaDetailView>(hub.Root).Count(Shown) == 1 && ReferenceEquals(drawer, Visuals<QuotaDetailView>(tile).Single(Shown)) &&
                !Visuals<Button>(hub.Root).Any(b => Shown(b) && AutomationProperties.GetName(b) == "收起详情") && opened == 0,
                "the external dashboard action locates the same card without opening another surface");
            var mini = Group(drawer, "MiniMax · 示例", "75%");
            var codex = Group(drawer, "Codex · 示例", "100%");
            var go = Group(drawer, "OpenCode Go · 示例", "1%");
            var deep = Group(drawer, "DeepSeek · 示例", "50.00");
            var router = Group(drawer, "OpenRouter · 示例", "2.50");
            var unavailable = Group(drawer, "项目密钥", "密钥权限不足");
            var plans = Section(drawer, "订阅套餐", go);
            string shared = "更新于今天" + sample.ToLocalTime().ToString("HH:mm");
            Expect(Visuals<TextBlock>(plans).Count(t => Shown(t) && Compact(t.Text).Contains(shared)) == 1,
                "the three matching plan timestamps appear once");
            Expect(!AllText(mini).Contains(shared) && !AllText(codex).Contains(shared), "the shared timestamp is not repeated in account headers");
            Contains(mini, "75%", "明天 " + reset.ToLocalTime().ToString("HH:mm"));
            Contains(codex, "100%", "明天 " + reset.AddHours(1).ToLocalTime().ToString("HH:mm"));
            Contains(go, "本周剩余", "本月剩余", "1%", "0%", "50%", reset.AddDays(5).ToLocalTime().ToString("MM-dd HH:mm"));
            Contains(deep, "账户余额", "50.00", "CNY");
            Contains(router, "密钥剩余额度", "生效预算剩余", "2.50", "10.00", "USD", "免费模型今日剩余", "75", "次", "上次成功", "查询超时");
            Contains(unavailable, "项目密钥", "密钥权限不足");
            Expect(!AllText(unavailable).Contains("0.00") && !AllText(unavailable).Contains("0%"),
                "an unreadable account does not display a fabricated zero");
            var miniRing = Ring(mini, "共享额度 · 5 小时剩余");
            CheckArc(miniRing, .75);
            CheckArc(Ring(codex, "7 天剩余"), 1);
            CheckArc(Ring(go, "5 小时剩余"), .01); CheckArc(Ring(go, "本周剩余"), 0); CheckArc(Ring(go, "本月剩余"), .5);
            CheckNoRing(Ring(deep, "账户余额"));
            CheckArc(Ring(router, "密钥剩余额度"), .25); CheckArc(Ring(router, "生效预算剩余"), .5);
            CheckArc(Ring(router, "免费模型今日剩余"), .75);
            var miniAt = mini.TranslatePoint(new Point(), plans);
            var codexAt = codex.TranslatePoint(new Point(), plans);
            var goAt = go.TranslatePoint(new Point(), plans);
            if (width >= 632)
                Expect(Math.Abs(miniAt.Y - codexAt.Y) < 2 && codexAt.X >= miniAt.X + mini.ActualWidth - 1,
                    "wide overview places the two single-metric accounts on one non-overlapping row");
            if (width == 756)
                Expect(Math.Abs(miniAt.Y - goAt.Y) < 2 && goAt.X >= codexAt.X + codex.ActualWidth - 1,
                    "the reference width accommodates both single-window accounts and the three-window account on one row");
            if (width <= 216)
                Expect(codexAt.Y >= miniAt.Y + mini.ActualHeight - 1 && goAt.Y >= codexAt.Y + codex.ActualHeight - 1,
                    "the smallest viewport stacks distinct accounts vertically");
            var cells = Visuals<QuotaRingMetric>(go).Where(Shown).ToArray();
            Expect(cells.Length == 3, "the three OpenCode Go · 示例 windows stay in the same account");
            Expect(viewport.ScrollableWidth == 0, "the overview never scrolls horizontally");

            string prefix = "quota-card-" + width + (dark ? "-dark" : "");
            viewport.ScrollToTop(); Layout(hub.Root, width, height);
            Save(hub.Root, Path.Combine(images, prefix + ".png"), width == 756 ? 144 : 96);
            viewport.ScrollToBottom(); Layout(hub.Root, width, height);
            if (width == 632 || width == 336) Save(hub.Root, Path.Combine(images, prefix + "-accounts.png"));

            height = Math.Min(height, 340);
            Layout(hub.Root, width, height);
            viewport.ScrollToVerticalOffset(Math.Min(148, viewport.ScrollableHeight));
            Layout(hub.Root, width, height);
            double oldOffset = viewport.VerticalOffset;
            Expect(oldOffset > 30, "fixture exercises a non-zero viewport offset");
            var title = Text(mini, "MiniMax · 示例");
            prefs.Accounts[0].Last.Metrics[0].Value = 150; prefs.Accounts[0].Last.Metrics[0].Limit = 200;
            values["quota"] = WidgetCatalog.Quotas(prefs, issues);
            hub.Update(Order, values); Layout(hub.Root, width, height);
            var refreshed = Group(drawer, "MiniMax · 示例", "150%");
            var boosted = Ring(refreshed, "共享额度 · 5 小时剩余");
            CheckArc(boosted, .75);
            Contains(refreshed, "150%", "上限 200%");
            Expect(ReferenceEquals(tile, Card(hub.Root)) && ReferenceEquals(shortcut, FindButton(tile, "打开额度小窗")) &&
                ReferenceEquals(title, Text(refreshed, "MiniMax · 示例")) && ReferenceEquals(miniRing, boosted),
                "refresh updates the existing account and metric controls");
            Expect(Math.Abs(oldOffset - viewport.VerticalOffset) < 1 &&
                !Visuals<TextBlock>(refreshed).Any(t => Shown(t) && t.Text == "75%"),
                "live value changes preserve the scroll offset and remove stale values");
            if (width < 500)
            {
                Layout(hub.Root, 216, 360);
                var buttonBounds = shortcut.TransformToAncestor(tile).TransformBounds(new Rect(shortcut.RenderSize));
                Expect(buttonBounds.Left >= -1 && buttonBounds.Right <= tile.ActualWidth + 1 &&
                    viewport.ScrollableWidth == 0, "minimum-size tile keeps its quota shortcut reachable without horizontal scrolling");
                Layout(hub.Root, width, height);
            }
            Press(shortcut);
            Expect(opened == 1, "the quota card opens the dedicated window");

            values["quota"] = WidgetCatalog.Quotas(new Preferences(), new Dictionary<string, string>());
            hub.Update(Order, values); Layout(hub.Root, width, height);
            var empty = Card(hub.Root);
            Expect(!AllText(empty).Contains("MiniMax") && !AllText(empty).Contains("查询超时") &&
                AllText(empty).Contains("账户") && FindButton(empty, "打开额度小窗").IsEnabled,
                "empty configuration clears all previous data and keeps account setup accessible");
            if (width == 336 && !dark) Save(hub.Root, Path.Combine(images, "quota-card-empty.png"));
        }

        private static Preferences ExampleAccounts(DateTime sample, DateTime reset)
        {
            var prefs = new Preferences();
            prefs.Accounts.Add(Account("mini", "minimax-intl", "MiniMax · 示例", sample,
                Metric("共享额度 · 5 小时剩余", 75, "%", 100, reset)));
            prefs.Accounts.Add(Account("codex", "codex", "Codex · 示例", sample,
                Metric("7 天剩余", 100, "%", 100, reset.AddHours(1))));
            prefs.Accounts.Add(Account("go", "opencode-go", "OpenCode Go · 示例", sample,
                Metric("5 小时剩余", 1, "%", 100, reset), Metric("本周剩余", 0, "%", 100, reset.AddDays(5)),
                Metric("本月剩余", 50, "%", 100, reset.AddDays(18))));
            prefs.Accounts.Add(Account("deep", "deepseek", "DeepSeek · 示例", sample, Metric("账户余额", 50.00m, "CNY")));
            prefs.Accounts.Add(Account("router", "openrouter-key", "OpenRouter · 示例", sample,
                Metric("密钥剩余额度", 2.5m, "USD", 10m), Metric("生效预算剩余", 10m, "USD", 20m),
                Metric("免费模型今日剩余", 75, "次", 100)));
            return prefs;
        }

        private static Account Account(string id, string provider, string name, DateTime fetched, params Metric[] metrics)
        {
            return new Account { Id = id, Provider = provider, Name = name,
                Last = new Snapshot { FetchedUtc = fetched, Metrics = metrics.ToList() } };
        }

        private static void CheckHalfRowAndReferenceWindow(Window shell, string images, bool dark)
        {
            DateTime sample = DateTime.Today.AddHours(12).ToUniversalTime();
            var prefs = ExampleAccounts(sample, sample.AddDays(1).AddHours(3));
            var values = new Dictionary<string, WidgetReading> { { "quota", WidgetCatalog.Quotas(prefs, null) },
                { "system", SystemDetailsViewTests.Example() } };
            var hub = new WidgetHubView(delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            // A hidden native WPF host gives the preview real text metrics and controls without moving the user's windows.
            var parameters = new HwndSourceParameters("QuotaDesk five-account dashboard") { WindowStyle = unchecked((int)0x80000000),
                Width = 1134, Height = 765, PositionX = -24000, PositionY = -24000 };
            using (var host = new HwndSource(parameters))
            {
                hub.Root.SetValue(TextElement.FontFamilyProperty, shell.FontFamily);
                hub.Root.SetValue(TextElement.FontSizeProperty, shell.FontSize);
                TextOptions.SetTextFormattingMode(hub.Root, TextFormattingMode.Display);
                host.RootVisual = hub.Root;
                hub.Update(Order, values);
                Layout(hub.Root, 756, 510);
                var tile = Card(hub.Root);
                var content = Visuals<QuotaDetailView>(tile).Single(Shown);
                Expect(Visuals<QuotaRingMetric>(content).Count(Shown) == 9 &&
                    Visuals<Border>(content).Count(b => Shown(b) && prefs.Accounts.Any(a => a.Name == AutomationProperties.GetName(b))) == 5,
                    "the reference desktop renders all five accounts and their nine readings directly");
                var suffix = dark ? "-dark.png" : ".png";
                Save(hub.Root, Path.Combine(images, "quota-dashboard-five-accounts" + suffix), 144);

                hub.SetTileWidths(new string[0]);
                Layout(hub.Root, 1024, 600);
                var system = FindButton(hub.Root, "查看系统状态");
                var tileBounds = tile.TransformToAncestor(hub.Root).TransformBounds(new Rect(tile.RenderSize));
                var systemBounds = system.TransformToAncestor(hub.Root).TransformBounds(new Rect(system.RenderSize));
                Expect(tileBounds.Width < 520 && systemBounds.Left >= tileBounds.Right - 1 &&
                    Math.Abs(tileBounds.Top - systemBounds.Top) < 18,
                    "the half-width quota and system cards share a row without overlap");
                Expect(ReferenceEquals(content, Visuals<QuotaDetailView>(tile).Single(Shown)) &&
                    Visuals<QuotaRingMetric>(content).Count(Shown) == 9, "narrowing the quota card keeps each account window");
                Save(hub.Root, Path.Combine(images, "quota-dashboard-half" + suffix), 120);

                Layout(hub.Root, 216, 310);
                tileBounds = tile.TransformToAncestor(hub.Root).TransformBounds(new Rect(tile.RenderSize));
                systemBounds = system.TransformToAncestor(hub.Root).TransformBounds(new Rect(system.RenderSize));
                var scroll = Visuals<ScrollViewer>(hub.Root).Single();
                Expect(systemBounds.Top >= tileBounds.Bottom - 1 && scroll.ScrollableWidth == 0 && scroll.ScrollableHeight > 0,
                    "the minimum-width window stacks both half tiles and scrolls vertically");
                var ring = Ring(Group(content, "OpenCode Go · 示例", "1%"), "本月剩余");
                var bounds = ring.TransformToAncestor(content).TransformBounds(new Rect(ring.RenderSize));
                Expect(bounds.Right <= content.ActualWidth + 1 && bounds.Left >= -1,
                    "the last OpenCode window remains inside the narrow quota card");
                Layout(hub.Root, 1024, 600);
                Expect(system.TranslatePoint(new Point(), hub.Root).X > tile.TranslatePoint(new Point(), hub.Root).X + 400,
                    "expanding the same native window restores the selected half-width arrangement");
                CheckReordering(hub, content, prefs, values);
                host.RootVisual = null;
            }
        }

        private static void CheckReordering(WidgetHubView hub, QuotaDetailView content, Preferences prefs,
            Dictionary<string, WidgetReading> values)
        {
            var go = Group(content, "OpenCode Go · 示例", "1%");
            var plans = Section(content, "订阅套餐", go);
            var router = Group(content, "OpenRouter · 示例", "75");
            var balances = Section(content, "API 额度", router);
            var weekly = Ring(go, "本周剩余");
            Expect(TileReorder.MoveRelative(go, -1) && TileReorder.MoveRelative(router, -1) && TileReorder.MoveRelative(weekly, -1),
                "the actual plan, wallet and metric controls accept their keyboard reorder action");
            Layout(hub.Root, 1024, 600);
            string[] planNames = { "MiniMax · 示例", "OpenCode Go · 示例", "Codex · 示例" };
            string[] wallets = { "OpenRouter · 示例", "DeepSeek · 示例" };
            Expect(AccountOrder(plans, planNames).SequenceEqual(planNames) && AccountOrder(balances, wallets).SequenceEqual(wallets) &&
                Visuals<QuotaRingMetric>(go).Where(Shown).First() == weekly,
                "each reorder stays inside its own section or account");
            Expect(!TileReorder.MoveRelative(router, -1), "the first API account cannot move into subscriptions");
            prefs.Accounts[2].Last.Metrics[1].Value = 2;
            values["quota"] = WidgetCatalog.Quotas(prefs, null);
            hub.Update(Order, values); Layout(hub.Root, 336, 520);
            Expect(AccountOrder(plans, planNames).SequenceEqual(planNames) && AccountOrder(balances, wallets).SequenceEqual(wallets) &&
                Visuals<QuotaRingMetric>(go).Where(Shown).First() == weekly && weekly.Fraction == .02,
                "a refresh and width change preserve both levels of order and update the moved metric in place");
        }

        private static IEnumerable<string> AccountOrder(FrameworkElement section, string[] names)
        {
            return Visuals<Border>(section).Where(Shown).Select(b => AutomationProperties.GetName(b)).Where(names.Contains);
        }

        private static void CheckExtraMetricsAndRecovery(Window shell)
        {
            var now = DateTime.UtcNow;
            var prefs = new Preferences();
            prefs.Accounts.Add(Account("first", "codex", "团队套餐", now,
                Metric("窗口一", 15, "%", 100), Metric("窗口二", 25, "%", 100), Metric("窗口三", 35, "%", 100),
                Metric("窗口四", 45, "%", 100), Metric("窗口五", 65, "%", 100), Metric("窗口六", 85, "%", 100)));
            var recovering = new Account { Id = "second", Provider = "codex", Name = "团队套餐" };
            prefs.Accounts.Add(recovering);
            var errors = new Dictionary<string, string> { { "second", "尚未授权" } };
            var data = new Dictionary<string, WidgetReading> { { "quota", WidgetCatalog.Quotas(prefs, errors) } };
            var hub = new WidgetHubView(delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            shell.Content = hub.Root;
            hub.Update(Order, data); Layout(hub.Root, 632, 650);
            var drawer = Visuals<QuotaDetailView>(Card(hub.Root)).Single(Shown);
            var card = Group(drawer, "团队套餐", "窗口一");
            var missing = Group(drawer, "团队套餐", "尚未授权");
            var more = Visuals<Button>(card).Single(b => Shown(b) && (b.Content as string ?? "").Contains("展开其余 2 项"));
            Expect(Text(card, "窗口四") != null && Text(card, "窗口五") == null && Text(card, "窗口六") == null,
                "long accounts initially display exactly the first four metrics");
            Press(more); Layout(hub.Root, 632, 650); Contains(card, "窗口五", "65%", "窗口六", "85%");
            prefs.Accounts[0].Last.Metrics[5].Value = 87;
            recovering.Last = new Snapshot { FetchedUtc = now, Metrics = new List<Metric> { Metric("恢复后的周额度", 61, "%", 100) } };
            errors.Clear(); data["quota"] = WidgetCatalog.Quotas(prefs, errors);
            hub.Update(Order, data); Layout(hub.Root, 632, 650);
            Expect(ReferenceEquals(card, Group(drawer, "团队套餐", "87%")) && ReferenceEquals(missing, Group(drawer, "团队套餐", "61%")) &&
                Text(drawer, "暂无读数") == null && !AllText(drawer).Contains("尚未授权"),
                "refresh keeps expanded extra metrics while moving a recovered account with the same name into plans");
            Press(more); Layout(hub.Root, 632, 650);
            Expect(Text(card, "窗口四") != null && Text(card, "窗口五") == null && Text(card, "窗口六") == null,
                "the same toggle collapses the additional metrics after refresh");

            data["quota"] = new WidgetReading { Summary = "2 / 2 个账户有读数", Detail = "甲账户 28%\n乙账户 4.25 USD" };
            hub.Update(Order, data); Layout(hub.Root, 632, 650);
            var tile = Card(hub.Root);
            Contains(tile, "甲账户 28%", "乙账户 4.25 USD");
            Expect(!Visuals<QuotaDetailView>(tile).Any(Shown) && !AllText(tile).Contains("团队套餐"),
                "a legacy reading keeps its details and clears earlier structured accounts");
            data["quota"].Detail = null;
            hub.Update(Order, data); Layout(hub.Root, 632, 650);
            Expect(!AllText(tile).Contains("个账户有读数"), "A legacy count alone never replaces actual quota details");
            hub.Update(Order, null); Layout(hub.Root, 632, 650);
            Expect(!AllText(tile).Contains("甲账户") && !AllText(tile).Contains("团队套餐") && FindButton(tile, "打开额度小窗").IsEnabled,
                "missing data never retains stale accounts and keeps the independent quota window accessible");
        }

        private static Metric Metric(string label, decimal value, string unit, decimal? limit = null, DateTime? reset = null)
        {
            return new Metric { Label = label, Value = value, Unit = unit, Limit = limit, ResetUtc = reset };
        }

        private static FrameworkElement Group(FrameworkElement drawer, string title, string value)
        {
            var account = Visuals<Border>(drawer).SingleOrDefault(b => Shown(b) && AutomationProperties.GetName(b) == title &&
                AllText(b).Contains(Compact(value)));
            Expect(account != null, "account " + title + " shows " + value);
            return account;
        }

        private static FrameworkElement Section(FrameworkElement drawer, string heading, FrameworkElement card)
        {
            for (FrameworkElement p = Text(drawer, heading); p != null && p != drawer; p = VisualTreeHelper.GetParent(p) as FrameworkElement)
                if (p.IsAncestorOf(card)) return p;
            throw new Exception("Missing quota section: " + heading);
        }

        private static QuotaRingMetric Ring(FrameworkElement account, string label)
        {
            return Visuals<QuotaRingMetric>(account).Single(m => Shown(m) && AutomationProperties.GetName(m).Contains(label));
        }

        private static void CheckNoRing(QuotaRingMetric metric)
        {
            Expect(!metric.Fraction.HasValue && !Visuals<Ellipse>(metric).Any(Shown) && !Visuals<DrawingPath>(metric).Any(p => Shown(p) && p.Data != null),
                "an unlimited amount has no ring or colored arc");
        }

        private static void CheckArc(QuotaRingMetric metric, double expected)
        {
            Expect(metric.Fraction.HasValue && Math.Abs(metric.Fraction.Value - expected) < .0001, "metric fraction follows its actual limit");
            var track = Visuals<Ellipse>(metric).Single(Shown);
            var path = Visuals<DrawingPath>(metric).Single();
            if (expected == 0)
            {
                Expect(track.ActualHeight >= 20 && (path.Data == null || path.Data.IsEmpty()), "0% keeps the track and draws no active arc");
                return;
            }
            Expect(Shown(path) && path.Data != null && !path.Data.IsEmpty(), "positive amounts draw an active arc");
            // Open arcs are strokes. Flattening the unfilled StreamGeometry alone drops its figures in WPF.
            var painted = path.Data.GetWidenedPathGeometry(new Pen(path.Stroke, path.StrokeThickness), .01, ToleranceType.Absolute);
            var center = new Point(track.ActualWidth / 2, track.ActualHeight / 2);
            double radius = (track.ActualWidth - track.StrokeThickness) / 2;
            const int samples = 720;
            int hits = 0, disagreement = 0;
            for (int i = 0; i < samples; i++)
            {
                double fraction = (i + .5) / samples;
                double angle = 2 * Math.PI * fraction;
                var sample = new Point(center.X + radius * Math.Sin(angle), center.Y - radius * Math.Cos(angle));
                bool covered = painted.FillContains(sample);
                if (covered) hits++;
                if (covered != (fraction < expected)) disagreement++;
            }
            Expect(Math.Abs(hits / (double)samples - expected) < .008 && disagreement <= 5,
                "painted stroke from twelve o'clock covers clockwise fraction " + expected + " (samples " + hits + "/" + samples + ")");
        }

        private static FrameworkElement Card(FrameworkElement root)
        {
            return Visuals<FrameworkElement>(root).Single(item => Shown(item) && AutomationProperties.GetName(item) == "AI 额度卡片");
        }

        private static Button FindButton(FrameworkElement root, string name)
        {
            return Visuals<Button>(root).Single(b => AutomationProperties.GetName(b) == name && Shown(b));
        }

        private static TextBlock Text(FrameworkElement root, string value)
        {
            return Visuals<TextBlock>(root).FirstOrDefault(t => Shown(t) && t.Text == value);
        }

        private static bool Shown(DependencyObject item)
        {
            for (; item != null; item = VisualTreeHelper.GetParent(item))
                if (item is UIElement && ((UIElement)item).Visibility != Visibility.Visible) return false;
            return true;
        }

        private static void Contains(FrameworkElement root, params string[] text)
        {
            string visible = AllText(root);
            foreach (string item in text) Expect(visible.Contains(Compact(item)), "visible account information: " + item);
        }

        private static string Compact(string value) { return string.Concat(value.Where(c => !char.IsWhiteSpace(c))); }
        private static string AllText(FrameworkElement root)
        {
            return Compact(string.Join(" ", Visuals<TextBlock>(root).Where(Shown)
                .Select(t => new TextRange(t.ContentStart, t.ContentEnd).Text)));
        }

        private static IEnumerable<T> Visuals<T>(DependencyObject root) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T) yield return (T)child;
                foreach (var item in Visuals<T>(child)) yield return item;
            }
        }

        private static void Press(Button button) { button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static void Layout(FrameworkElement root, int width, int height)
        {
            root.Measure(new Size(width, height)); root.Arrange(new Rect(0, 0, width, height)); root.UpdateLayout();
            root.Dispatcher.Invoke(DispatcherPriority.ApplicationIdle, new Action(delegate { }));
            root.UpdateLayout();
        }

        private static void Save(FrameworkElement root, string path, double dpi = 96)
        {
            var bitmap = new RenderTargetBitmap((int)Math.Round(root.ActualWidth * dpi / 96), (int)Math.Round(root.ActualHeight * dpi / 96), dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(bitmap));
            using (var stream = File.Create(path)) png.Save(stream);
        }

        private static void Expect(bool valid, string message)
        {
            if (!valid) throw new Exception("Quota detail test failed: " + message);
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuotaDesk
{
    internal static class WidgetViewTests
    {
        private static IEnumerable<T> Controls<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T) yield return (T)child;
                foreach (var element in Controls<T>(child)) yield return element;
            }
        }

        internal static void Run(string imageDirectory)
        {
            var prefs = new Preferences { Topmost = true };
            var now = DateTime.UtcNow;
            var sources = new[] {
                new Account { Provider = "deepseek", Name = "DeepSeek", Last = new Snapshot { Metrics = new List<Metric> {
                    new Metric { Label = "账户余额", Unit = "USD", Value = 0 },
                    new Metric { Label = "账户余额", Unit = "CNY", Value = 48.76m } } } },
                new Account { Provider = "minimax-intl", Name = "MiniMax Global", Last = new Snapshot { Metrics = new List<Metric> {
                    new Metric { Label = "共享额度 · 5 小时剩余", Unit = "%", Value = 72, Limit = 100 },
                    new Metric { Label = "每周剩余", Unit = "%", Value = 65, Limit = 100 } } } },
                new Account { Provider = "opencode-go", Name = "OpenCode Go", Last = new Snapshot { FetchedUtc = now.AddDays(-1),
                    Metrics = new List<Metric> { new Metric { Label = "5 小时剩余", Unit = "%", Value = 0, Limit = 100 } } } },
                new Account { Provider = "openrouter", Name = "OpenRouter", Last = new Snapshot {
                    Metrics = new List<Metric> { new Metric { Label = "账户余额", Unit = "USD", Value = 8.2m } } } },
                new Account { Provider = "chatgpt-manual", Name = "ChatGPT", Last = new Snapshot {
                    Metrics = new List<Metric> { new Metric { Label = "套餐剩余", Unit = "条", Value = 12 } } } }
            };
            prefs.Accounts.AddRange(sources);
            Account opened = null;
            var actions = new List<string>();
            Func<FrameworkElement> build = delegate {
                return WidgetView.Build(prefs, a => false, a => a == sources[3] ? "网络连接超时" : null,
                    a => opened = a, () => actions.Add("add"), () => actions.Add("expand"), () => actions.Add("refresh"),
                    () => actions.Add("pin"), () => actions.Add("hide"), () => actions.Add("drag"), () => actions.Add("palette"));
            };
            var widget = build();
            Render(widget, 342, 320, Path.Combine(imageDirectory, "widget.png"));
            var buttons = Controls<Button>(widget).ToList();
            var wallet = buttons.Single(b => AutomationProperties.GetName(b) == "查看 DeepSeek 的额度明细");
            // A second currency is prebuilt for the wide layout. Only visible readings are on the compact row.
            var walletText = Controls<TextBlock>(wallet).Where(t => ShownInRow(t, wallet)).Select(t => t.Text).ToList();
            Assert(walletText.Contains("48.76 CNY") && !walletText.Contains("0.00 USD"), "Funded wallet as primary value");
            Assert(wallet.ToolTip.ToString().Contains("0.00 USD") && wallet.ToolTip.ToString().Contains("48.76 CNY"), "Wallet currencies stay distinct");
            wallet.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(opened == sources[0], "Widget opens the selected account");
            var texts = Controls<TextBlock>(widget).Select(t => t.Text).ToList();
            Assert(texts.Contains("0%") && texts.Any(t => t.StartsWith("缓存")) && texts.Any(t => t.StartsWith("失败")) &&
                texts.Any(t => t.StartsWith("手动")), "Distinguish cache, failure, zero and manual states");
            Assert(Controls<ScrollViewer>(widget).Single().ScrollableHeight < 1, "Five widget rows fit in 320 DIP");
            foreach (var name in new[] { "打开完整账户面板", "刷新自动查询的账户", "取消窗口置顶", "收起到系统托盘" })
                buttons.Single(b => AutomationProperties.GetName(b) == name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(actions.SequenceEqual(new[] { "expand", "refresh", "pin", "hide" }), "Widget commands dispatch separately");
            Assert(Controls<Grid>(widget).Count(g => g.Height == 2) == 2, "Finite quotas alone show progress rails");
            prefs.Accounts.Add(new Account { Provider = "codex", Name = "等待读取的套餐" });
            var pending = WidgetView.Build(prefs, a => a.Last == null, a => null, a => opened = a,
                delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { });
            Render(pending, 342, 317, Path.Combine(imageDirectory, "widget-overflow.png"));
            var pendingText = Controls<TextBlock>(pending).Select(t => t.Text).ToList();
            Assert(pendingText.Contains("刷新中") && pendingText.Contains("—") && pendingText.Contains("尚无读数") &&
                Controls<ScrollViewer>(pending).Single().ScrollableHeight > 0, "Scroll overflow and pending account has no fake amount");

            prefs.Accounts.Clear();
            var blank = build();
            Render(blank, 342, 151, Path.Combine(imageDirectory, "widget-empty.png"));
            var blankButtons = Controls<Button>(blank).ToList();
            Assert(!blankButtons.Single(b => AutomationProperties.GetName(b) == "刷新自动查询的账户").IsEnabled,
                "Empty widget cannot refresh");
            blankButtons.Single(b => AutomationProperties.GetName(b) == "添加第一个账户").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(actions.Last() == "add", "Empty widget adds first account");
            WideLayout(imageDirectory);
            TestTilePlacement();
        }

        private static void WideLayout(string images)
        {
            var now = DateTime.UtcNow;
            var prefs = new Preferences();
            var failOne = new Account { Name = "MiniMax Global", Provider = "minimax-intl" };
            var wallet = new Account { Name = "DeepSeek", Provider = "deepseek", Last = new Snapshot {
                FetchedUtc = now.AddMinutes(-3), Metrics = new List<Metric> {
                    new Metric { Label = "账户余额", Unit = "USD", Value = 0 }, new Metric { Label = "账户余额", Unit = "CNY", Value = 48.761m } } } };
            var failTwo = new Account { Name = "OpenRouter", Provider = "openrouter" };
            var plan = new Account { Name = "ChatGPT · Codex", Provider = "codex", Last = new Snapshot {
                FetchedUtc = now.AddMinutes(-1), Metrics = new List<Metric> {
                    new Metric { Label = "5 小时剩余", Unit = "%", Value = 82, Limit = 100, ResetUtc = now.AddMinutes(46) },
                    new Metric { Label = "本周剩余", Unit = "%", Value = 64, Limit = 100, ResetUtc = now.AddDays(3) } } } };
            prefs.Accounts.AddRange(new[] { failOne, wallet, failTwo, plan });
            var errors = new Dictionary<Account,string> { { failOne, "未能连接厂商，请检查网络或代理。" }, { failTwo, "请检查账户配置。" } };
            var layout = new WidgetView.LayoutState();
            bool retrying = false; int fits = 0, backs = 0;
            Account opened = null;
            Func<FrameworkElement> build = () => WidgetView.Build(prefs, a => retrying, a => errors.ContainsKey(a) ? errors[a] : null,
                a => opened = a, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { },
                () => backs++, layout, () => fits++);
            double width = 1187 / 1.5;
            var widget = build(); Layout(widget, width, 500);
            Assert(Controls<TextBlock>(widget).Any(t => t.Text == "2 / 4 个账户有读数"), "Only available balances count as readings");
            var button = Find(widget, "查看 DeepSeek 的额度明细");
            var other = Find(widget, "查看 ChatGPT · Codex 的额度明细");
            Assert(button.TranslatePoint(new Point(), widget).Y == other.TranslatePoint(new Point(), widget).Y &&
                button.TranslatePoint(new Point(), widget).X < other.TranslatePoint(new Point(), widget).X, "Usable accounts share the first row");
            Assert(Controls<Grid>(button).All(g => g.Height != 2 && g.Height != 4) && Controls<Grid>(other).Count(g => g.Height == 2 || g.Height == 4) == 2,
                "Only finite limits draw meaningful rails");
            Assert(Controls<TextBlock>(widget).Any(t => t.Text == "即将重置"), "Upcoming windows show actual reset times");
            Find(widget, "按内容调整窗口高度").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Find(widget, "返回组件看板").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(fits == 1 && backs == 1, "Fit height and back actions are available");
            if (Palette.IsDark) SaveReferencePreview(images);
            Find(widget, "展开需检查的账户 (2)").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            widget.UpdateLayout();
            var failure = Find(widget, "查看 MiniMax Global 的额度明细");
            Assert(failure.ToolTip.ToString().Contains(errors[failOne]), "Failed accounts retain their actual error");
            failure.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(opened == failOne, "Expanded failures directly open the right account");
            // The Dashboard retains previous errors during retry, then clears them on success.
            retrying = true;
            widget = build(); Layout(widget, width, 500);
            Assert(Find(widget, "收起需检查的账户 (2)").ActualWidth > 0 &&
                Find(widget, "查看 MiniMax Global 的额度明细").ToolTip.ToString().Contains("刷新中"), "Rebuild preserves expanded failures while retrying");
            Layout(widget, 342, 290);
            Assert(Find(widget, "查看 MiniMax Global 的额度明细").ActualWidth > 0 &&
                Find(widget, "按内容调整窗口高度").Visibility == Visibility.Collapsed, "Narrow view retains every account without crowding the footer");
            Layout(widget, width, 500);
            Assert(Find(widget, "收起需检查的账户 (2)").ActualWidth > 0, "Resizing preserves the group toggle");
            retrying = false;
            errors[wallet] = "刷新失败。";
            widget = build(); Layout(widget, width, 500);
            Assert(Find(widget, "收起需检查的账户 (2)").ActualWidth > 0 &&
                Controls<TextBlock>(Find(widget, "查看 DeepSeek 的额度明细")).Any(t => t.Text == "48.761 CNY"),
                "Cached balances stay in the primary cards after a refresh fails");
        }

        private static void SaveReferencePreview(string images)
        {
            var prefs = new Preferences();
            var minimax = new Account { Id = "minimax", Provider = "minimax-intl", Name = "MiniMax · 示例", Last = new Snapshot {
                Metrics = new List<Metric> { new Metric { Label = "共享额度 · 5 小时剩余", Unit = "%", Value = 80, Limit = 100 } } } };
            var codex = new Account { Id = "codex", Provider = "codex", Name = "Codex · 示例", Last = new Snapshot {
                Metrics = new List<Metric> { new Metric { Label = "7 天剩余", Unit = "%", Value = 20, Limit = 100 } } } };
            prefs.Accounts.AddRange(new[] { new Account { Id = "d1", Provider = "deepseek", Name = "示例账户" }, minimax,
                new Account { Id = "d2", Provider = "deepseek", Name = "示例账户" }, codex });
            Func<FrameworkElement> build = () => WidgetView.Build(prefs, a => false, a => a.Provider == "deepseek" ? "未能读取额度。" : null,
                delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { },
                delegate { }, new WidgetView.LayoutState(), delegate { },
                (id, full) => prefs.TileWidths = TileLayout.WithWidth(prefs.TileWidths, TileLayout.AccountKey(id), full));
            var widget = build();
            Layout(widget, 1187 / 1.5, 500);
            var labels = Controls<TextBlock>(widget).Select(t => t.Text).ToList();
            Assert(labels.Contains("80%") && labels.Contains("20%") && !labels.Contains("即将重置") &&
                Find(widget, "展开需检查的账户 (2)").ActualWidth > 0, "Reference preview contains only the two example windows");
            Save(widget, 1187, 750, 144, Path.Combine(images, "quota-wide-nord.png"));
            var list = Controls<ScrollViewer>(widget).Single();
            var content = (FrameworkElement)list.Content;
            content.Measure(new Size(list.ViewportWidth, double.PositiveInfinity));
            double fitted = Math.Ceiling(widget.ActualHeight - list.ActualHeight + content.DesiredSize.Height + 2);
            Layout(widget, 1187 / 1.5, fitted);
            var fitButton = Find(widget, "按内容调整窗口高度");
            var failureGroup = Find(widget, "展开需检查的账户 (2)");
            double footerY = fitButton.TranslatePoint(new Point(), widget).Y;
            double groupBottom = failureGroup.TranslatePoint(new Point(0, failureGroup.ActualHeight), widget).Y;
            Assert(fitted < 500 && list.ScrollableHeight == 0 && groupBottom < footerY && footerY + fitButton.ActualHeight <= fitted,
                "Fitted preview lays out both quota cards, the failure group and the complete footer");
            Save(widget, 1187, (int)Math.Ceiling(fitted * 1.5), 144, Path.Combine(images, "quota-fitted-nord.png"));
            var menu = Find(widget, "调整 MiniMax · 示例 的卡片布局").ContextMenu;
            menu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "独占一行").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            widget = build(); Layout(widget, 1187 / 1.5, 500);
            var whole = Find(widget, "查看 MiniMax · 示例 的额度明细"); var half = Find(widget, "查看 Codex · 示例 的额度明细");
            Assert(whole.ActualWidth > 1.9 * half.ActualWidth && Y(half, widget) > Y(whole, widget),
                "Two demo accounts combine one full and one half tile");
            list = Controls<ScrollViewer>(widget).Single();
            content = (FrameworkElement)list.Content;
            content.Measure(new Size(list.ViewportWidth, double.PositiveInfinity));
            fitted = Math.Ceiling(widget.ActualHeight - list.ActualHeight + content.DesiredSize.Height + 2);
            Layout(widget, 1187 / 1.5, fitted);
            Save(widget, 1187, (int)Math.Ceiling(fitted * 1.5), 144, Path.Combine(images, "quota-tiles.png"));
        }

        private static void TestTilePlacement()
        {
            var prefs = new Preferences();
            foreach (var name in new[] { "甲", "乙", "丙", "丁" })
            {
                prefs.Accounts.Add(new Account { Id = name, Name = name, Provider = "manual-plan", Last = new Snapshot {
                    Metrics = new List<Metric> { new Metric { Label = "剩余", Unit = "%", Value = 55, Limit = 100 } } } });
            }
            prefs.TileWidths = TileLayout.WithWidth(prefs.TileWidths, TileLayout.AccountKey("乙"), true);
            string choice = null; Account opened = null;
            Func<FrameworkElement> build = () => WidgetView.Build(prefs, a => false, a => null, a => opened = a,
                delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, delegate { }, null, null, null,
                delegate(string id, bool full) {
                    choice = id; prefs.TileWidths = TileLayout.WithWidth(prefs.TileWidths, TileLayout.AccountKey(id), full);
                });
            var widget = build(); Layout(widget, 780, 580);
            var a1 = Find(widget, "查看 甲 的额度明细"); var b = Find(widget, "查看 乙 的额度明细");
            var c = Find(widget, "查看 丙 的额度明细"); var d = Find(widget, "查看 丁 的额度明细");
            Assert(a1.ActualWidth < 0.55 * b.ActualWidth && Y(a1, widget) < Y(b, widget) && Y(b, widget) < Y(c, widget) &&
                Y(c, widget) == Y(d, widget) && c.TranslatePoint(new Point(), widget).X < d.TranslatePoint(new Point(), widget).X,
                "Four cards keep their order and widths across half, full and half-pair rows");
            var layout = Find(widget, "调整 乙 的卡片布局");
            Assert(layout.Focusable && !ShownInRow(layout, b) && layout.ContextMenu.Items.OfType<MenuItem>().First().IsChecked,
                "Layout is a separate focusable control reporting the actual choice");
            Layout(widget, 340, 380);
            a1 = Find(widget, "查看 甲 的额度明细"); b = Find(widget, "查看 乙 的额度明细");
            Assert(Y(a1, widget) < Y(b, widget) && a1.ActualWidth == b.ActualWidth &&
                b.ContextMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "独占一行").IsChecked,
                "Narrow rows always fill the viewport and expose the previously chosen width");
            Layout(widget, 780, 580);
            Assert(Find(widget, "查看 乙 的额度明细").ActualWidth > 1.9 * Find(widget, "查看 甲 的额度明细").ActualWidth,
                "Widening without rebuilding restores per-account choices");
            Layout(widget, 340, 380);
            b = Find(widget, "查看 乙 的额度明细");
            b.ContextMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == "半行并排").RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            Assert(choice == "乙" && !TileLayout.AccountFull(prefs, "乙") && opened == null, "The narrow context menu changes just that account");
            widget = build(); Layout(widget, 780, 580);
            a1 = Find(widget, "查看 甲 的额度明细"); b = Find(widget, "查看 乙 的额度明细");
            Assert(Y(a1, widget) == Y(b, widget), "The new preference takes effect on the next normal render");
            b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert(opened == prefs.Accounts[1], "Account details remain independently actionable");
        }

        private static double Y(FrameworkElement element, FrameworkElement ancestor)
        {
            return element.TranslatePoint(new Point(), ancestor).Y;
        }

        private static Button Find(FrameworkElement root, string name)
        {
            return Controls<Button>(root).Single(b => AutomationProperties.GetName(b) == name);
        }

        private static void Layout(FrameworkElement widget, double width, double height)
        {
            widget.Measure(new Size(width, height));
            widget.Arrange(new Rect(0, 0, width, height));
            widget.UpdateLayout();
        }

        private static bool ShownInRow(DependencyObject element, Button row)
        {
            while (element != null && element != row)
            {
                var control = element as UIElement;
                if (control != null && control.Visibility != Visibility.Visible) return false;
                element = VisualTreeHelper.GetParent(element);
            }
            return element == row;
        }

        private static void Render(FrameworkElement element, int width, int height, string file)
        {
            Layout(element, width, height);
            Save(element, width, height, 96, file);
        }

        private static void Save(FrameworkElement element, int width, int height, double dpi, string file)
        {
            var bitmap = new RenderTargetBitmap(width, height, dpi, dpi, PixelFormats.Pbgra32);
            bitmap.Render(element);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using (var output = File.Create(file)) encoder.Save(output);
        }

        private static void Assert(bool condition, string message)
        {
            if (!condition) throw new Exception("Widget test failed: " + message);
        }
    }
}

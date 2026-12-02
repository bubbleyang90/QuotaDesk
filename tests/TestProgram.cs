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
    internal static class TestProgram
    {
        [STAThread]
        public static int Main()
        {
            try
            {
                string dir = Path.Combine(Path.GetTempPath(), "QuotaDesk-QA-" + Guid.NewGuid().ToString("N"));
                string images = Environment.GetEnvironmentVariable("QUOTADESK_TEST_RENDER_DIR") ?? dir;
                Directory.CreateDirectory(images);
                StoreTests.Run(Path.Combine(dir, "storage"));
                TileLayoutTests.Run(Path.Combine(dir, "tile-preferences"));
                AdapterTests.Run();
                QuotaDetailModelTests.Run();
                SystemWidgetTests.Run();
                NetworkAdapterClassifierTests.Run();
                FeedWidgetTests.Run();
                ArticlePageTests.Run();
                FeedCollectionTests.Run(Path.Combine(dir, "subscriptions"));
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources = (ResourceDictionary)Ui.LoadXaml("Skin.xaml");
                Palette.Install(app, false);
                ThemeEditorTests.Run(images);
                ResidentTests.Run();
                ResizeTests.Run(images);
                WidgetHubViewTests.Run(images);
                BoardDragTests.Run(Path.Combine(dir, "board-drag"));
                WidgetDetailTests.Run(images);
                SystemDetailsViewTests.Run(images);
                QuotaDetailViewTests.Run(images);
                WidgetManagerTests.Run(Path.Combine(dir, "widget-manager"));
                TestDashboardTileMenus(Path.Combine(dir, "tile-menus"));
                TestFitQuota(Path.Combine(dir, "fit-quota"));
                WidgetViewTests.Run(images);
                string darkImages = Path.Combine(images, "nord");
                Directory.CreateDirectory(darkImages);
                Palette.Install(app, true);
                WidgetViewTests.Run(darkImages);
                WidgetHubViewTests.Run(darkImages);
                Palette.Install(app, false);
                TestLoginShortcut(Path.Combine(dir, "login"));
                var prefs = new Preferences();
                using (var view = new Dashboard(new Store(Path.Combine(dir, "empty")), prefs, false))
                {
                    Assert(view.Window.WindowStyle == WindowStyle.None && !view.Window.ShowInTaskbar &&
                        view.Window.Width == Math.Min(620, WidgetPlacement.WorkArea(view.Window, null).Width), "Starts in compact window with room for paired cards");
                    using (var shortcuts = new System.Windows.Forms.ToolStripMenuItem())
                    {
                        view.FillWidgetMenu(shortcuts); view.FillWidgetMenu(shortcuts);
                        Assert(shortcuts.Enabled && shortcuts.DropDownItems.Count == WidgetCatalog.Enabled(prefs).Count &&
                            shortcuts.DropDownItems[0].Text.StartsWith(WidgetCatalog.Title("feed")), "Tray menu lists each chosen widget once in user order");
                    }
                    Click(WidgetButton(view.Window, "打开额度小窗"));
                    Click(WidgetButton(view.Window, "切换到" + Palette.DarkName));
                    Assert(Palette.IsDark && new Store(Path.Combine(dir, "empty")).Load().DarkPalette, "Widget switches and persists the dark palette");
                    Click(WidgetButton(view.Window, "切换到" + Palette.LightName));
                    Assert(!Palette.IsDark && !new Store(Path.Combine(dir, "empty")).Load().DarkPalette, "Widget switches back to light");
                    Click(WidgetButton(view.Window, "打开完整账户面板"));
                    var body = (StackPanel)view.Window.FindName("Body");
                    var tabs = (StackPanel)view.Window.FindName("Tabs");
                    Assert(body.Children.OfType<Button>().Count() == 5, "Five requested quick-add sources");
                    Assert(!((Button)view.Window.FindName("Refresh")).IsEnabled, "No accounts to refresh");
                    Render(view.Window, Path.Combine(images, "empty.png"));
                    Click((Button)tabs.Children[2]);
                    Assert(body.Children.OfType<Button>().Any(b => b.ToolTip.ToString().Contains("钱包")), "API filter includes wallet");
                    Click((Button)view.Window.FindName("WidgetMode"));
                    Assert(view.Window.WindowStyle == WindowStyle.None && !view.Window.ShowInTaskbar, "Expanded panel returns to the widget");
                    view.Window.Close();
                }
                prefs.Accounts.Add(new Account { Id = "deep", Provider = "deepseek", Name = "DeepSeek",
                    Last = new Snapshot { Metrics = new List<Metric> { new Metric { Label = "账户余额", Unit = "CNY", Value = 48.761m } } } });
                prefs.Accounts.Add(new Account { Id = "go", Provider = "opencode-go", Name = "OpenCode Go",
                    Last = new Snapshot { Metrics = new List<Metric> { new Metric { Label = "5 小时剩余", Unit = "%", Value = 72, Limit = 100,
                        ResetUtc = DateTime.UtcNow.AddHours(2) }, new Metric { Label = "本周剩余", Value = 0, Unit = "%", Limit = 100 } } } });
                prefs.Accounts.Add(new Account { Id = "manual", Provider = "chatgpt-manual", Name = "ChatGPT · 网页聊天",
                    Last = new Snapshot { Metrics = new List<Metric> { new Metric { Label = "套餐剩余", Unit = "条", Value = 12, Limit = 20 } } } });
                using (var view = new Dashboard(new Store(Path.Combine(dir, "cards")), prefs, false))
                {
                    Click(WidgetButton(view.Window, "打开额度小窗"));
                    Click(WidgetButton(view.Window, "查看 OpenCode Go 的额度明细"));
                    var body = (StackPanel)view.Window.FindName("Body");
                    Assert(body.Children.OfType<Border>().Any(b => b.Tag == prefs.Accounts[1]), "Selecting a widget row opens the corresponding provider");
                    var tabs = (StackPanel)view.Window.FindName("Tabs");
                    Assert(body.Children.OfType<Border>().Count() == 3, "All account cards");
                    Assert(((Button)view.Window.FindName("Refresh")).IsEnabled, "Automatic accounts refreshable");
                    Render(view.Window, Path.Combine(images, "cards.png"));
                    Click((Button)tabs.Children[1]);
                    Assert(body.Children.OfType<Border>().Count() == 2, "Plan filter");
                    Click((Button)tabs.Children[2]);
                    Assert(body.Children.OfType<Border>().Count() == 1, "API filter");
                    view.Window.Close();
                }
                Console.WriteLine("PASS: RSS/Atom feeds, live system widgets, widget manager and reading views, encrypted storage, quota adapters, native resize, tray and login. Rendered in " + images);
                return 0;
            }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        private static void Click(Button b) { b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); }
        private static void PickWidth(Button tile, string option)
        {
            var item = tile.ContextMenu.Items.OfType<MenuItem>().Single(i => (string)i.Header == option);
            item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        }

        private static void TestDashboardTileMenus(string directory)
        {
            var store = new Store(directory);
            var prefs = store.Load(); prefs.WidgetWidth = 750; prefs.WidgetHeight = 510;
            prefs.Accounts.Add(new Account { Id = "unavailable", Provider = "manual-api", Name = "待读取账户" });
            prefs.Accounts.Add(new Account { Id = "cpu", Provider = "manual-plan", Name = "测试账户", Last = new Snapshot {
                Metrics = new List<Metric> { new Metric { Label = "剩余次数", Value = 30, Unit = "次" } } } });
            store.Save(prefs);
            Assert(WidgetCatalog.Quotas(prefs, new Dictionary<string, string>()).Detail.StartsWith("测试账户"),
                "Quota preview leads with accounts with a usable balance");
            using (var view = new Dashboard(store, prefs, false))
            {
                PickWidth(WidgetButton(view.Window, "查看系统状态"), "独占一行");
                PickWidth(WidgetButton(view.Window, "AI 额度卡片布局"), "半行并排");
                Click(WidgetButton(view.Window, "打开额度小窗"));
                PickWidth(WidgetButton(view.Window, "查看 测试账户 的额度明细"), "独占一行");
                var saved = new Store(directory).Load();
                Assert(TileLayout.WidgetFull(saved, "system") && !TileLayout.WidgetFull(saved, "quota") && TileLayout.AccountFull(saved, "cpu"),
                    "Both card menus persist widths in the normal dashboard");
                PickWidth(WidgetButton(view.Window, "查看 测试账户 的额度明细"), "半行并排");
                view.Window.Close();
            }
            var reloaded = new Store(directory).Load();
            using (var reopened = new Dashboard(new Store(directory), reloaded, false))
            {
                var system = WidgetButton(reopened.Window, "查看系统状态");
                var clock = WidgetButton(reopened.Window, "查看世界时钟");
                Assert(system.ActualWidth > 1.8 * clock.ActualWidth && !TileLayout.AccountFull(reloaded, "cpu"),
                    "Reopened dashboard applies widget width independently from the same-named account width");
                reopened.Window.Close();
            }
        }
        private static void TestFitQuota(string directory)
        {
            var store = new Store(directory);
            var prefs = store.Load(); prefs.WidgetWidth = 790; prefs.WidgetHeight = 500;
            prefs.Accounts.Add(new Account { Id = "sample", Provider = "codex", Name = "Codex",
                Last = new Snapshot { Metrics = new List<Metric> { new Metric { Label = "本周剩余", Value = 20, Unit = "%", Limit = 100 } } } });
            using (var view = new Dashboard(store, prefs, false))
            {
                var window = view.Window;
                window.Opacity = 0; window.Topmost = false; window.ShowActivated = false; window.Show();
                Click(WidgetButton(window, "打开额度小窗"));
                window.UpdateLayout();
                double width = window.Width;
                Click(WidgetButton(window, "按内容调整窗口高度")); window.UpdateLayout();
                Assert(window.Width == width && window.Height >= window.MinHeight && window.Height < 440 &&
                    Math.Abs(store.Load().WidgetHeight.Value - window.Height) < 1, "Fit action removes unused vertical space while preserving width and remembering height");
                window.Close();
            }
        }
        private static Button WidgetButton(Window window, string name)
        {
            var root = (FrameworkElement)window.Content;
            var size = new Size(window.Width, window.Height);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            return Buttons(root).Single(b => AutomationProperties.GetName(b) == name);
        }
        private static IEnumerable<Button> Buttons(DependencyObject node)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            {
                var child = VisualTreeHelper.GetChild(node, i);
                if (child is Button) yield return (Button)child;
                foreach (var button in Buttons(child)) yield return button;
            }
        }
        private static void TestLoginShortcut(string folder)
        {
            var startup = new LoginStartup(folder, typeof(TestProgram).Assembly.Location);
            Assert(!startup.Enabled, "Login shortcut is opt-in");
            startup.SetEnabled(true);
            Assert(startup.Enabled, "Actual shortcut saved in isolated test folder");
            var path = Directory.GetFiles(folder, "*.lnk").Single();
            string link = System.Text.Encoding.Unicode.GetString(File.ReadAllBytes(path));
            Assert(link.Contains("--background"), "Login opens in background");
            startup.SetEnabled(false);
            Assert(!startup.Enabled, "Optional login shortcut removed");
        }
        private static void Assert(bool value, string message) { if (!value) throw new Exception(message); }
        private static void Render(Window window, string path)
        {
            var root = (FrameworkElement)window.Content;
            var size = new Size(464, 600);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            var target = new RenderTargetBitmap(464, 600, 96, 96, PixelFormats.Pbgra32);
            target.Render(root);
            var png = new PngBitmapEncoder(); png.Frames.Add(BitmapFrame.Create(target));
            using (var output = File.Create(path)) png.Save(output);
        }
    }
}

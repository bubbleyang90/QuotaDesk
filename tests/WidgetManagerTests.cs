using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

namespace QuotaDesk
{
    internal static class WidgetManagerTests
    {
        public static void Run(string dir)
        {
            var store = new Store(dir);
            var prefs = store.Load();
            prefs.Accounts.Add(new Account { Id = "keep", Provider = "manual-api", Name = "保留原账户",
                ManualRemaining = 45.67m, ManualUnit = "CNY" });
            prefs.Accounts.Add(new Account { Id = "second", Provider = "deepseek", Name = "独立账户", Secret = "fixture-secret-not-for-display" });
            prefs.DarkPalette = true;
            prefs.IntervalMinutes = 30;
            prefs.ReadArticles = new List<string> { "existing-read-marker" };
            prefs.Widgets = new List<string> { "quota", "feed", "clock" };
            prefs.FeedSources = new List<string> { "https://old.example.invalid/rss" };
            store.Save(prefs);
            string quota = TileLayout.WidgetKey("quota"), system = TileLayout.WidgetKey("system");
            string firstAccount = TileLayout.AccountKey("keep"), secondAccount = TileLayout.AccountKey("second");
            bool quotaFull = !TileLayout.WidgetFull(prefs, "quota"), systemFull = !TileLayout.WidgetFull(prefs, "system");
            bool accountFull = !TileLayout.AccountFull(prefs, "keep"), otherFull = TileLayout.AccountFull(prefs, "second");

            var owner = new Window { ShowInTaskbar = false, ShowActivated = false, Opacity = 0,
                WindowStartupLocation = WindowStartupLocation.Manual, Left = -30000, Top = -30000,
                Width = 2, Height = 2 };
            new WindowInteropHelper(owner).EnsureHandle();
            try
            {
                int writes = 0;
                bool accepted = Edit(owner, prefs, delegate { store.Save(prefs); writes++; return true; }, dialog => {
                    Assert(prefs.TileWidths == null && WidthChoice(dialog, quota, !quotaFull).IsChecked == true,
                        "missing width map uses the existing layout default");
                    Assert(Controls(dialog).OfType<TextBlock>().Any(t => t.Text == "保留原账户"), "account identified by display name");
                    Assert(!Controls(dialog).OfType<TextBlock>().Any(t => t.Text.Contains("fixture-secret")) &&
                        !Controls(dialog).Any(t => AutomationProperties.GetName(t).Contains("fixture-secret")), "credential absent from account controls");
                    Toggle(dialog, "quota").IsChecked = false;
                    Toggle(dialog, "system").IsChecked = true;
                    WidthChoice(dialog, quota, quotaFull).IsChecked = true;
                    WidthChoice(dialog, system, systemFull).IsChecked = true;
                    WidthChoice(dialog, firstAccount, accountFull).IsChecked = true;
                    Click(dialog, "上移" + WidgetCatalog.Title("clock"));
                    Click(dialog, "下移" + WidgetCatalog.Title("feed"));
                    Assert(WidthChoice(dialog, quota, quotaFull).IsChecked == true &&
                        WidthChoice(dialog, system, systemFull).IsChecked == true, "reordering preserves pending width choices");
                    Click(dialog, "保存组件设置");
                });
                Assert(accepted && writes == 1, "save once");

                string[] expectedOrder = { "clock", "system", "feed" };
                string[] expectedSources = { "https://old.example.invalid/rss" };
                var nextStore = new Store(dir);
                var next = nextStore.Load();
                Assert(next.Widgets.SequenceEqual(expectedOrder) && next.FeedSources.SequenceEqual(expectedSources), "persist reordered widgets and normalized sources");
                Assert(TileLayout.WidgetFull(next, "quota") == quotaFull && TileLayout.WidgetFull(next, "system") == systemFull &&
                    TileLayout.AccountFull(next, "keep") == accountFull && TileLayout.AccountFull(next, "second") == otherFull,
                    "hidden and visible widgets and independent account widths saved");
                AssertUnrelated(next);
                accepted = Edit(owner, next, delegate { nextStore.Save(next); writes++; return true; }, dialog => {
                    Assert(EnabledTitles(dialog).SequenceEqual(expectedOrder.Select(WidgetCatalog.Title)), "reopened widget order and selection");
                    Assert(Toggle(dialog, "quota").IsChecked == false, "reopened disabled account widget");
                    Assert(WidthChoice(dialog, quota, quotaFull).IsChecked == true && WidthChoice(dialog, firstAccount, accountFull).IsChecked == true &&
                        WidthChoice(dialog, secondAccount, otherFull).IsChecked == true, "reopened width choices");
                    Toggle(dialog, "quota").IsChecked = true;
                    Assert(WidthChoice(dialog, quota, quotaFull).IsChecked == true, "re-enabled widget retains its selected width");
                    Toggle(dialog, "quota").IsChecked = false;
                    Assert(Controls(dialog).OfType<Button>().Any(b => AutomationProperties.GetName(b) == "打开 RSS 阅读器"),
                        "subscription management is available in the reader");
                    Click(dialog, "保存组件设置");
                });
                Assert(accepted && writes == 2, "widget preferences saved independently of sources");

                var finalStore = new Store(dir);
                var final = finalStore.Load();
                string path = Path.Combine(dir, "settings.json");
                byte[] before = File.ReadAllBytes(path);
                bool canceled = !Edit(owner, final, delegate { finalStore.Save(final); writes++; return true; }, dialog => {
                    Toggle(dialog, "feed").IsChecked = false;
                    WidthChoice(dialog, firstAccount, !accountFull).IsChecked = true;
                    WidthChoice(dialog, quota, !quotaFull).IsChecked = true;
                    Click(dialog, "下移" + WidgetCatalog.Title("clock"));
                    Click(dialog, "取消更改");
                });
                Assert(canceled && writes == 2 && before.SequenceEqual(File.ReadAllBytes(path)), "cancel leaves the encrypted file byte-for-byte unchanged");
                Assert(final.FeedSources.SequenceEqual(expectedSources) && final.Widgets.SequenceEqual(expectedOrder), "cancel also preserves in-memory state");
                Assert(TileLayout.WidgetFull(final, "quota") == quotaFull && TileLayout.AccountFull(final, "keep") == accountFull,
                    "cancel leaves in-memory widths intact");
                AssertUnrelated(finalStore.Load());

                var unchangedWidths = final.TileWidths;
                Edit(owner, final, delegate {
                    Assert(TileLayout.AccountFull(final, "keep") == !accountFull && TileLayout.WidgetFull(final, "system") == !systemFull,
                        "save callback sees the proposed width changes");
                    return false;
                }, dialog => {
                    Toggle(dialog, "system").IsChecked = false;
                    WidthChoice(dialog, firstAccount, !accountFull).IsChecked = true;
                    WidthChoice(dialog, system, !systemFull).IsChecked = true;
                    Click(dialog, "保存组件设置");
                    Assert(dialog.IsVisible && final.FeedSources.SequenceEqual(expectedSources) && final.Widgets.SequenceEqual(expectedOrder), "failed save restores both preferences");
                    Assert(ReferenceEquals(unchangedWidths, final.TileWidths) && TileLayout.AccountFull(final, "keep") == accountFull &&
                        TileLayout.WidgetFull(final, "system") == systemFull, "failed save restores previous width map without modifying it");
                    Click(dialog, "取消更改");
                });
            }
            finally { owner.Close(); }
        }

        private static bool Edit(Window owner, Preferences prefs, Func<bool> save, Action<Window> act)
        {
            var manager = new WidgetManager(owner, prefs, save, delegate { });
            var dialog = owner.OwnedWindows.OfType<Window>().Single();
            dialog.Opacity = 0;
            dialog.WindowStartupLocation = WindowStartupLocation.Manual;
            dialog.Left = -30000;
            dialog.Top = -30000;

            Exception failure = null;
            dialog.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, new Action(delegate {
                try { act(dialog); } catch (Exception ex) { failure = ex; }
                finally { if (dialog.IsVisible) dialog.DialogResult = false; }
            }));
            bool accepted = manager.Show();
            if (failure != null) throw new Exception("Widget manager interaction failed.", failure);
            return accepted;
        }

        private static void AssertUnrelated(Preferences prefs)
        {
            var account = prefs.Accounts.Single(a => a.Id == "keep");
            Assert(prefs.Accounts.Count == 2 && account.Name == "保留原账户" && account.ManualRemaining == 45.67m &&
                account.ManualUnit == "CNY" && prefs.DarkPalette && prefs.IntervalMinutes == 30 &&
                prefs.ReadArticles.SequenceEqual(new[] { "existing-read-marker" }), "accounts, reading history and unrelated preferences preserved");
        }

        private static IEnumerable<DependencyObject> Controls(DependencyObject root)
        {
            yield return root;
            foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
                foreach (var nested in Controls(child)) yield return nested;
        }

        private static RadioButton WidthChoice(Window dialog, string key, bool full)
        {
            return Controls(dialog).OfType<RadioButton>().Single(b => AutomationProperties.GetAutomationId(b) == key + (full ? "/full" : "/half"));
        }
        private static CheckBox Toggle(Window dialog, string id)
        {
            return Controls(dialog).OfType<CheckBox>().Single(c => Equals(c.Content, WidgetCatalog.Title(id)));
        }

        private static IEnumerable<string> EnabledTitles(Window dialog)
        {
            return Controls(dialog).OfType<CheckBox>().Where(c => c.IsChecked == true).Select(c => (string)c.Content);
        }

        private static void Click(Window dialog, string name)
        {
            var button = Controls(dialog).OfType<Button>().Single(b => AutomationProperties.GetName(b) == name);
            Assert(button.IsEnabled, "enabled command " + name);
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button));
        }

        private static void Assert(bool ok, string check)
        {
            if (!ok) throw new Exception("Widget manager test failed: " + check);
        }
    }
}

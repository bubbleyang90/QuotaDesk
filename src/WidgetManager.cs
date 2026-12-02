using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaDesk
{
    internal sealed class WidgetManager
    {
        private readonly Window window;
        private readonly Preferences prefs;
        private readonly List<string> order;
        private readonly HashSet<string> enabled;
        private readonly Dictionary<string, bool> widthEdits = new Dictionary<string, bool>(StringComparer.Ordinal);
        private readonly StackPanel rows = new StackPanel();
        private readonly Func<bool> savePreferences;

        public WidgetManager(Window owner, Preferences prefs, Func<bool> save, Action openReader = null)
        {
            this.prefs = prefs; savePreferences = save;
            var initial = WidgetCatalog.Enabled(prefs);
            order = initial.Concat(WidgetCatalog.All.Except(initial)).ToList();
            enabled = new HashSet<string>(initial);
            window = new Window { Title = "管理组件", Owner = owner, ShowInTaskbar = false,
                Width = Math.Min(486, SystemParameters.WorkArea.Width), Height = Math.Min(642, SystemParameters.WorkArea.Height),
                MinWidth = Math.Min(375, SystemParameters.WorkArea.Width), MinHeight = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Palette.Brush("Canvas"), Foreground = Ui.Ink, FontFamily = owner.FontFamily,
                UseLayoutRounding = true };
            window.SourceInitialized += delegate { Palette.ApplyChrome(window); };
            var layout = new DockPanel();
            var bottom = new DockPanel { Margin = new Thickness(16, 8, 16, 10) };
            var apply = Ui.Button("保存", "保存组件设置", delegate { Commit(); });
            apply.Background = Palette.Brush("Primary"); apply.Foreground = Palette.Brush("OnPrimary");
            apply.MinWidth = 62; apply.IsDefault = true; DockPanel.SetDock(apply, Dock.Right); bottom.Children.Add(apply);
            var cancel = Ui.Button("取消", "取消更改", delegate { window.DialogResult = false; });
            cancel.IsCancel = true; cancel.Margin = new Thickness(0, 0, 5, 0);
            DockPanel.SetDock(cancel, Dock.Right); bottom.Children.Add(cancel);
            DockPanel.SetDock(bottom, Dock.Bottom); layout.Children.Add(bottom);
            var page = new StackPanel { Margin = new Thickness(20, 15, 20, 10) };
            if (openReader != null)
            {
                var reader = Ui.Button("打开 RSS 阅读器 ↗", "打开 RSS 阅读器", delegate { openReader(); });
                reader.HorizontalAlignment = HorizontalAlignment.Left;
                page.Children.Add(reader);
            }
            var heading = Ui.Text("看板组件", 18, Ui.Ink, true);
            heading.Margin = new Thickness(0, 17, 0, 2); page.Children.Add(heading);
            page.Children.Add(Ui.Text("勾选要显示的组件，用箭头调整阅读顺序。", 12, Ui.Quiet, false));
            rows.Margin = new Thickness(0, 6, 0, 0); page.Children.Add(rows);
            BuildRows();
            AddAccounts(page);
            layout.Children.Add(new ScrollViewer { Content = page, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            window.Content = layout;
        }

        public bool Show() { return window.ShowDialog() == true; }

        private void BuildRows()
        {
            rows.Children.Clear();
            for (int i = 0; i < order.Count; i++)
            {
                string id = order[i];
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var down = MoveButton(id, 1); down.IsEnabled = i < order.Count - 1;
                DockPanel.SetDock(down, Dock.Right); row.Children.Add(down);
                var up = MoveButton(id, -1); up.IsEnabled = i > 0;
                DockPanel.SetDock(up, Dock.Right); row.Children.Add(up);
                var width = WidthOptions(TileLayout.WidgetKey(id), WidgetCatalog.Title(id), TileLayout.WidgetFull(prefs, id));
                DockPanel.SetDock(width, Dock.Right); row.Children.Add(width);
                var toggle = new CheckBox { Content = WidgetCatalog.Title(id), IsChecked = enabled.Contains(id),
                    Foreground = Ui.Ink, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(4, 1, 0, 1) };
                toggle.Checked += delegate { enabled.Add(id); }; toggle.Unchecked += delegate { enabled.Remove(id); };
                row.Children.Add(toggle);
                rows.Children.Add(row);
            }
        }

        private void AddAccounts(Panel page)
        {
            var accounts = prefs.Accounts.Where(a => a != null && !string.IsNullOrWhiteSpace(a.Id)).ToList();
            if (accounts.Count == 0) return;
            var entries = new StackPanel { Margin = new Thickness(0, 5, 0, 0) };
            foreach (var account in accounts)
            {
                var provider = Catalog.Find(account.Provider);
                string name = string.IsNullOrWhiteSpace(account.Name) ? (provider == null ? "未命名账户" : provider.Name) : account.Name;
                var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
                var width = WidthOptions(TileLayout.AccountKey(account.Id), name, TileLayout.AccountFull(prefs, account.Id));
                DockPanel.SetDock(width, Dock.Right); row.Children.Add(width);
                var label = Ui.Text(name, 13, Ui.Ink, false);
                label.Margin = new Thickness(3, 0, 8, 0);
                label.TextWrapping = TextWrapping.NoWrap; label.TextTrimming = TextTrimming.CharacterEllipsis;
                label.ToolTip = name;
                row.Children.Add(label); entries.Children.Add(row);
            }
            var group = new Expander { Header = Ui.Text("账户额度卡（" + accounts.Count + "）", 16, Ui.Ink, true),
                Foreground = Ui.Ink, Content = entries, IsExpanded = accounts.Count <= 4,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 12, 0, 0) };
            AutomationProperties.SetName(group, "账户额度卡宽度");
            page.Children.Add(group);
        }

        private StackPanel WidthOptions(string key, string title, bool originalFull)
        {
            var choices = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 0, 4, 0) };
            bool selected;
            if (!widthEdits.TryGetValue(key, out selected)) selected = originalFull;
            foreach (bool full in new[] { true, false })
            {
                string label = full ? "独占一行" : "半行并排";
                var option = new RadioButton { Content = label, Foreground = Ui.Ink, MinHeight = 26, IsChecked = selected == full,
                    Margin = new Thickness(0, 0, 7, 0), VerticalContentAlignment = VerticalAlignment.Center };
                AutomationProperties.SetName(option, title + " · " + label);
                AutomationProperties.SetAutomationId(option, key + (full ? "/full" : "/half"));
                option.Checked += delegate {
                    if (full == originalFull) widthEdits.Remove(key);
                    else widthEdits[key] = full;
                };
                choices.Children.Add(option);
            }
            return choices;
        }

        private Button MoveButton(string id, int shift)
        {
            var button = Ui.Button(shift < 0 ? "↑" : "↓", (shift < 0 ? "上移" : "下移") + WidgetCatalog.Title(id), delegate {
                int from = order.IndexOf(id), to = from + shift;
                if (to < 0 || to >= order.Count) return;
                order.RemoveAt(from); order.Insert(to, id); BuildRows();
                var row = (DockPanel)rows.Children[to];
                var next = (Button)row.Children[shift < 0 ? 1 : 0];
                (next.IsEnabled ? next : (Control)row.Children.OfType<CheckBox>().Single()).Focus();
            });
            button.MinWidth = 32; button.Padding = new Thickness(5, 1, 5, 1); return button;
        }

        private void Commit()
        {
            var previousWidgets = prefs.Widgets;
            var previousWidths = prefs.TileWidths;
            var widths = previousWidths;
            foreach (var edit in widthEdits) widths = TileLayout.WithWidth(widths, edit.Key, edit.Value);
            prefs.Widgets = order.Where(enabled.Contains).ToList();
            prefs.TileWidths = widths;
            bool saved = false;
            try { saved = savePreferences(); }
            finally
            {
                if (!saved) { prefs.Widgets = previousWidgets; prefs.TileWidths = previousWidths; }
            }
            if (saved) window.DialogResult = true;
        }
    }
}

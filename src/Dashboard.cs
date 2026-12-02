using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace QuotaDesk
{
    internal sealed partial class Dashboard : IDisposable
    {
        internal readonly Window Window;
        private readonly Store store;
        private readonly Preferences prefs;
        private readonly StackPanel tabs, body;
        private readonly Button refresh;
        private readonly TextBlock status;
        private readonly FrameworkElement fullPanel;
        private readonly ScrollViewer fullScroll;
        private readonly Resident resident;
        private readonly double panelWidth, panelHeight;
        private readonly double panelMinWidth, panelMinHeight;
        private readonly WindowStyle panelStyle;
        private readonly ResizeMode panelResize;
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly HashSet<Account> active = new HashSet<Account>();
        private readonly HashSet<string> expanded = new HashSet<string>();
        private readonly Dictionary<string, string> errors = new Dictionary<string, string>();
        private readonly WidgetView.LayoutState quotaLayout = new WidgetView.LayoutState();
        private readonly Forms.NotifyIcon tray;
        private readonly System.Drawing.Icon icon;
        private int filter;
        private bool exiting, started, compact, previousSaveFailed;
        private bool placingQueued, inMoveSize, nativeMoving, nativeSizing;
        private Rect gestureStart;
        private HwndSource nativeSource;
        private double autoHeight;
        private const double WidgetMinWidth = 216, WidgetMinHeight = 128;
        private static readonly int[] Intervals = { 0, 5, 15, 30, 60 };

        public Dashboard(Store store, Preferences prefs, bool enableTray)
        {
            this.store = store; this.prefs = prefs;
            Palette.Install(Application.Current, prefs.DarkPalette);
            Window = (Window)Ui.LoadXaml("Panel.xaml");
            resident = new Resident(Window, enableTray);
            fullPanel = (FrameworkElement)Window.Content;
            fullScroll = (ScrollViewer)Window.FindName("Scroll");
            panelStyle = Window.WindowStyle; panelResize = Window.ResizeMode;
            panelMinHeight = Window.MinHeight; panelMinWidth = Window.MinWidth;
            Window.Topmost = prefs.Topmost;
            panelHeight = Window.Height;
            panelWidth = Window.Width;
            using (var stream = typeof(Dashboard).Assembly.GetManifestResourceStream("QuotaDesk.ico"))
                icon = new System.Drawing.Icon(stream);
            Window.Icon = System.Windows.Interop.Imaging.CreateBitmapSourceFromHIcon(icon.Handle, Int32Rect.Empty, System.Windows.Media.Imaging.BitmapSizeOptions.FromEmptyOptions());
            tabs = (StackPanel)Window.FindName("Tabs"); body = (StackPanel)Window.FindName("Body");
            refresh = (Button)Window.FindName("Refresh"); status = (TextBlock)Window.FindName("Status");
            ((Button)Window.FindName("Add")).Click += delegate { Edit(null, filter == 1 ? Catalog.Find("minimax-intl") : Catalog.All[0]); };
            ((Button)Window.FindName("Settings")).Click += delegate(object sender, RoutedEventArgs e) { Settings((Button)sender); };
            ((Button)Window.FindName("WidgetMode")).Click += delegate { ShowHub(); };
            refresh.Click += async delegate { await RefreshAll(); };
            timer.Tick += async delegate { await RefreshAll(); };
            if (!Intervals.Contains(prefs.IntervalMinutes)) prefs.IntervalMinutes = 15;
            if (enableTray)
            {
                tray = new Forms.NotifyIcon { Text = "额度台 · Quota Desk", Icon = icon };
                var menu = new Forms.ContextMenuStrip();
                menu.Items.Add("打开桌面看板", null, delegate { Open(); });
                var widgetMenu = new Forms.ToolStripMenuItem("查看组件");
                menu.Items.Add(widgetMenu);
                menu.Opening += delegate { FillWidgetMenu(widgetMenu); };
                menu.Items.Add("账户面板", null, delegate { Reveal(false); });
                menu.Items.Add("管理组件", null, delegate { Open(); if (Window.IsEnabled) ManageWidgets(); });
                menu.Items.Add("立即刷新", null, async delegate { await RefreshAll(); });
                menu.Items.Add(new Forms.ToolStripSeparator());
                menu.Items.Add("退出额度台", null, delegate { Exit(); });
                tray.ContextMenuStrip = menu;
                tray.MouseClick += delegate(object sender, Forms.MouseEventArgs e) { if (e.Button == Forms.MouseButtons.Left) Open(); };
                tray.Visible = true;
            }
            Window.SourceInitialized += SourceInitialized;
            Window.DpiChanged += delegate { QueuePlacement(); };
            InitializeWidgets();
            SwitchView(true);
        }

        private bool Automatic(Account a)
        {
            var p = Catalog.Find(a.Provider);
            return p != null && !p.Manual;
        }

        private void SetTimer()
        {
            timer.Stop();
            if (prefs.IntervalMinutes > 0)
            {
                timer.Interval = TimeSpan.FromMinutes(prefs.IntervalMinutes);
                timer.Start();
            }
        }

        public async void Start(bool background)
        {
            if (started) return;
            started = true;
            SetTimer();
            if (!background) Open();
            StartWidgets();
            await RefreshAll();
        }

        public void Open()
        {
            if (Window.IsEnabled) showingQuota = false;
            Reveal(true);
            if (!exiting && Window.IsVisible && Window.IsEnabled) ShowHub();
        }

        private void Reveal(bool small)
        {
            if (exiting) return;
            if (!Window.IsEnabled)
            {
                foreach (Window dialog in Window.OwnedWindows) if (dialog.IsVisible) dialog.Activate();
                return;
            }
            SwitchView(small);
            if (!Window.IsVisible) Render(true);
            resident.Open();
            QueuePlacement();
        }

        private void SwitchView(bool small)
        {
            if (compact == small) return;
            if (Window.WindowState == WindowState.Maximized) Window.WindowState = WindowState.Normal;
            compact = small;
            var area = WidgetPlacement.WorkArea(Window, small ? prefs.WidgetMonitor : null);
            Window.MinWidth = Math.Min(small ? WidgetMinWidth : panelMinWidth, area.Width);
            Window.MinHeight = Math.Min(small ? WidgetMinHeight : panelMinHeight, area.Height);
            Window.ResizeMode = small ? ResizeMode.CanResize : panelResize;
            Window.WindowStyle = small ? WindowStyle.None : panelStyle;
            WindowChrome.SetWindowChrome(Window, small ? new WindowChrome {
                ResizeBorderThickness = new Thickness(6), CaptionHeight = 0, GlassFrameThickness = new Thickness(0),
                CornerRadius = new CornerRadius(0), UseAeroCaptionButtons = false
            } : null);
            Window.WindowStartupLocation = WindowStartupLocation.Manual;
            Window.Width = Extent(small ? prefs.WidgetWidth : prefs.PanelWidth, small ? 620 : panelWidth, Window.MinWidth, area.Width);
            autoHeight = DefaultWidgetHeight();
            Window.Height = Extent(small ? prefs.WidgetHeight : prefs.PanelHeight, small ? autoHeight : panelHeight, Window.MinHeight, area.Height);
            if (!small) Window.Content = fullPanel;
            resident.EnsureToolWindow();
            Palette.ApplyChrome(Window);
            Render();
            QueuePlacement();
            if (started) SetWidgetInterval();
        }

        private static double Extent(double? saved, double fallback, double minimum, double maximum)
        {
            double n = saved.GetValueOrDefault();
            if (double.IsNaN(n) || double.IsInfinity(n) || n <= 0) n = fallback;
            return Math.Max(minimum, Math.Min(maximum, n));
        }

        private double DefaultWidgetHeight()
        {
            if (!showingQuota)
            {
                var tiles = TileLayout.Place(widgetOrder.Count, Window.Width - 2 >= TileLayout.TwoColumnWidth,
                    i => TileLayout.WidgetFull(prefs, widgetOrder[i]));
                int rows = tiles.Length == 0 ? 1 : tiles[tiles.Length - 1].Row + 1;
                return 90 + 105 * Math.Min(6, rows);
            }
            return prefs.Accounts.Count == 0 ? 158 : 80 + 48 * Math.Min(prefs.Accounts.Count, 7);
        }

        private void SourceInitialized(object sender, EventArgs args)
        {
            nativeSource = HwndSource.FromHwnd(new WindowInteropHelper(Window).Handle);
            nativeSource.AddHook(GeometryMessage);
            Palette.ApplyChrome(Window);
            QueuePlacement();
        }

        private IntPtr GeometryMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int enter = 0x0231, exit = 0x0232, sizing = 0x0214, moving = 0x0216;
            if (exiting) return IntPtr.Zero;
            // Recheck work bounds when a monitor is unplugged or the usable area changes (e.g. moving the taskbar).
            if (message == 0x007E || (message == 0x001A && wParam.ToInt64() == 0x002F))
                QueuePlacement();
            if (message == enter)
            {
                inMoveSize = true; nativeMoving = nativeSizing = false;
                gestureStart = WidgetPlacement.Bounds(Window);
            }
            else if (inMoveSize)
            {
                if (message == sizing) nativeSizing = true;
                else if (message == moving) nativeMoving = true;
                else if (message == exit)
                {
                    inMoveSize = false;
                    CommitGeometry();
                }
            }
            return IntPtr.Zero;
        }

        private void CommitGeometry()
        {
            var bounds = WidgetPlacement.Bounds(Window);
            if (Window.WindowState != WindowState.Normal || bounds.IsEmpty || gestureStart.IsEmpty || bounds == gestureStart) return;
            // Moving between DPIs can alter physical size even when the user only dragged the title.
            bool resized = bounds.Size != gestureStart.Size && (nativeSizing || !nativeMoving);
            WidgetPlacement.Place(Window, prefs, false);
            if (resized)
            {
                var finalBounds = WidgetPlacement.Bounds(Window);
                if (finalBounds.IsEmpty) return;
                var size = WidgetPlacement.CurrentSize(Window, finalBounds);
                if (compact) { prefs.WidgetWidth = size.Width; prefs.WidgetHeight = size.Height; }
                else { prefs.PanelWidth = size.Width; prefs.PanelHeight = size.Height; }
            }
            if (compact) WidgetPlacement.Remember(Window, prefs);
            if (compact || resized)
            {
                // A native window callback must not open a modal dialog if another process changed the store.
                try { store.Save(prefs); previousSaveFailed = false; }
                catch (Exception) { previousSaveFailed = true; }
            }
        }

        private void QueuePlacement()
        {
            if (exiting || inMoveSize || placingQueued) return;
            placingQueued = true;
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                placingQueued = false;
                if (!exiting && !inMoveSize && Window.IsVisible && Window.WindowState == WindowState.Normal)
                {
                    resident.EnsureToolWindow();
                    WidgetPlacement.Place(Window, prefs, compact);
                }
            }));
        }

        private void DragWidget()
        {
            if (Mouse.LeftButton != MouseButtonState.Pressed) return;
            Window.DragMove();
        }

        private void ShowDetails(Account account)
        {
            filter = 0;
            expanded.Add(account.Id);
            SwitchView(false);
            Window.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate {
                if (!compact && !exiting)
                {
                    var card = body.Children.OfType<Border>().FirstOrDefault(b => ReferenceEquals(b.Tag, account));
                    if (card != null) { Window.UpdateLayout(); card.BringIntoView(new Rect(0, 0, card.ActualWidth, 42)); }
                }
            }));
        }

        private void Exit()
        {
            exiting = true;
            stop.Cancel();
            resident.CloseForExit();
            Application.Current.Shutdown();
        }

        private Task RefreshAll()
        {
            return Task.WhenAll(prefs.Accounts.Where(Automatic).ToArray().Select(Query).ToArray());
        }

        private async Task Query(Account a)
        {
            if (exiting || !Automatic(a) || !active.Add(a)) return;
            Render();
            string problem = null;
            try
            {
                var next = await Catalog.Fetch(a, stop.Token);
                if (!exiting && prefs.Accounts.Contains(a))
                {
                    a.Last = next;
                    errors.Remove(a.Id);
                    try { store.Save(prefs); previousSaveFailed = false; }
                    catch (Exception) { previousSaveFailed = true; }
                }
            }
            catch (InvalidDataException ex) { problem = ex.Message; }
            catch (OperationCanceledException) { problem = "连接超时，请稍后重试。"; }
            catch (HttpRequestException) { problem = "未能连接厂商，请检查网络或代理。"; }
            catch (Exception) { problem = "未能读取用量，请检查账户配置。"; }
            finally
            {
                active.Remove(a);
                if (!exiting && prefs.Accounts.Contains(a) && problem != null) errors[a.Id] = problem;
                if (!exiting) Render();
            }
        }

        private bool SaveChange()
        {
            try { store.Save(prefs); previousSaveFailed = false; return true; }
            catch (Exception ex)
            {
                MessageBox.Show(Window, "保存失败。 " + ex.Message, "额度台", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        private async void Edit(Account original, Provider initial)
        {
            var changed = AccountEditor.Show(Window, original, initial);
            if (changed == null || exiting) return;
            int index = original == null ? prefs.Accounts.Count : prefs.Accounts.IndexOf(original);
            if (index < 0) return;
            if (original == null) prefs.Accounts.Add(changed); else prefs.Accounts[index] = changed;
            if (!SaveChange())
            {
                if (original == null) prefs.Accounts.Remove(changed); else prefs.Accounts[index] = original;
                return;
            }
            errors.Remove(changed.Id);
            var p = Catalog.Find(changed.Provider);
            if (filter != 0 && p != null && p.Plan != (filter == 1)) filter = 0;
            Render();
            await Query(changed);
        }

        private void Remove(Account account)
        {
            if (MessageBox.Show(Window, "从额度台移除「" + account.Name + "」及其本地记录？", "移除账户",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
            int index = prefs.Accounts.IndexOf(account);
            if (index < 0) return;
            prefs.Accounts.RemoveAt(index);
            var previousWidths = prefs.TileWidths;
            if (previousWidths != null && previousWidths.ContainsKey(TileLayout.AccountKey(account.Id)))
            {
                prefs.TileWidths = new Dictionary<string, int>(previousWidths);
                prefs.TileWidths.Remove(TileLayout.AccountKey(account.Id));
            }
            if (!SaveChange()) { prefs.Accounts.Insert(index, account); prefs.TileWidths = previousWidths; return; }
            errors.Remove(account.Id); expanded.Remove(account.Id);
            Render();
        }

        private static MenuItem Menu(string header, Action action)
        {
            var item = new MenuItem { Header = header };
            item.Click += delegate { action(); };
            return item;
        }

        private static void Popup(Button button, ContextMenu menu)
        {
            menu.PlacementTarget = button; menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        private void Settings(Button button)
        {
            var menu = new ContextMenu();
            menu.Items.Add(Menu("管理组件与订阅源", ManageWidgets));
            var pin = Menu("窗口置顶", TogglePin);
            pin.IsChecked = prefs.Topmost; menu.Items.Add(pin);
            var colors = new MenuItem { Header = "配色" };
            var light = Menu(Palette.LightName, delegate { SetPalette(false); });
            light.IsChecked = !prefs.DarkPalette; colors.Items.Add(light);
            var dark = Menu(Palette.DarkName, delegate { SetPalette(true); });
            dark.IsChecked = prefs.DarkPalette; colors.Items.Add(dark);
            menu.Items.Add(colors);
            var period = new MenuItem { Header = "自动刷新" };
            foreach (int minutes in Intervals)
            {
                int choice = minutes;
                var option = Menu(choice == 0 ? "关闭定时刷新" : choice + " 分钟", delegate {
                    int old = prefs.IntervalMinutes; prefs.IntervalMinutes = choice;
                    if (!SaveChange()) prefs.IntervalMinutes = old;
                    SetTimer(); Render();
                });
                option.IsChecked = choice == prefs.IntervalMinutes;
                period.Items.Add(option);
            }
            menu.Items.Add(period);
            var login = Menu("登录 Windows 后在托盘启动", ToggleStartup);
            try { login.IsChecked = new LoginStartup().Enabled; }
            catch (Exception) { login.IsEnabled = false; }
            menu.Items.Add(login); menu.Items.Add(new Separator());
            menu.Items.Add(Menu("收起到托盘", resident.Hide));
            menu.Items.Add(Menu("退出额度台", Exit));
            Popup(button, menu);
        }

        private void TogglePin()
        {
            prefs.Topmost = !prefs.Topmost;
            if (!SaveChange()) prefs.Topmost = !prefs.Topmost;
            Window.Topmost = prefs.Topmost;
            Render();
        }

        private void SetPalette(bool dark)
        {
            if (dark == prefs.DarkPalette) return;
            prefs.DarkPalette = dark;
            if (!SaveChange()) { prefs.DarkPalette = !dark; return; }
            Palette.Install(Application.Current, dark);
            Palette.ApplyChrome(Window);
            hub = null;
            Render();
        }

        private void ToggleStartup()
        {
            try
            {
                var login = new LoginStartup();
                login.SetEnabled(!login.Enabled);
            }
            catch (Exception)
            {
                MessageBox.Show(Window, "未能更新当前用户启动文件夹中的快捷方式。", "额度台", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private void Options(Button button, Account a)
        {
            var p = Catalog.Find(a.Provider);
            var menu = new ContextMenu();
            if (p != null)
            {
                menu.Items.Add(Menu(p.Manual ? "更新手动记录" : "编辑账户", delegate { Edit(a, p); }));
                if (!p.Manual) menu.Items.Add(Menu("刷新此账户", async delegate { await Query(a); }));
                if (p.Link != null) menu.Items.Add(Menu("打开官方页面", delegate {
                    try { Process.Start(new ProcessStartInfo(p.Link) { UseShellExecute = true }); }
                    catch (Exception) { MessageBox.Show(Window, "请在浏览器中打开 " + p.Link); }
                }));
            }
            menu.Items.Add(Menu("移除账户", delegate { Remove(a); }));
            Popup(button, menu);
        }

        private void Render(bool beforeShowing = false)
        {
            readings["quota"] = WidgetCatalog.Quotas(prefs, errors, active.Contains);
            if (tray != null) tray.Text = TraySummary();
            if (started && !Window.IsVisible && !beforeShowing) return;
            if (compact)
            {
                if (!showingQuota)
                {
                    UpdateHub();
                    Window.Content = hub.Root;
                    FitWidgetHeight();
                    return;
                }
                var old = FindScroll(Window.Content as FrameworkElement);
                double offset = old == null || Window.Content == fullPanel ? 0 : old.VerticalOffset;
                var widget = WidgetView.Build(prefs, a => active.Contains(a), delegate(Account a) {
                    string err; return errors.TryGetValue(a.Id, out err) ? err : null;
                }, ShowDetails, delegate { Edit(null, Catalog.All[0]); }, delegate { SwitchView(false); },
                    async delegate { await RefreshAll(); }, TogglePin, resident.Hide, DragWidget, delegate { SetPalette(!prefs.DarkPalette); }, ShowHub, quotaLayout, FitQuotaToContent,
                    delegate(string id, bool full) { SaveTileWidth(TileLayout.AccountKey(id), full); });
                Window.Content = widget;
                FitWidgetHeight();
                if (offset > 0)
                {
                    var list = FindScroll(widget);
                    if (list != null) list.ScrollToVerticalOffset(offset);
                }
                return;
            }
            tabs.Children.Clear();
            string[] names = { "全部账户", "订阅套餐", "API 额度" };
            for (int i = 0; i < names.Length; i++)
            {
                int mode = i;
                var tab = Ui.Button(names[i], names[i], delegate { filter = mode; Render(); fullScroll.ScrollToTop(); });
                tab.Margin = new Thickness(0, 0, 5, 0); tab.Padding = new Thickness(10, 5, 10, 5);
                tab.Foreground = i == filter ? Ui.Ink : Ui.Quiet;
                if (i == filter) { tab.Background = Ui.TabFill; tab.FontWeight = FontWeights.SemiBold; }
                tabs.Children.Add(tab);
            }
            body.Children.Clear();
            var visible = prefs.Accounts.Where(a => filter == 0 || (Catalog.Find(a.Provider) != null && Catalog.Find(a.Provider).Plan == (filter == 1))).ToList();
            if (visible.Count == 0) Empty();
            else
            {
                var title = Ui.Text(names[filter] + "  ·  " + visible.Count, 14, Ui.Quiet, true);
                title.Margin = new Thickness(1, 0, 0, 11); body.Children.Add(title);
                foreach (Account a in visible)
                {
                    string error; errors.TryGetValue(a.Id, out error);
                    var card = Ui.Card(a, Catalog.Find(a.Provider), active.Contains(a), error, delegate(Button b) { Options(b, a); },
                        expanded.Contains(a.Id), delegate { if (!expanded.Remove(a.Id)) expanded.Add(a.Id); Render(); });
                    card.Tag = a; body.Children.Add(card);
                }
            }
            int automatic = prefs.Accounts.Count(Automatic);
            refresh.IsEnabled = automatic > 0 && prefs.Accounts.Any(a => Automatic(a) && !active.Contains(a));
            status.Text = previousSaveFailed ? "本次读数尚未保存到磁盘" : active.Count > 0 ? "正在读取 " + active.Count + " 个账户…" :
                (prefs.IntervalMinutes == 0 ? "定时刷新已关闭" : "每 " + prefs.IntervalMinutes + " 分钟刷新") +
                (errors.Count > 0 ? "  ·  " + errors.Count + " 个账户需检查" : "");
        }

        private static ScrollViewer FindScroll(DependencyObject root)
        {
            if (root == null) return null;
            var scroll = root as ScrollViewer;
            if (scroll != null) return scroll;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                scroll = FindScroll(VisualTreeHelper.GetChild(root, i));
                if (scroll != null) return scroll;
            }
            return null;
        }

        private string TraySummary()
        {
            string summary = "额度台 · 桌面看板";
            foreach (string id in widgetOrder)
            {
                WidgetReading reading;
                if (!readings.TryGetValue(id, out reading) || string.IsNullOrEmpty(reading.Summary)) continue;
                string value = reading.Summary;
                string label = WidgetCatalog.Title(id) + "  " + value;
                if (summary.Length + label.Length + 1 > 63) break;
                summary += "\n" + label;
            }
            return summary;
        }

        private void Empty()
        {
            var heading = Ui.Text(filter == 0 ? "连接你的第一个账户" : filter == 1 ? "添加订阅套餐" : "添加 API 账户", 20, Ui.Ink, true);
            body.Children.Add(heading);
            var help = Ui.Text("选择数据源，即可配置额度显示方式。", 13, Ui.Quiet, false);
            help.Margin = new Thickness(0, 4, 0, 15); body.Children.Add(help);
            string[] ids = filter == 1 ? new[] { "minimax-intl", "opencode-go", "codex", "chatgpt-manual", "manual-plan" } :
                filter == 2 ? new[] { "deepseek", "minimax-payg", "openrouter", "openrouter-key", "opencode-wallet", "openai-wallet", "manual-api" } :
                new[] { "deepseek", "minimax-intl", "opencode-go", "openrouter", "codex" };
            foreach (string id in ids)
            {
                Provider p = Catalog.Find(id);
                string label = p.Manual ? "手动记录" : id == "codex" ? "本机 Codex 使用窗口" : id == "minimax-intl" ? "国际站套餐剩余配额" :
                    id == "opencode-go" ? "5 小时、周和月额度" : id == "openrouter-key" ? "单把 API Key 的限额" : "API 可用余额";
                var entry = Ui.Button("", "添加 " + p.Name, delegate { Edit(null, p); });
                entry.HorizontalContentAlignment = HorizontalAlignment.Stretch; entry.Padding = new Thickness(12, 9, 12, 9);
                entry.Background = Ui.Surface; entry.BorderBrush = Ui.Line; entry.Margin = new Thickness(0, 0, 0, 6);
                var row = new DockPanel();
                var plus = Ui.Text("＋", 17, Ui.Accent, false); DockPanel.SetDock(plus, Dock.Right); row.Children.Add(plus);
                var badge = Ui.Badge(p); badge.Margin = new Thickness(0, 0, 11, 0); DockPanel.SetDock(badge, Dock.Left); row.Children.Add(badge);
                var detail = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                detail.Children.Add(Ui.Text(p.Name, 14, Ui.Ink, true)); detail.Children.Add(Ui.Text(label, 11, Ui.Quiet, false));
                row.Children.Add(detail); entry.Content = row; body.Children.Add(entry);
            }
        }

        public void Dispose()
        {
            exiting = true; timer.Stop(); widgetTimer.Stop(); stop.Cancel();
            Window.SourceInitialized -= SourceInitialized;
            if (nativeSource != null && !nativeSource.IsDisposed) nativeSource.RemoveHook(GeometryMessage);
            if (tray != null) { tray.Visible = false; tray.ContextMenuStrip.Dispose(); tray.Dispose(); }
            resident.Dispose(); icon.Dispose(); stop.Dispose();
        }
    }
}

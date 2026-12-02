using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace QuotaDesk
{
    internal sealed partial class Dashboard
    {
        private WidgetHubView hub;
        private List<string> widgetOrder;
        private bool showingQuota, sampling;
        private readonly DispatcherTimer widgetTimer = new DispatcherTimer(DispatcherPriority.Background);
        private readonly SystemWidgets system = new SystemWidgets();
        private readonly Dictionary<string, WidgetReading> readings = new Dictionary<string, WidgetReading>();

        private void InitializeWidgets()
        {
            widgetOrder = WidgetCatalog.Enabled(prefs);
            widgetTimer.Tick += delegate { PollWidgets(); };
            Window.IsVisibleChanged += delegate {
                if (!started || exiting) return;
                SetWidgetInterval();
                if (Window.IsVisible) PollWidgets();
            };
        }

        private void StartWidgets()
        {
            SetWidgetInterval();
            PollWidgets();
        }

        private void SetWidgetInterval()
        {
            widgetTimer.Stop();
            bool systemEnabled = widgetOrder.Any(SystemWidgets.Ids.Contains);
            if (!systemEnabled) return;
            widgetTimer.Interval = TimeSpan.FromSeconds(Window.IsVisible && compact && !showingQuota ? 3 : 20);
            widgetTimer.Start();
        }

        private void ShowHub()
        {
            showingQuota = false;
            if (compact) Render(true); else SwitchView(true);
            if (started) { SetWidgetInterval(); PollWidgets(); }
        }

        private void ShowQuotaWidget(string id)
        {
            showingQuota = true;
            if (compact) Render(true); else SwitchView(true);
            if (started) SetWidgetInterval();
        }

        internal void FillWidgetMenu(Forms.ToolStripMenuItem menu)
        {
            foreach (var item in menu.DropDownItems.Cast<Forms.ToolStripItem>().ToArray())
            {
                menu.DropDownItems.Remove(item);
                item.Dispose();
            }
            menu.Enabled = widgetOrder.Count > 0;
            foreach (string id in widgetOrder)
            {
                string selected = id;
                WidgetReading reading;
                string text = WidgetCatalog.Title(id);
                if (readings.TryGetValue(id, out reading) && !string.IsNullOrWhiteSpace(reading.Summary))
                {
                    var value = new System.Globalization.StringInfo(reading.Summary);
                    text += "    " + (value.LengthInTextElements > 32 ? value.SubstringByTextElements(0, 31) + "…" : reading.Summary);
                }
                menu.DropDownItems.Add(text.Replace("&", "&&"), null, delegate {
                    Open();
                    if (Window.IsEnabled && hub != null) hub.Open(selected);
                });
            }
        }

        private void FitWidgetHeight()
        {
            double desired = DefaultWidgetHeight();
            if (inMoveSize || prefs.WidgetHeight.HasValue || autoHeight == desired) return;
            autoHeight = desired;
            var area = WidgetPlacement.WorkArea(Window, prefs.WidgetMonitor);
            Window.Height = Extent(null, desired, Window.MinHeight, area.Height);
            QueuePlacement();
        }

        private void FitQuotaToContent()
        {
            if (!compact || !showingQuota || Window.WindowState != WindowState.Normal) return;
            Window.UpdateLayout();
            var list = FindScroll(Window.Content as FrameworkElement);
            var content = list == null ? null : list.Content as FrameworkElement;
            if (content == null || list.ViewportWidth <= 0) return;
            content.Measure(new Size(list.ViewportWidth, double.PositiveInfinity));
            double controls = Window.ActualHeight - list.ActualHeight;
            double desired = Math.Ceiling(controls + content.DesiredSize.Height + 2);
            var area = WidgetPlacement.WorkArea(Window, prefs.WidgetMonitor);
            double height = Extent(null, desired, Window.MinHeight, area.Height);
            var previous = prefs.WidgetHeight;
            prefs.WidgetHeight = height;
            if (!SaveChange()) { prefs.WidgetHeight = previous; return; }
            Window.Height = height;
            QueuePlacement();
        }

        private void UpdateHub()
        {
            if (hub == null)
            {
                hub = new WidgetHubView(ShowQuotaWidget, ManageWidgets, delegate { SwitchView(false); },
                    DragWidget, resident.Hide);
                hub.OpenReader = LaunchReader;
                hub.Moves.Configure(prefs.ItemOrders, SaveOrder);
                hub.SetFull = delegate(string id, bool full) { SaveTileWidth(TileLayout.WidgetKey(id), full); };
                ApplyHubWidths();
            }
            if (!readings.ContainsKey("feed"))
                readings["feed"] = new WidgetReading { Id = "feed", Summary = "打开 RSS 阅读器" };
            hub.Update(widgetOrder, readings);
        }

        private void ApplyHubWidths()
        {
            if (hub != null) hub.SetTileWidths(WidgetCatalog.All.Where(id => TileLayout.WidgetFull(prefs, id)));
        }

        private bool SaveOrder(string group, List<string> next)
        {
            if (group == "board")
            {
                var previous = prefs.Widgets;
                prefs.Widgets = next;
                if (!SaveChange()) { prefs.Widgets = previous; return false; }
                widgetOrder = next;
                return true;
            }
            var oldOrders = prefs.ItemOrders;
            var updated = oldOrders == null ? new Dictionary<string, List<string>>() :
                new Dictionary<string, List<string>>(oldOrders);
            updated[group] = next;
            prefs.ItemOrders = updated;
            if (SaveChange()) return true;
            prefs.ItemOrders = oldOrders;
            return false;
        }

        private void SaveTileWidth(string key, bool full)
        {
            var previous = prefs.TileWidths;
            prefs.TileWidths = TileLayout.WithWidth(previous, key, full);
            if (!SaveChange()) { prefs.TileWidths = previous; return; }
            ApplyHubWidths();
            Render(true);
        }

        private void ManageWidgets()
        {
            if (!Window.IsEnabled) return;
            var oldOrder = widgetOrder;
            if (!new WidgetManager(Window, prefs, SaveChange, LaunchReader).Show()) return;
            widgetOrder = WidgetCatalog.Enabled(prefs);
            ApplyHubWidths();
            foreach (string id in oldOrder.Except(widgetOrder)) readings.Remove(id);
            ShowHub();
        }

        private async void PollWidgets()
        {
            if (exiting || !started) return;
            if (sampling || !widgetOrder.Any(SystemWidgets.Ids.Contains)) return;
            sampling = true;
            var requested = widgetOrder.ToArray();
            try
            {
                var values = await Task.Run(() => system.Sample(requested));
                if (exiting) return;
                foreach (var pair in values)
                    if (widgetOrder.Contains(pair.Key)) readings[pair.Key] = pair.Value;
                if (Window.IsVisible && compact && !showingQuota) UpdateHub();
                if (tray != null) tray.Text = TraySummary();
            }
            catch (Exception)
            {
                if (exiting) return;
                foreach (var id in requested.Where(i => SystemWidgets.Ids.Contains(i) && widgetOrder.Contains(i)))
                    readings[id] = new WidgetReading { Id = id, Summary = "暂不可用", Failed = true,
                        Status = "采样失败", Detail = "Windows 未能返回系统读数，将在下次采样时重试。" };
                if (Window.IsVisible && compact && !showingQuota) UpdateHub();
            }
            finally { sampling = false; }
        }

        private void LaunchReader()
        {
            try
            {
                PrepareReader(prefs);
                string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "RssReader.exe");
                if (!File.Exists(path)) throw new FileNotFoundException("请将 RssReader.exe 放在额度台所在目录。");
                using (Process.Start(new ProcessStartInfo(path) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(path) })) { }
            }
            catch (Exception ex) { MessageBox.Show(Window, ex.Message, "未能打开 RSS 阅读器", MessageBoxButton.OK, MessageBoxImage.Warning); }
        }

        internal static void PrepareReader(Preferences preferences)
        {
            new ReaderStore().SeedIfMissing(new ReaderSettings { Sources = preferences.FeedSources,
                ReadArticles = preferences.ReadArticles, DarkPalette = preferences.DarkPalette });
        }
    }
}

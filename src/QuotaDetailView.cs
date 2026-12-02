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
    internal sealed class QuotaDetailView : StackPanel
    {
        private readonly Section plans, balances, missing;
        private readonly TileReorder moves;
        private readonly TextBlock empty;
        private readonly Dictionary<string, AccountCard> cards = new Dictionary<string, AccountCard>();
        private List<QuotaAccountDetail> last;
        private DateTime lastDay;
        private DateTime nextReset = DateTime.MaxValue;

        internal QuotaDetailView(TileReorder moves = null)
        {
            this.moves = moves;
            plans = new Section("订阅套餐", "quota/plans", moves);
            balances = new Section("API 额度", "quota/balances", moves);
            missing = new Section("暂无读数", "quota/missing", moves);
            Children.Add(plans); Children.Add(balances); Children.Add(missing);
            empty = Ui.Text("尚未添加额度账户，可在账户面板中添加。", 13, Ui.Quiet, false);
            empty.Margin = new Thickness(2, 9, 2, 12); Children.Add(empty);
        }

        internal void Update(List<QuotaAccountDetail> accounts)
        {
            // System samples update the surrounding board every few seconds.
            // Reuse account and metric controls across both samples and quota refreshes.
            DateTime now = DateTime.UtcNow;
            if (ReferenceEquals(last, accounts) && lastDay == DateTime.Today && now < nextReset) return;
            var focused = IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
            last = accounts; lastDay = DateTime.Today;
            nextReset = accounts.SelectMany(a => a.Metrics).Where(m => m.ResetUtc.HasValue)
                .Select(m => m.ResetUtc.Value.ToUniversalTime()).Where(t => t > now).DefaultIfEmpty(DateTime.MaxValue).Min();
            var grouped = new Dictionary<Section, List<AccountCard>> {
                { plans, new List<AccountCard>() }, { balances, new List<AccountCard>() }, { missing, new List<AccountCard>() }
            };
            var seen = new HashSet<string>();
            for (int index = 0; index < accounts.Count; index++)
            {
                var account = accounts[index];
                string key = account.Id ?? "";
                if (!seen.Add(key))
                {
                    key = "\0" + index.ToString(CultureInfo.InvariantCulture); seen.Add(key);
                }
                AccountCard card;
                if (!cards.TryGetValue(key, out card))
                    cards.Add(key, card = new AccountCard(moves, key == account.Id && !string.IsNullOrWhiteSpace(key) ? key : null));
                var section = account.Metrics.Count == 0 ? missing : account.IsPlan ? plans : balances;
                card.Update(account, section);
                grouped[section].Add(card);
            }
            foreach (var section in grouped) section.Key.Show(section.Value);
            foreach (var obsolete in cards.Keys.Where(k => !seen.Contains(k)).ToList()) cards.Remove(obsolete);
            empty.Visibility = accounts.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (focused != null && !focused.IsKeyboardFocused && IsAncestorOf(focused)) focused.Focus();
        }

        private sealed class Section : StackPanel
        {
            internal readonly string Scope;
            private readonly TileReorder moves;
            private readonly AccountRows items = new AccountRows();
            private readonly TextBlock count = Ui.Text("", 11, Ui.Quiet, false);
            private readonly TextBlock updated = Ui.Text("", 11, Ui.Quiet, false);

            internal Section(string title, string scope, TileReorder moves)
            {
                Scope = scope; this.moves = moves;
                var header = new DockPanel { Margin = new Thickness(1, 4, 1, 5) };
                var name = Ui.Text(title, 12, Ui.Ink, true);
                DockPanel.SetDock(name, Dock.Left); header.Children.Add(name);
                count.Margin = new Thickness(6, 0, 8, 0); DockPanel.SetDock(count, Dock.Left); header.Children.Add(count);
                updated.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(updated, Dock.Right); header.Children.Add(updated);
                header.Children.Add(new Border { Height = 1, VerticalAlignment = VerticalAlignment.Center, Background = Ui.Line });
                Children.Add(header); Children.Add(items);
            }

            internal void Show(List<AccountCard> desired)
            {
                Visibility = desired.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
                count.Text = desired.Count.ToString(CultureInfo.InvariantCulture);
                string common = desired.Count > 1 ? desired[0].SharedStamp : null;
                bool share = common != null && desired.All(c => c.SharedStamp == common);
                updated.Text = share ? common : "";
                updated.Visibility = share ? Visibility.Visible : Visibility.Collapsed;
                foreach (var card in desired) card.ShowTimestamp(!share);
                var orderedIds = desired.Where(c => c.DragId != null).Select(c => c.DragId).ToList();
                PlaceCards(desired, moves == null ? orderedIds : moves.Ordered(Scope, orderedIds));
            }

            internal List<string> VisibleOrder()
            {
                return items.Children.Cast<AccountCard>().Where(c => c.DragId != null).Select(c => c.DragId).ToList();
            }

            internal void Reorder(List<string> order)
            {
                PlaceCards(items.Children.Cast<AccountCard>().ToList(), order);
            }

            private void PlaceCards(List<AccountCard> desired, List<string> order)
            {
                var byId = desired.Where(c => c.DragId != null).ToDictionary(c => c.DragId);
                var sorted = new Queue<AccountCard>(order.Where(byId.ContainsKey).Select(key => byId[key]));
                var focused = items.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
                for (int i = 0; i < desired.Count; i++)
                {
                    // Legacy accounts without an ID keep their source position.
                    var card = desired[i].DragId == null ? desired[i] : sorted.Dequeue();
                    var previous = card.Parent as Panel;
                    if (previous != null && previous != items) previous.Children.Remove(card);
                    WidgetHubView.Place(items, card, i);
                }
                while (items.Children.Count > desired.Count) items.Children.RemoveAt(items.Children.Count - 1);
                items.InvalidateMeasure();
                if (focused != null && !focused.IsKeyboardFocused && items.IsAncestorOf(focused)) focused.Focus();
            }
        }

        // Pack accounts in reading order. A provider with three quota windows gets
        // more room than a single-window provider on the same line.
        private sealed class AccountRows : Panel
        {
            private const double Gap = 5;
            private Rect[] slots = new Rect[0];
            private double measuredWidth;

            protected override Size MeasureOverride(Size available)
            {
                measuredWidth = double.IsInfinity(available.Width) ? 620 : Math.Max(0, available.Width);
                slots = new Rect[Children.Count];
                return new Size(measuredWidth, MeasureRows(measuredWidth));
            }

            private double MeasureRows(double width)
            {
                int first = 0;
                double y = 0;
                while (first < Children.Count)
                {
                    int next = first + 1;
                    double preferred = ((AccountCard)Children[first]).PreferredWidth;
                    while (next < Children.Count)
                    {
                        double candidate = ((AccountCard)Children[next]).PreferredWidth;
                        if (preferred + candidate + Gap * (next - first) > width) break;
                        preferred += candidate; next++;
                    }
                    double usable = Math.Max(0, width - Gap * (next - first - 1));
                    // Short last rows keep their natural footprint on wide screens.
                    double scale = Math.Min(1.55, usable / preferred);
                    double x = 0, height = 0;
                    for (int i = first; i < next; i++)
                    {
                        var card = (AccountCard)Children[i];
                        double right = Math.Min(width, Math.Round(x + card.PreferredWidth * scale));
                        double w = Math.Max(0, right - x);
                        card.Measure(new Size(w, double.PositiveInfinity));
                        slots[i] = new Rect(x, y, w, 0);
                        height = Math.Max(height, card.DesiredSize.Height);
                        x = right + Gap;
                    }
                    for (int i = first; i < next; i++) slots[i].Height = height;
                    y += height + Gap;
                    first = next;
                }
                return Math.Max(0, y - Gap);
            }

            protected override Size ArrangeOverride(Size finalSize)
            {
                if (Math.Abs(finalSize.Width - measuredWidth) >= 1)
                {
                    measuredWidth = finalSize.Width;
                    MeasureRows(measuredWidth);
                }
                for (int i = 0; i < Children.Count; i++) Children[i].Arrange(slots[i]);
                return finalSize;
            }
        }

        private sealed class AccountCard : Border
        {
            private const int PreviewLimit = 4;
            private const double WindowWidth = 103;
            internal readonly string DragId;
            private readonly TileReorder moves;
            private Section section;
            private readonly TextBlock name = Ui.Text("", 12.5, Ui.Ink, true);
            private readonly TextBlock stamp = Ui.Text("", 11, Ui.Quiet, false);
            private readonly TextBlock mark = Ui.Text("", 10, Ui.Ink, true);
            private readonly TextBlock reason = Ui.Text("", 11, Ui.Warning, false);
            private readonly Border badge;
            private readonly Grid header = new Grid { Background = Brushes.Transparent };
            private readonly UniformGrid meters = new UniformGrid { Columns = 1 };
            private readonly Button more;
            private readonly Dictionary<string, QuotaRingMetric> metricRows = new Dictionary<string, QuotaRingMetric>();
            private readonly Dictionary<string, Metric> metricData = new Dictionary<string, Metric>();
            private List<string> metricOrder = new List<string>();
            private string MetricScope { get { return "quota/metrics/" + DragId; } }
            private QuotaAccountDetail account;
            private bool showAll;
            private double titleWidth, stampWidth;

            internal double PreferredWidth
            {
                get {
                    double headerWidth = Math.Max(167, Math.Min(190, titleWidth + 38));
                    return Math.Max(headerWidth, Math.Min(PreviewLimit, meters.Children.Count) * WindowWidth + 14);
                }
            }

            internal string SharedStamp
            {
                get {
                    return account.FetchedUtc.HasValue && account.Metrics.Count > 0 && !account.IsRefreshing &&
                        !account.IsManual && string.IsNullOrEmpty(account.Error) ? stamp.Text : null;
                }
            }

            internal void ShowTimestamp(bool show)
            {
                stamp.Visibility = show && stamp.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            }

            internal AccountCard(TileReorder moves, string dragId)
            {
                this.moves = moves; DragId = dragId;
                Padding = new Thickness(6, 5, 6, 5);
                BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(6);
                Background = Palette.Brush("Raised"); BorderBrush = Ui.Line;
                var body = new StackPanel(); Child = body;
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                header.ColumnDefinitions.Add(new ColumnDefinition());
                header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                header.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                mark.HorizontalAlignment = HorizontalAlignment.Center; mark.FontFamily = new FontFamily("Segoe UI");
                badge = new Border { Width = 19, Height = 19, CornerRadius = new CornerRadius(5), Child = mark,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
                header.Children.Add(badge);
                name.TextWrapping = TextWrapping.NoWrap; name.TextTrimming = TextTrimming.CharacterEllipsis;
                Grid.SetColumn(name, 1); header.Children.Add(name);
                stamp.TextAlignment = TextAlignment.Right; Grid.SetColumn(stamp, 2); header.Children.Add(stamp);
                body.Children.Add(header);
                meters.Margin = new Thickness(0, 3, 0, 0); body.Children.Add(meters);
                more = Ui.Button("", "", delegate { showAll = !showAll; UpdateMetrics(); });
                more.HorizontalAlignment = HorizontalAlignment.Left; more.Foreground = Ui.Accent;
                more.Padding = new Thickness(3, 3, 5, 3); more.FontSize = 12;
                more.Margin = new Thickness(0, 3, 0, 0); body.Children.Add(more);
                reason.Margin = new Thickness(0, 5, 0, 1); body.Children.Add(reason);
            }

            internal void Update(QuotaAccountDetail data, Section section)
            {
                account = data;
                this.section = section;
                if (name.Text != data.Name)
                {
                    name.Text = data.Name;
                    name.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    titleWidth = Math.Ceiling(name.DesiredSize.Width);
                }
                mark.Text = data.ProviderMark;
                badge.Background = Palette.Brush(data.BadgeRole);
                badge.ToolTip = data.ProviderName;
                if (moves != null && DragId != null)
                {
                    header.ToolTip = data.Name + " · 拖动或按 Alt + 方向键调整顺序";
                    AutomationProperties.SetName(header, "移动" + data.Name);
                    moves.Attach(this, header, () => this.section.Scope, DragId, () => this.section.VisibleOrder(),
                        order => this.section.Reorder(order), data.Name);
                }
                else name.ToolTip = data.Name;
                AutomationProperties.SetName(this, data.Name);
                bool failed = !string.IsNullOrWhiteSpace(data.Error);
                string status = Status(data, failed);
                if (stamp.Text != status)
                {
                    stamp.Visibility = Visibility.Visible;
                    stamp.Text = status;
                    stamp.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    stampWidth = Math.Ceiling(stamp.DesiredSize.Width - stamp.Margin.Left);
                }
                stamp.Foreground = failed && !data.IsRefreshing ? Ui.Warning : Ui.Quiet;
                stamp.ToolTip = data.FetchedUtc.HasValue ? data.FetchedUtc.Value.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : null;
                reason.Text = failed ? data.Error : "";
                reason.Visibility = failed ? Visibility.Visible : Visibility.Collapsed;
                ReadMetrics();
                UpdateMetrics();
            }

            private void ReadMetrics()
            {
                metricData.Clear();
                var sourceOrder = new List<string>();
                var occurrences = new Dictionary<string, int>();
                foreach (var metric in account.Metrics)
                {
                    string label = metric.Label ?? "", unit = metric.Unit ?? "";
                    string identity = label.Length.ToString(CultureInfo.InvariantCulture) + ":" + label + unit;
                    int occurrence;
                    occurrences.TryGetValue(identity, out occurrence);
                    occurrences[identity] = occurrence + 1;
                    string key = occurrence.ToString(CultureInfo.InvariantCulture) + ":" + identity;
                    sourceOrder.Add(key); metricData.Add(key, metric);
                }
                metricOrder = moves == null || DragId == null ? sourceOrder : moves.Ordered(MetricScope, sourceOrder);
                foreach (var key in metricRows.Keys.Where(k => !metricData.ContainsKey(k)).ToArray()) metricRows.Remove(key);
            }

            private static string Status(QuotaAccountDetail data, bool failed)
            {
                if (data.IsRefreshing) return "刷新中";
                if (data.Metrics.Count == 0) return failed ? "刷新失败" : data.IsManual ? "等待记录" : "等待读取";
                if (!data.FetchedUtc.HasValue) return failed ? "上次成功读数" : data.IsManual ? "手动记录" : "";
                string prefix = failed ? "上次成功 " : data.IsManual ? "手动记录 " : "更新于 ";
                return prefix + LocalStamp(data.FetchedUtc.Value);
            }

            private void UpdateMetrics()
            {
                int count = metricOrder.Count;
                if (count <= PreviewLimit) showAll = false;
                int shown = showAll ? count : Math.Min(PreviewLimit, count);
                var focused = meters.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
                for (int i = 0; i < shown; i++)
                {
                    string key = metricOrder[i];
                    QuotaRingMetric row;
                    if (!metricRows.TryGetValue(key, out row)) metricRows.Add(key, row = new QuotaRingMetric());
                    row.Update(metricData[key], account.IsManual);
                    WidgetHubView.Place(meters, row, i);
                    if (moves != null && DragId != null && count > 1)
                    {
                        row.Background = Brushes.Transparent;
                        moves.Attach(row, row, () => MetricScope, key, () => metricOrder.Take(meters.Children.Count).ToList(),
                            ReorderMetrics, metricData[key].Label);
                    }
                }
                while (meters.Children.Count > shown) meters.Children.RemoveAt(meters.Children.Count - 1);
                if (focused != null && !focused.IsKeyboardFocused && meters.IsAncestorOf(focused)) focused.Focus();
                meters.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
                more.Visibility = count > PreviewLimit ? Visibility.Visible : Visibility.Collapsed;
                if (count > PreviewLimit)
                {
                    more.Content = showAll ? "收起额外指标 ⌃" : "展开其余 " + (count - shown) + " 项 ⌄";
                    more.ToolTip = account.Name + " · " + more.Content;
                    AutomationProperties.SetName(more, more.ToolTip.ToString());
                }
                InvalidateMeasure();
            }

            private void ReorderMetrics(List<string> visible)
            {
                metricOrder = visible.Concat(metricOrder.Where(key => !visible.Contains(key))).ToList();
                UpdateMetrics();
            }

            protected override Size MeasureOverride(Size constraint)
            {
                double width = double.IsInfinity(constraint.Width) ? PreferredWidth : constraint.Width;
                bool narrow = width < titleWidth + stampWidth + 44;
                Grid.SetColumnSpan(name, narrow || stamp.Visibility == Visibility.Collapsed ? 2 : 1);
                Grid.SetRow(stamp, narrow ? 1 : 0); Grid.SetColumn(stamp, narrow ? 1 : 2);
                Grid.SetColumnSpan(stamp, narrow ? 2 : 1);
                stamp.TextAlignment = narrow ? TextAlignment.Left : TextAlignment.Right;
                stamp.Margin = new Thickness(narrow ? 0 : 6, 0, 0, 0);
                bool wrapName = width < titleWidth + 38;
                name.TextWrapping = wrapName ? TextWrapping.Wrap : TextWrapping.NoWrap;
                name.MaxHeight = wrapName ? 38 : double.PositiveInfinity;
                int capacity = (int)Math.Floor(Math.Max(0, width - Padding.Left - Padding.Right - 2) / WindowWidth);
                meters.Columns = Math.Max(1, Math.Min(capacity, meters.Children.Count));
                return base.MeasureOverride(constraint);
            }
        }
        internal static string LocalStamp(DateTime utc)
        {
            var local = utc.ToLocalTime();
            if (local.Date == DateTime.Today) return "今天 " + local.ToString("HH:mm");
            if (local.Date == DateTime.Today.AddDays(1)) return "明天 " + local.ToString("HH:mm");
            return local.ToString(local.Year == DateTime.Today.Year ? "MM-dd HH:mm" : "yyyy-MM-dd HH:mm");
        }

    }
}

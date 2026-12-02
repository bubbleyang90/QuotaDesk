using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;

namespace QuotaDesk
{
    internal sealed class SystemDetailsView
    {
        internal readonly FrameworkElement Root;
        internal Button NetworkToggle { get; private set; }
        internal FrameworkElement InterfaceDetails { get { return interfaceBox; } }
        internal bool NetworkExpanded { get; private set; }
        internal event Action<bool> NetworkExpandedChanged;

        private readonly StackPanel layout = new StackPanel();
        private readonly ResponsiveGrid grid;
        private readonly Section cpu = new Section("处理器"), memory = new Section("内存"),
            disk = new Section("磁盘"), network = new Section("网络");
        private readonly CpuSplit processorSplit = new CpuSplit();
        private readonly Meter memoryMeter = new Meter("SystemMemory");
        private readonly TextBlock cpuInterval, availableMemory, commit, netMeta;
        private readonly StackPanel volumeList = new StackPanel();
        private readonly InterfaceList portList = new InterfaceList();
        private readonly Dictionary<string, VolumeRow> volumes = new Dictionary<string, VolumeRow>();
        private readonly Dictionary<string, PortRow> ports = new Dictionary<string, PortRow>();
        private readonly Grid rates = new Grid();
        private readonly TextBlock download, upload;
        private readonly TextBlock interfaceFallback;
        private readonly Border interfaceBox;
        private WidgetReading currentNetwork;

        internal SystemDetailsView()
        {
            Root = layout;
            grid = new ResponsiveGrid(cpu.Box, memory.Box, disk.Box, network.Box);
            layout.Children.Add(grid);

            cpu.Body.Children.Add(processorSplit);
            cpuInterval = Label(cpu.Body, 11, "Secondary", false, 2);
            memory.Body.Children.Add(memoryMeter);
            availableMemory = Label(memory.Body, 12, "Ink", false, 4);
            commit = Label(memory.Body, 11.5, "Secondary", false, 2);
            disk.Body.Children.Add(volumeList);

            rates.ColumnDefinitions.Add(new ColumnDefinition());
            rates.ColumnDefinitions.Add(new ColumnDefinition());
            download = RateColumn("↓ 下行", 0);
            upload = RateColumn("↑ 上行", 1);
            network.Body.Children.Add(rates);
            netMeta = Label(network.Body, 11.5, "Secondary", false, 4);
            NetworkToggle = Ui.Button("接口明细  ▾", "展开网络接口明细", delegate { SetNetworkExpanded(!NetworkExpanded); });
            NetworkToggle.FontSize = 12;
            NetworkToggle.HorizontalAlignment = HorizontalAlignment.Left;
            NetworkToggle.Margin = new Thickness(0, 5, 0, 0);
            NetworkToggle.Padding = new Thickness(6, 2, 6, 2);
            NetworkToggle.SetResourceReference(Control.ForegroundProperty, "Accent");
            network.Body.Children.Add(NetworkToggle);

            var interfaceBody = new StackPanel();
            Label(interfaceBody, 13, "Ink", true, 0).Text = "网络接口明细";
            interfaceFallback = Label(interfaceBody, 12, "Secondary", false, 5);
            interfaceBody.Children.Add(portList);
            interfaceBox = Frame(interfaceBody);
            interfaceBox.Margin = new Thickness(0, 6, 0, 0);
            Update(null);
        }

        internal void Update(WidgetReading system)
        {
            var parts = system == null || system.Parts == null ? new List<WidgetReading>() : system.Parts;
            UpdateCpu(parts.FirstOrDefault(p => p != null && p.Id == "cpu"));
            UpdateMemory(parts.FirstOrDefault(p => p != null && p.Id == "memory"));
            UpdateDisk(parts.FirstOrDefault(p => p != null && p.Id == "disk"));
            currentNetwork = parts.FirstOrDefault(p => p != null && p.Id == "network");
            UpdateNetwork();
            if (NetworkExpanded) UpdateInterfaces();
        }

        internal void BindOrder(TileReorder moves, Func<List<string>> current, Action<List<string>> apply)
        {
            foreach (string id in SystemWidgets.PartIds)
            {
                var section = SectionFor(id);
                moves.Attach(section.Box, section.Body.Children[0] as FrameworkElement,
                    () => "system/parts", id, current, apply, WidgetCatalog.Title(id));
            }
        }

        private Section SectionFor(string id)
        {
            switch (id)
            {
                case "cpu": return cpu;
                case "memory": return memory;
                case "network": return network;
                default: return disk;
            }
        }

        internal void SetOrder(List<string> ids)
        {
            for (int i = 0; i < ids.Count; i++) WidgetHubView.Place(grid, SectionFor(ids[i]).Box, i);
            grid.Reflow();
        }

        internal void SetNetworkExpanded(bool value)
        {
            if (NetworkExpanded == value) return;
            NetworkExpanded = value;
            string action = value ? "收起网络接口明细" : "展开网络接口明细";
            NetworkToggle.Content = value ? "收起接口  ▴" : "接口明细  ▾";
            AutomationProperties.SetName(NetworkToggle, action);
            NetworkToggle.ToolTip = action;
            if (value)
            {
                UpdateInterfaces();
                layout.Children.Add(interfaceBox);
            }
            else layout.Children.Remove(interfaceBox);
            var changed = NetworkExpandedChanged;
            if (changed != null) changed(value);
        }

        private void UpdateCpu(WidgetReading part)
        {
            var data = Data(part);
            bool hasTimes = data != null && (data.UserFraction.HasValue || data.KernelFraction.HasValue || data.IdleFraction.HasValue);
            string model = data == null || string.IsNullOrWhiteSpace(data.CpuName) ? null : data.CpuName;
            cpu.Headline.FontSize = model == null ? 18 : 15;
            cpu.Update(part, !hasTimes, true, model);
            processorSplit.Update(data);
            Set(cpuInterval, data == null ? null : Join(data.LogicalProcessors.HasValue ? data.LogicalProcessors + " 个逻辑处理器" : null,
                Interval(data.IntervalSeconds)));
        }

        private void UpdateMemory(WidgetReading part)
        {
            var data = Data(part);
            bool physical = data != null && data.PhysicalTotalBytes > 0 && data.PhysicalAvailableBytes <= data.PhysicalTotalBytes;
            string used = physical ? "已用 " + SystemWidgets.Bytes((data.PhysicalTotalBytes - data.PhysicalAvailableBytes).Value) +
                " / " + SystemWidgets.Bytes(data.PhysicalTotalBytes.Value) : null;
            memory.Headline.FontSize = physical ? 16 : 18;
            memory.Update(part, !physical, true, used);
            memoryMeter.Update(part == null || part.Failed ? null : part.Fraction);
            Set(availableMemory, physical ? "可用 " + SystemWidgets.Bytes(data.PhysicalAvailableBytes.Value) : null);
            string committed = data != null && data.CommitBytes.HasValue ? SystemWidgets.Bytes(data.CommitBytes.Value) : null;
            string limit = data != null && data.CommitLimitBytes.HasValue ? SystemWidgets.Bytes(data.CommitLimitBytes.Value) : null;
            Set(commit, committed != null ? "系统提交 " + committed + (limit == null ? "" : " / " + limit) : limit == null ? null : "提交上限 " + limit);
        }

        private void UpdateDisk(WidgetReading part)
        {
            var data = Data(part);
            var samples = data == null ? null : data.Volumes;
            disk.Update(part, samples == null || samples.Count == 0);
            SyncRows(volumeList, volumes, samples, v => v.Name, () => new VolumeRow(), (r, v) => r.Update(v));
        }

        private void UpdateNetwork()
        {
            var data = Data(currentNetwork);
            bool hasRates = data != null && (data.DownloadBytesPerSecond.HasValue || data.UploadBytesPerSecond.HasValue);
            bool physical = currentNetwork != null && currentNetwork.SystemData != null && currentNetwork.SystemData.PhysicalNetworkOnly;
            Set(network.Title, physical ? "物理网卡速率" : "网络");
            network.Update(currentNetwork, false, !hasRates);
            rates.Visibility = hasRates ? Visibility.Visible : Visibility.Collapsed;
            Set(download, hasRates ? Speed(data.DownloadBytesPerSecond) : null);
            Set(upload, hasRates ? Speed(data.UploadBytesPerSecond) : null);
            int count = data == null || data.Interfaces == null ? 0 : data.Interfaces.Count;
            string coverage = count == 0 ? null : count + " 个活动接口";
            if (physical && count > 0)
            {
                int confirmed = data.Interfaces.Count(p => p != null && p.Kind == AdapterKind.Physical);
                int measured = data.Interfaces.Count(p => p != null && p.Kind == AdapterKind.Physical && p.IncludedInPhysicalTotal);
                if (confirmed > 0) coverage = "计入 " + measured + " / " + confirmed + " 张物理网卡";
            }
            string sampling = data != null && data.NetworkRatesPartial ? (physical ? "部分物理接口速率" : "部分接口速率") :
                hasRates || currentNetwork == null ? null : currentNetwork.Status;
            Set(netMeta, Join(coverage, data == null ? null : Interval(data.IntervalSeconds), sampling));
        }

        private void UpdateInterfaces()
        {
            var data = Data(currentNetwork);
            bool physical = data != null && data.PhysicalNetworkOnly;
            bool hasPorts = data != null && data.Interfaces != null && data.Interfaces.Count > 0;
            Set(interfaceFallback, hasPorts ? null : currentNetwork != null && !string.IsNullOrWhiteSpace(currentNetwork.Detail)
                ? currentNetwork.Detail : "暂无网络接口读数");
            IEnumerable<NetworkPortReading> samples = hasPorts ? data.Interfaces : null;
            if (physical && hasPorts)
                samples = samples.Where(p => p != null)
                    .OrderBy(p => p.Kind == AdapterKind.Physical ? 0 : p.Kind == AdapterKind.Virtual ? 1 : 2)
                    .ThenBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ThenBy(p => p.Id, StringComparer.Ordinal);
            SyncRows(portList, ports, samples, p => string.IsNullOrWhiteSpace(p.Id) ? p.Name : p.Id, () => new PortRow(), (r, p) => r.Update(p, physical));
        }

        private static SystemDetailData Data(WidgetReading part) { return part == null || part.Failed ? null : part.SystemData; }

        private TextBlock RateColumn(string caption, int column)
        {
            var col = new StackPanel { Margin = new Thickness(column == 0 ? 0 : 4, 1, 0, 0) };
            Label(col, 11, "Secondary", false, 0).Text = caption;
            var value = Label(col, 15, "Ink", true, 0);
            Typography.SetNumeralAlignment(value, FontNumeralAlignment.Tabular);
            Grid.SetColumn(col, column);
            rates.Children.Add(col);
            return value;
        }

        private static string Speed(double? n)
        {
            return n.HasValue && n.Value >= 0 ? SystemWidgets.Bytes(n.Value) + "/s" : "暂无读数";
        }

        private static string Interval(double? n)
        {
            return n > 0 ? "采样间隔 " + n.Value.ToString("0.##", CultureInfo.InvariantCulture) + " 秒" : null;
        }

        private static string Percent(string key, double? value)
        {
            return value >= 0 && value <= 1 ? key + " " + (value.Value * 100).ToString("0.#", CultureInfo.InvariantCulture) + "%" : null;
        }

        private static string Join(params string[] values)
        {
            return string.Join("  ·  ", values.Where(v => !string.IsNullOrWhiteSpace(v)));
        }

        private static TextBlock Label(Panel parent, double size, string color, bool bold, double top)
        {
            var t = new TextBlock { FontSize = size, FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, top, 0, 0) };
            t.SetResourceReference(TextBlock.ForegroundProperty, color);
            parent.Children.Add(t);
            return t;
        }

        private static void Set(TextBlock block, string value)
        {
            value = value ?? "";
            if (block.Text != value) block.Text = value;
            var visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            if (block.Visibility != visibility) block.Visibility = visibility;
        }

        private static Border Frame(UIElement content)
        {
            var frame = new Border { Child = content, Padding = new Thickness(10, 7, 10, 8),
                BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7) };
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            frame.SetResourceReference(Border.BackgroundProperty, "Raised");
            return frame;
        }

        private sealed class Section
        {
            internal readonly StackPanel Body = new StackPanel();
            internal readonly Border Box;
            internal readonly TextBlock Title, Headline;
            private readonly TextBlock fallback;
            private bool failed;

            internal Section(string title)
            {
                Title = Label(Body, 12, "Secondary", true, 0);
                Title.Text = title;
                Headline = Label(Body, 18, "Ink", true, 1);
                Typography.SetNumeralAlignment(Headline, FontNumeralAlignment.Tabular);
                fallback = Label(Body, 11.5, "Secondary", false, 3);
                Box = Frame(Body);
                AutomationProperties.SetName(Box, title + "明细");
            }

            internal void Update(WidgetReading p, bool useFallback, bool showHeadline = true, string headline = null)
            {
                string summary = headline ?? (p == null || string.IsNullOrWhiteSpace(p.Summary) ? "暂无读数" : p.Summary);
                Set(Headline, showHeadline ? summary : null);
                if (failed != (p != null && p.Failed))
                {
                    failed = p != null && p.Failed;
                    Headline.SetResourceReference(TextBlock.ForegroundProperty, failed ? "Warning" : "Ink");
                }
                Set(fallback, useFallback && p != null ? p.Detail : null);
            }
        }

        // Assign the existing tiles during measure so width changes never re-parent a focused child.
        private sealed class ResponsiveGrid : Grid
        {
            private bool? two;
            internal void Reflow() { two = null; InvalidateMeasure(); }
            internal ResponsiveGrid(params Border[] cards)
            {
                for (int i = 0; i < 4; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                ColumnDefinitions.Add(new ColumnDefinition());
                ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(6) });
                ColumnDefinitions.Add(new ColumnDefinition());
                foreach (var card in cards) Children.Add(card);
            }

            protected override Size MeasureOverride(Size constraint)
            {
                bool next = constraint.Width >= 430 && !double.IsInfinity(constraint.Width);
                if (next != two)
                {
                    two = next;
                    for (int i = 0; i < Children.Count; i++)
                    {
                        var item = (FrameworkElement)Children[i];
                        int row = next ? i / 2 : i;
                        SetRow(item, row);
                        SetColumn(item, next ? (i % 2) * 2 : 0);
                        SetColumnSpan(item, next ? 1 : 3);
                        item.Margin = new Thickness(0, row == 0 ? 0 : 6, 0, 0);
                    }
                }
                return base.MeasureOverride(constraint);
            }
        }

        private sealed class CpuSplit : StackPanel
        {
            private readonly Grid track = new Grid { Height = 5, Margin = new Thickness(0, 5, 0, 1) };
            private readonly WrapPanel key = new WrapPanel();
            private readonly TextBlock[] labels = new TextBlock[3];
            private readonly string[] names = { "用户", "内核", "空闲" };
            internal CpuSplit()
            {
                string[] colors = { "Meter", "SystemKernel", "RingTrack" };
                Children.Add(track);
                Children.Add(key);
                for (int i = 0; i < names.Length; i++)
                {
                    track.ColumnDefinitions.Add(new ColumnDefinition());
                    var segment = new Border { CornerRadius = i == 0 ? new CornerRadius(2, 0, 0, 2) :
                        i == 2 ? new CornerRadius(0, 2, 2, 0) : new CornerRadius(0) };
                    segment.SetResourceReference(Border.BackgroundProperty, colors[i]);
                    Grid.SetColumn(segment, i);
                    track.Children.Add(segment);
                    var group = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 8, 0) };
                    var dot = new Border { Width = 6, Height = 6, CornerRadius = new CornerRadius(3),
                        VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 3, 0) };
                    dot.SetResourceReference(Border.BackgroundProperty, colors[i]);
                    group.Children.Add(dot);
                    labels[i] = Label(group, 11, "Secondary", false, 0);
                    key.Children.Add(group);
                }
            }
            internal void Update(SystemDetailData data)
            {
                var samples = data == null ? new double?[3] : new[] { data.UserFraction, data.KernelFraction, data.IdleFraction };
                track.Visibility = samples.All(n => n >= 0 && n <= 1) && samples.Sum() > 0 ? Visibility.Visible : Visibility.Collapsed;
                for (int i = 0; i < samples.Length; i++)
                {
                    string text = Percent(names[i], samples[i]);
                    Set(labels[i], text);
                    key.Children[i].Visibility = text == null ? Visibility.Collapsed : Visibility.Visible;
                    if (track.Visibility == Visibility.Visible) track.ColumnDefinitions[i].Width = new GridLength(samples[i].Value, GridUnitType.Star);
                }
            }
        }

        private sealed class Meter : Grid
        {
            private readonly ColumnDefinition used = new ColumnDefinition(), remaining = new ColumnDefinition();
            internal Meter(string color)
            {
                Height = 4;
                Margin = new Thickness(0, 4, 0, 0);
                ColumnDefinitions.Add(used);
                ColumnDefinitions.Add(remaining);
                var bg = new Border { CornerRadius = new CornerRadius(2) };
                bg.SetResourceReference(Border.BackgroundProperty, "Track");
                SetColumnSpan(bg, 2);
                Children.Add(bg);
                var fill = new Border { CornerRadius = new CornerRadius(2) };
                fill.SetResourceReference(Border.BackgroundProperty, color);
                Children.Add(fill);
            }
            internal void Update(double? fraction)
            {
                bool valid = fraction >= 0 && fraction <= 1;
                Visibility = valid ? Visibility.Visible : Visibility.Collapsed;
                if (!valid) return;
                used.Width = new GridLength(fraction.Value, GridUnitType.Star);
                remaining.Width = new GridLength(1 - fraction.Value, GridUnitType.Star);
            }
        }

        private sealed class InterfaceList : Panel
        {
            private const double Gap = 12;
            protected override Size MeasureOverride(Size available)
            {
                bool paired = available.Width >= 460 && !double.IsInfinity(available.Width);
                double width = paired ? (available.Width - Gap) / 2 : available.Width;
                int columns = paired ? 2 : 1;
                double height = 0, naturalWidth = 0;
                for (int i = 0; i < Children.Count; i += columns)
                {
                    double rowHeight = 0;
                    for (int j = i; j < Math.Min(i + columns, Children.Count); j++)
                    {
                        var c = Children[j]; c.Measure(new Size(width, double.PositiveInfinity));
                        rowHeight = Math.Max(rowHeight, c.DesiredSize.Height);
                        naturalWidth = Math.Max(naturalWidth, c.DesiredSize.Width);
                    }
                    height += rowHeight;
                }
                return new Size(double.IsInfinity(available.Width) ? naturalWidth : available.Width, height);
            }

            protected override Size ArrangeOverride(Size size)
            {
                bool paired = size.Width >= 460;
                double width = paired ? (size.Width - Gap) / 2 : size.Width;
                int columns = paired ? 2 : 1;
                double top = 0;
                for (int i = 0; i < Children.Count; i += columns)
                {
                    double rowHeight = Children[i].DesiredSize.Height;
                    if (paired && i + 1 < Children.Count) rowHeight = Math.Max(rowHeight, Children[i + 1].DesiredSize.Height);
                    for (int j = i; j < Math.Min(i + columns, Children.Count); j++)
                        Children[j].Arrange(new Rect((j - i) * (width + Gap), top, width, rowHeight));
                    top += rowHeight;
                }
                return size;
            }
        }

        private static void SyncRows<T, TRow>(Panel panel, Dictionary<string, TRow> existing, IEnumerable<T> samples,
            Func<T, string> identity, Func<TRow> create, Action<TRow, T> update) where T : class where TRow : FrameworkElement
        {
            var used = new HashSet<string>(StringComparer.Ordinal);
            int index = 0;
            if (samples != null) foreach (var sample in samples)
            {
                if (sample == null) continue;
                string key = identity(sample) ?? "";
                if (!used.Add(key)) continue;
                TRow row;
                if (!existing.TryGetValue(key, out row)) existing.Add(key, row = create());
                update(row, sample);
                WidgetHubView.Place(panel, row, index++);
            }
            foreach (string key in existing.Keys.Where(k => !used.Contains(k)).ToArray())
            {
                panel.Children.Remove(existing[key]);
                existing.Remove(key);
            }
        }

        private sealed class VolumeRow : StackPanel
        {
            private readonly TextBlock name, totals;
            private readonly Meter meter = new Meter("SystemDisk");
            internal VolumeRow()
            {
                name = Label(this, 12, "Ink", true, 5);
                Children.Add(meter);
                totals = Label(this, 11.5, "Secondary", false, 2);
            }
            internal void Update(VolumeReading v)
            {
                bool valid = v.TotalBytes > 0 && v.FreeBytes >= 0 && v.FreeBytes <= v.TotalBytes;
                Set(name, (v.Name ?? "") + (valid ? "   " + SystemWidgets.Bytes(v.FreeBytes) + " 可用" : ""));
                meter.Update(valid ? (double?)v.UsedBytes / v.TotalBytes : null);
                Set(totals, valid ? "已用 " + SystemWidgets.Bytes(v.UsedBytes) + " / " + SystemWidgets.Bytes(v.TotalBytes) : "暂无容量读数");
            }
        }

        private sealed class PortRow : StackPanel
        {
            private readonly TextBlock name, classification, link, throughput, packetRate, packetSize, count, ipv4, ipv6, gateway, dns;
            internal PortRow()
            {
                var line = new Border { Height = 1, Margin = new Thickness(0, 6, 0, 5) };
                line.SetResourceReference(Border.BackgroundProperty, "Line");
                Children.Add(line);
                name = Label(this, 13, "Ink", true, 0);
                classification = Label(this, 11.5, "Secondary", true, 1);
                link = Label(this, 11.5, "Secondary", false, 1);
                throughput = Label(this, 12, "Ink", false, 3);
                packetRate = Label(this, 11.5, "Secondary", false, 2);
                packetSize = Label(this, 11.5, "Secondary", false, 1);
                count = Label(this, 11.5, "Secondary", false, 2);
                ipv4 = Label(this, 11.5, "Secondary", false, 2);
                ipv6 = Label(this, 11.5, "Secondary", false, 1);
                gateway = Label(this, 11.5, "Secondary", false, 1);
                dns = Label(this, 11.5, "Secondary", false, 1);
            }
            internal void Update(NetworkPortReading p, bool physical)
            {
                Set(name, string.IsNullOrWhiteSpace(p.Name) ? p.Id : p.Name);
                bool counted = p.Kind == AdapterKind.Physical && p.IncludedInPhysicalTotal;
                string kind = p.Kind == AdapterKind.Physical ? "物理网卡" : p.Kind == AdapterKind.Virtual ? "虚拟接口" : "类型待识别";
                string inclusion = counted ? "已计入概览" : p.Kind == AdapterKind.Physical ? "本次未计入概览" : "不计入概览";
                Set(classification, physical ? Join(kind, inclusion) : null);
                classification.SetResourceReference(TextBlock.ForegroundProperty, counted ? "Accent" : "Secondary");
                string speed = null;
                if (p.LinkBitsPerSecond > 0)
                {
                    bool giga = p.LinkBitsPerSecond >= 1000000000;
                    speed = "链路 " + (p.LinkBitsPerSecond.Value / (giga ? 1e9 : 1e6)).ToString("0.##", CultureInfo.InvariantCulture) + (giga ? " Gbps" : " Mbps");
                }
                Set(link, Join(p.Type, speed));
                Set(throughput, p.DownloadBytesPerSecond.HasValue || p.UploadBytesPerSecond.HasValue
                    ? Join("下行 " + Speed(p.DownloadBytesPerSecond), "上行 " + Speed(p.UploadBytesPerSecond)) :
                    p.ReceivedBytes.HasValue || p.SentBytes.HasValue ? "实时速率正在采样" : "暂无速率读数");
                Set(packetRate, Directions("包速率（包/s）", p.ReceivedPacketsPerSecond, p.SentPacketsPerSecond));
                Set(packetSize, Directions("平均包长（B/包）", p.AverageReceivedPacketBytes, p.AverageSentPacketBytes));
                Set(count, Join(p.ReceivedBytes >= 0 ? "累计接收 " + SystemWidgets.Bytes(p.ReceivedBytes.Value) : null,
                    p.SentBytes >= 0 ? "累计发送 " + SystemWidgets.Bytes(p.SentBytes.Value) : null));
                Set(ipv4, Address("IPv4", p.IPv4)); Set(ipv6, Address("IPv6", p.IPv6));
                Set(gateway, Address("网关", p.Gateway)); Set(dns, Address("DNS", p.Dns));
            }

            private static string Directions(string label, double? received, double? sent)
            {
                string values = Join(Number("收", received), Number("发", sent));
                return values.Length == 0 ? null : label + "  " + values;
            }

            private static string Number(string direction, double? value)
            {
                if (!value.HasValue || value.Value < 0 || double.IsNaN(value.Value) || double.IsInfinity(value.Value)) return null;
                return direction + " " + (value > 0 && value < .01 ? "<0.01" : value.Value.ToString("#,0.##", CultureInfo.InvariantCulture));
            }
            private static string Address(string label, string value)
            {
                return string.IsNullOrWhiteSpace(value) ? null : label + "  " + value;
            }
        }
    }
}

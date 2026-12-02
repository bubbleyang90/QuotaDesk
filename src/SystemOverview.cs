using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaDesk
{
    internal sealed partial class WidgetHubView
    {
        private sealed class SystemCard
        {
            internal readonly Grid Overview = new SystemGrid { Margin = new Thickness(5, 0, 5, 5) };
            private readonly SystemDetailsView details = new SystemDetailsView();
            private readonly List<SystemPart> parts = new List<SystemPart>();
            internal FrameworkElement Detail { get { return details.Root; } }

            internal SystemCard(Action openSystem, Action openNetwork, TileReorder moves)
            {
                foreach (string id in moves.Ordered("system/parts", SystemWidgets.PartIds))
                {
                    var part = new SystemPart(id, id == "network" ? openNetwork : openSystem);
                    parts.Add(part);
                    Overview.Children.Add(part.Tile);
                    moves.Attach(part.Tile, part.Tile, () => "system/parts", id, PartOrder, ApplyOrder, WidgetCatalog.Title(id));
                    if (id == "network") details.NetworkExpandedChanged += part.SetNetworkOpen;
                }
                details.BindOrder(moves, PartOrder, ApplyOrder);
                details.SetOrder(PartOrder());
            }

            private List<string> PartOrder() { return parts.Select(p => p.Id).ToList(); }

            private void ApplyOrder(List<string> next)
            {
                var byId = parts.ToDictionary(p => p.Id);
                parts.Clear();
                foreach (string key in next)
                {
                    var part = byId[key];
                    WidgetHubView.Place(Overview, part.Tile, parts.Count);
                    parts.Add(part);
                }
                details.SetOrder(next);
            }

            internal void Update(WidgetReading group)
            {
                foreach (var part in parts)
                    part.Update(group == null || group.Parts == null ? null : group.Parts.FirstOrDefault(p => p != null && p.Id == part.Id));
            }

            internal void UpdateDetail(WidgetReading group) { details.Update(group); }

            internal void ToggleNetwork()
            {
                details.SetNetworkExpanded(!details.NetworkExpanded);
                if (!details.NetworkExpanded) return;
                Detail.UpdateLayout();
                var interfaces = details.InterfaceDetails;
                interfaces.BringIntoView(new Rect(0, 0, Math.Max(1, interfaces.ActualWidth), Math.Min(76, interfaces.ActualHeight)));
            }

            internal void CollapseNetwork() { details.SetNetworkExpanded(false); }
        }

        // Measure the group's actual card width, including when it shares a row with another widget.
        private sealed class SystemGrid : Grid
        {
            protected override Size MeasureOverride(Size available)
            {
                int columns = available.Width >= 552 ? 4 : available.Width >= 242 ? 2 : 1;
                if (ColumnDefinitions.Count != columns)
                {
                    ColumnDefinitions.Clear();
                    RowDefinitions.Clear();
                    for (int i = 0; i < columns; i++) ColumnDefinitions.Add(new ColumnDefinition());
                    for (int i = 0; i < Children.Count; i += columns)
                        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                }
                for (int i = 0; i < Children.Count; i++)
                {
                    if (GetColumn(Children[i]) != i % columns) SetColumn(Children[i], i % columns);
                    if (GetRow(Children[i]) != i / columns) SetRow(Children[i], i / columns);
                }
                return base.MeasureOverride(available);
            }
        }

        private sealed class SystemPart
        {
            internal readonly string Id;
            internal readonly Button Tile;
            private readonly TextBlock heading, amount, note;
            private readonly Chart chart;
            private readonly Grid ring;
            private readonly Path sweep;
            private readonly string label;
            private double? lastFraction;
            private const double RingSize = 32, Stroke = 3;

            internal SystemPart(string id, Action open)
            {
                Id = id;
                label = WidgetCatalog.Title(id);
                var layout = new Grid();
                layout.ColumnDefinitions.Add(new ColumnDefinition());
                layout.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                for (int i = 0; i < 3; i++) layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                heading = Label(label, 11.5, "Secondary", true);
                layout.Children.Add(heading);
                amount = Label("", id == "network" ? 15 : 21, "Ink", true);
                Typography.SetNumeralAlignment(amount, FontNumeralAlignment.Tabular);
                Grid.SetRow(amount, 1); layout.Children.Add(amount);
                note = Label("", 11, "Secondary");
                Typography.SetNumeralAlignment(note, FontNumeralAlignment.Tabular);
                Grid.SetRow(note, 2); Grid.SetColumnSpan(note, 2); layout.Children.Add(note);

                if (id == "memory" || id == "disk")
                {
                    ring = new Grid { Width = RingSize, Height = RingSize, Margin = new Thickness(3, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
                    var track = new Ellipse { StrokeThickness = Stroke };
                    track.SetResourceReference(Shape.StrokeProperty, "RingTrack");
                    sweep = new Path { StrokeThickness = Stroke, Stretch = Stretch.None };
                    sweep.SetResourceReference(Shape.StrokeProperty, id == "memory" ? "SystemMemory" : "SystemDisk");
                    var glyph = Icon(id);
                    glyph.Background = Brushes.Transparent; glyph.Width = glyph.Height = 19;
                    ring.Children.Add(track); ring.Children.Add(sweep); ring.Children.Add(glyph);
                    Grid.SetColumn(ring, 1); Grid.SetRowSpan(ring, 2); layout.Children.Add(ring);
                }
                else
                {
                    chart = new Chart { Width = 42, Height = 16, Margin = new Thickness(2, 0, 0, 0),
                        IsHitTestVisible = false };
                    Grid.SetColumn(chart, 1); layout.Children.Add(chart);
                    Grid.SetColumnSpan(amount, 2);
                }
                Tile = Button("", id == "network" ? "展开网络详情" : "查看" + label + "所在的系统状态", open);
                Tile.Content = layout;
                Tile.Padding = new Thickness(8, 5, 8, 5); Tile.Margin = new Thickness(2);
                Tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                Tile.VerticalContentAlignment = VerticalAlignment.Center;
                Tile.SetResourceReference(Control.BackgroundProperty, "Surface");
            }

            internal void Update(WidgetReading value)
            {
                var data = value == null || value.Failed ? null : value.SystemData;
                string summary = value == null || string.IsNullOrWhiteSpace(value.Summary) ? "等待读取" : value.Summary;
                string main = summary, caption = "";
                bool partialNetwork = Id == "network" && data != null && data.NetworkRatesPartial;
                bool physical = Id == "network" && value != null && value.SystemData != null && value.SystemData.PhysicalNetworkOnly;
                bool hasSpeed = Id == "network" && data != null && (data.DownloadBytesPerSecond.HasValue || data.UploadBytesPerSecond.HasValue);
                if (Id == "network") heading.Text = physical ? (partialNetwork ? "物理网卡 · 部分" : "物理网卡") : partialNetwork ? "网络 · 部分接口" : label;
                if (value != null && !value.Failed)
                {
                    if (Id == "cpu" && data != null && data.LogicalProcessors.HasValue)
                        caption = data.LogicalProcessors.Value + " 个逻辑处理器";
                    else if (Id == "memory" && data != null && data.PhysicalAvailableBytes.HasValue)
                        caption = SystemWidgets.Bytes(data.PhysicalAvailableBytes.Value) + " 可用";
                    else if (Id == "disk" && value.Fraction.HasValue)
                    {
                        main = value.Fraction.Value.ToString("0.#%", CultureInfo.InvariantCulture);
                        caption = summary;
                    }
                    else if (hasSpeed)
                    {
                        main = "↓ " + Rate(data.DownloadBytesPerSecond);
                        caption = "↑ " + Rate(data.UploadBytesPerSecond);
                    }
                }
                amount.Text = main;
                amount.FontSize = Id == "network" ? (main.Length > 11 ? 13.5 : 15) : (main.Length > 6 ? 15 : 21);
                amount.TextWrapping = Id == "network" && caption.Length == 0 ? TextWrapping.Wrap : TextWrapping.NoWrap;
                amount.SetResourceReference(TextBlock.ForegroundProperty, value != null && value.Failed ? "Warning" : "Ink");
                note.Text = caption;
                note.Visibility = caption.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                if (ring != null)
                {
                    double? fraction = value != null && !value.Failed ? value.Fraction : null;
                    if (!(fraction >= 0 && fraction <= 1)) fraction = null;
                    if (fraction != lastFraction)
                    {
                        sweep.Data = fraction > 0 ? RingGeometry.Sweep(fraction.Value, RingSize, Stroke) : null;
                        lastFraction = fraction;
                    }
                    ring.Visibility = fraction.HasValue ? Visibility.Visible : Visibility.Collapsed;
                }
                if (chart != null)
                {
                    chart.Update(value != null && !value.Failed ? value : null);
                    chart.Visibility = chart.HasData && !partialNetwork && (!physical || hasSpeed) ? Visibility.Visible : Visibility.Collapsed;
                }
                string help = (physical ? "物理网卡速率" : label) + " · " + summary;
                if (physical) help += " · 展开查看各接口及计入情况";
                if (caption.Length > 0 && caption != summary && Id != "network") help += " · " + caption;
                if (Id == "disk" && caption.Length != 0) help += " · 已用 " + main;
                Tile.ToolTip = help + "\n点击查看详情 · 拖动调整顺序";
                AutomationProperties.SetHelpText(Tile, help);
            }

            private static string Rate(double? bytes)
            {
                return bytes.HasValue ? SystemWidgets.Bytes(bytes.Value) + "/s" : "暂无读数";
            }

            internal void SetNetworkOpen(bool open)
            {
                AutomationProperties.SetName(Tile, open ? "收起网络详情" : "展开网络详情");
            }
        }
    }
}

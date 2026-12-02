using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaDesk
{
    internal sealed partial class WidgetHubView
    {
        private readonly Dictionary<string, Row> rows = new Dictionary<string, Row>();
        private readonly Grid tiles = new Grid { Margin = new Thickness(5) };
        private readonly List<string> order = new List<string>();
        private HashSet<string> fullIds;
        private readonly TextBlock empty = Label("尚未启用组件", 13, "Secondary");
        private readonly Action<string> openQuota;
        private readonly ScrollViewer viewport;
        private readonly Border drawer;
        private readonly StackPanel detailContent = new StackPanel();
        private readonly TextBlock detailTitle = Label("", 15, "Ink", true);
        private readonly Chart detailChart = new Chart();
        private bool twoColumns;
        private string expanded;
        private double? tileAnchor;
        public Action<string, bool> SetFull { get; set; }
        public Action OpenReader { get; set; }
        public FrameworkElement Root { get; private set; }

        public WidgetHubView(Action<string> openQuota, Action manage, Action showAccounts, Action drag, Action hide)
        {
            this.openQuota = openQuota;
            var layout = new Grid { ClipToBounds = true, UseLayoutRounding = true };
            layout.SetResourceReference(Panel.BackgroundProperty, "Surface");
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition());
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var header = new DockPanel { Margin = new Thickness(9, 4, 6, 4) };
            var minimize = Button("\uE921", "收起到系统托盘", hide);
            minimize.FontFamily = new FontFamily("Segoe MDL2 Assets");
            DockPanel.SetDock(minimize, Dock.Right); header.Children.Add(minimize);
            var title = new DockPanel { Background = Brushes.Transparent, ToolTip = "拖动桌面看板", Cursor = Cursors.SizeAll };
            var logo = Icon("overview", true);
            logo.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(logo, Dock.Left); title.Children.Add(logo);
            title.Children.Add(Label("桌面看板", 16, "Ink", true));
            title.MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.LeftButton != MouseButtonState.Pressed) return;
                e.Handled = true;
                drag();
            };
            header.Children.Add(title);
            var top = Frame(header, "Header", new Thickness(0, 0, 0, 1)); top.Height = 41;
            layout.Children.Add(top);

            empty.Margin = new Thickness(16);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            var overview = new StackPanel(); overview.Children.Add(empty); overview.Children.Add(tiles);
            viewport = Scroll(overview);
            viewport.SetResourceReference(Control.BackgroundProperty, "Canvas");
            Grid.SetRow(viewport, 1); layout.Children.Add(viewport);
            var detailHeader = new DockPanel { Margin = new Thickness(13, 7, 9, 0) };
            var collapse = Button("收起 ⌃", "收起详情", delegate { CloseDetail(true); });
            collapse.SetResourceReference(Control.ForegroundProperty, "Accent");
            collapse.VerticalAlignment = VerticalAlignment.Top;
            DockPanel.SetDock(collapse, Dock.Right); detailHeader.Children.Add(collapse);
            detailHeader.Children.Add(detailTitle);
            detailContent.Children.Add(detailHeader);
            detailChart.Height = 33; detailChart.Margin = new Thickness(13, 6, 13, 0);
            detailContent.Children.Add(detailChart);
            drawer = Frame(detailContent, "Raised", new Thickness(1));
            drawer.Margin = new Thickness(4, 0, 4, 5); drawer.CornerRadius = new CornerRadius(9);
            var footer = new DockPanel { Margin = new Thickness(6, 1, 5, 1), LastChildFill = false };
            var settings = Button("管理组件", "管理组件", manage);
            DockPanel.SetDock(settings, Dock.Left); footer.Children.Add(settings);
            var grip = new Path { Data = Geometry.Parse("M 0,8 L 8,0 M 4,8 L 8,4"), Width = 10, Height = 10,
                StrokeThickness = 1, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
            grip.SetResourceReference(Shape.StrokeProperty, "Secondary");
            DockPanel.SetDock(grip, Dock.Right); footer.Children.Add(grip);
            var accounts = Button("账户面板 ↗", "打开完整账户面板", showAccounts);
            DockPanel.SetDock(accounts, Dock.Right); footer.Children.Add(accounts);
            var foot = Frame(footer, "Canvas", new Thickness(0, 1, 0, 0)); foot.Height = 33;
            Grid.SetRow(foot, 2); layout.Children.Add(foot);
            Root = Frame(new System.Windows.Documents.AdornerDecorator { Child = layout }, "Surface", new Thickness(1));
            Moves.Connect(Root, viewport);
            Root.SizeChanged += delegate {
                bool next = Root.ActualWidth >= TileLayout.TwoColumnWidth;
                if (next != twoColumns) { twoColumns = next; ArrangeTiles(); }
            };
            Root.PreviewKeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape && expanded != null) { CloseDetail(true); e.Handled = true; }
            };
        }

        private static ScrollViewer Scroll(UIElement child)
        {
            var scroll = new ScrollViewer { Content = child, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
            scroll.Resources.Add(typeof(System.Windows.Controls.Primitives.ScrollBar), Application.Current.FindResource("PanelScrollBar"));
            return scroll;
        }

        public void SetTileWidths(IEnumerable<string> full)
        {
            var next = full == null ? null : new HashSet<string>(full);
            if (next == null ? fullIds == null : fullIds != null && next.SetEquals(fullIds)) return;
            fullIds = next;
            ArrangeTiles();
        }

        private bool IsFull(string id)
        {
            return fullIds == null ? TileLayout.WidgetDefaultFull(id) : fullIds.Contains(id);
        }

        public void Update(IList<string> enabled, IDictionary<string, WidgetReading> values)
        {
            var next = (enabled ?? new string[0]).Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToList();
            if (!next.SequenceEqual(order))
            {
                if (expanded != null && !next.Contains(expanded)) CloseDetail(false);
                foreach (string id in order.Except(next).ToArray())
                {
                    tiles.Children.Remove(rows[id].Frame);
                    rows.Remove(id);
                }
                for (int i = 0; i < next.Count; i++)
                {
                    string id = next[i];
                    Row row;
                    if (!rows.TryGetValue(id, out row)) rows.Add(id, row = new Row(this, id));
                    Place(tiles, row.Frame, i);
                }
                order.Clear(); order.AddRange(next);
                ArrangeTiles();
            }
            foreach (string id in order)
            {
                WidgetReading value = null;
                if (values != null) values.TryGetValue(id, out value);
                rows[id].Update(value);
            }
            empty.Visibility = order.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ArrangeTiles()
        {
            int columns = twoColumns ? 2 : 1;
            if (tiles.ColumnDefinitions.Count != columns)
            {
                tiles.ColumnDefinitions.Clear();
                for (int i = 0; i < columns; i++) tiles.ColumnDefinitions.Add(new ColumnDefinition());
            }
            var placements = TileLayout.Place(order.Count, twoColumns, i => IsFull(order[i]));
            int expandedIndex = expanded == null ? -1 : order.IndexOf(expanded);
            int activeRow = expandedIndex < 0 ? -1 : placements[expandedIndex].Row;
            int rowCount = placements.Length == 0 ? 0 : placements[placements.Length - 1].Row + 1;
            if (activeRow >= 0) rowCount++;
            while (tiles.RowDefinitions.Count < rowCount) tiles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            while (tiles.RowDefinitions.Count > rowCount) tiles.RowDefinitions.RemoveAt(tiles.RowDefinitions.Count - 1);
            for (int i = 0; i < order.Count; i++)
            {
                var tile = rows[order[i]].Frame;
                Grid.SetRow(tile, placements[i].Row + (activeRow >= 0 && placements[i].Row > activeRow ? 1 : 0));
                Grid.SetColumn(tile, placements[i].Column);
                Grid.SetColumnSpan(tile, placements[i].Span);
            }
            if (activeRow < 0) return;
            Grid.SetRow(drawer, activeRow + 1); Grid.SetColumnSpan(drawer, columns);
            // Put the drawer after both tiles in the selected row for keyboard navigation.
            int drawerIndex = Array.FindLastIndex(placements, slot => slot.Row == activeRow) + 1;
            var focused = drawer.IsKeyboardFocusWithin ? Keyboard.FocusedElement as UIElement : null;
            Place(tiles, drawer, drawerIndex);
            if (focused != null && !focused.IsKeyboardFocused) focused.Focus();
        }

        private void UpdateDetailHeading(string id, WidgetReading value)
        {
            detailTitle.Text = WidgetCatalog.Title(id) + "详情";
            drawer.SetResourceReference(Border.BackgroundProperty, id == "system" ? "Canvas" : "Raised");
            detailChart.Update(value);
            detailChart.Visibility = detailChart.HasData ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Open(string id)
        {
            Row row;
            if (id == null || !rows.TryGetValue(id, out row)) return;
            if (id == "feed") { if (OpenReader != null) OpenReader(); return; }
            if (id == "quota") { PositionTile(row, 4, false); return; }
            var anchor = VisibleTileY(row);
            if (expanded == id)
            {
                if (!anchor.HasValue) PositionTile(row, 4, true);
                return;
            }
            if (expanded != null)
            {
                var old = rows[expanded];
                detailContent.Children.Remove(old.Body);
                old.SetExpanded(false);
            }
            expanded = id;
            tileAnchor = anchor;
            detailContent.Children.Add(row.Body);
            row.SetExpanded(true);
            ArrangeTiles();
            row.ShowDetail();
            PositionTile(row, anchor ?? 4, true);
        }

        private void CloseDetail(bool restoreFocus)
        {
            if (expanded == null) return;
            Row row = rows[expanded];
            double desiredY = tileAnchor ?? VisibleTileY(row) ?? 4;
            detailContent.Children.Remove(row.Body);
            tiles.Children.Remove(drawer);
            expanded = null;
            tileAnchor = null;
            row.SetExpanded(false);
            ArrangeTiles();
            if (!restoreFocus) return;
            row.Button.Focus();
            PositionTile(row, desiredY, false);
        }

        private double? VisibleTileY(Row row)
        {
            if (viewport.ActualHeight > 0 && (!viewport.IsArrangeValid || !row.Frame.IsArrangeValid)) viewport.UpdateLayout();
            if (!row.Frame.IsArrangeValid || viewport.ViewportHeight <= 0) return null;
            double y = row.Frame.TranslatePoint(new Point(), viewport).Y;
            return y < viewport.ViewportHeight && y + row.Frame.ActualHeight > 0 ? (double?)y : null;
        }

        private void PositionTile(Row row, double desiredY, bool revealDetail)
        {
            if (viewport.ActualHeight <= 0) return;
            viewport.UpdateLayout();
            if (viewport.ViewportHeight <= 0 || !row.Frame.IsArrangeValid) return;
            double y = row.Frame.TranslatePoint(new Point(), viewport).Y;
            if (revealDetail)
            {
                double gap = drawer.TranslatePoint(new Point(), viewport).Y - y;
                double preview = Math.Min(72, viewport.ViewportHeight / 3);
                desiredY = Math.Min(desiredY, viewport.ViewportHeight - gap - preview);
            }
            viewport.ScrollToVerticalOffset(Math.Max(0, viewport.VerticalOffset + y - desiredY));
        }

        // Keep the existing controls when data changes. WPF then retains focus and scroll offsets.
        internal static bool Place(Panel parent, UIElement item, int index)
        {
            if (index < parent.Children.Count && parent.Children[index] == item) return false;
            if (parent.Children.Contains(item)) parent.Children.Remove(item);
            parent.Children.Insert(index, item);
            return true;
        }

        private static TextBlock Label(string text, double size, string role, bool bold = false)
        {
            var block = new TextBlock { Text = text, FontSize = size,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis };
            block.SetResourceReference(TextBlock.ForegroundProperty, role);
            return block;
        }

        private static Button Button(string content, string name, Action action)
        {
            var btn = Ui.Button(content, name, delegate { action(); });
            btn.SetResourceReference(Control.ForegroundProperty, "Ink");
            btn.Padding = new Thickness(7, 3, 7, 3);
            btn.FontSize = 12;
            return btn;
        }

        private static Border Frame(UIElement child, string role, Thickness line)
        {
            var frame = new Border { Child = child, BorderThickness = line };
            frame.SetResourceReference(Border.BackgroundProperty, role);
            frame.SetResourceReference(Border.BorderBrushProperty, "Line");
            return frame;
        }

        private static Border Icon(string id, bool brand = false)
        {
            string path;
            switch (id)
            {
                case "quota": path = "M2,4 H17 V14 H2 Z M2,7 H17 M5,11 H9"; break;
                case "system": path = "M1,2 H17 V13 H1 Z M6,17 H12 M9,14 V17 M3,8 H6 L8,4 L11,10 L13,7 H15"; break;
                case "cpu": path = "M4,4 H14 V14 H4 Z M7,7 H11 V11 H7 Z M7,1 V4 M11,1 V4 M7,14 V17 M11,14 V17 M1,7 H4 M1,11 H4 M14,7 H17 M14,11 H17"; break;
                case "memory": path = "M1,4 H17 V13 H1 Z M4,7 V10 M7,7 V10 M10,7 V10 M13,7 V10 M4,13 V16 M8,13 V16 M12,13 V16"; break;
                case "network": path = "M2,5 H16 M13,2 L16,5 L13,8 M16,13 H2 M5,10 L2,13 L5,16"; break;
                case "disk": path = "M4,3 H14 L17,12 V15 H1 V12 Z M1,11 H17 M12,13 H14"; break;
                case "battery": path = "M1,5 H14 V13 H1 Z M16,8 V10 M4,8 V10 M7,8 V10"; break;
                case "clock": path = "M9,1 A8,8 0 1 0 9.1,1 Z M9,4 V9 L12,11"; break;
                case "feed": path = "M2,5 C9,5 13,9 13,16 M2,1 C12,1 17,7 17,16 M2,10 C5,10 8,13 8,16 M2,15 L3,16"; break;
                case "overview": path = "M1,10 H5 L8,3 L11,14 L14,7 H18"; break;
                default: path = "M3,2 H15 V16 H3 Z M6,6 H12 M6,9 H12 M6,12 H11"; break;
            }
            var symbol = new Path { Data = Geometry.Parse(path), Width = 14.5, Height = 14.5, Stretch = Stretch.Uniform,
                StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round, StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round };
            symbol.SetResourceReference(Shape.StrokeProperty, brand ? "OnMark" : "Ink");
            var bg = new Border { Width = 25, Height = 25, CornerRadius = new CornerRadius(6), Child = symbol,
                VerticalAlignment = VerticalAlignment.Center };
            bg.SetResourceReference(Border.BackgroundProperty, brand ? "Mark" : id == "feed" || id == "memory" ? "BadgeIris" :
                id == "network" || id == "battery" ? "BadgeSage" : id == "cpu" || id == "clock" ? "BadgeBlue" : "BadgeMauve");
            return bg;
        }

        private sealed class Row
        {
            internal readonly Border Frame, Body;
            internal readonly Button Button;
            private readonly WidgetHubView hub;
            private readonly string id, title;
            private readonly TextBlock summary = Label("", 23, "Ink", true), caption = Label("", 11, "Secondary"),
                preview = Label("", 12, "Secondary"), headerStatus = Label("", 10.5, "Secondary"), detail = Label("", 13, "Ink");
            private readonly TextBlock disclosure = Label("\uE70D", 10, "Secondary");
            private readonly Grid metrics = new Grid();
            private readonly Chart graph = new Chart();
            private readonly StackPanel extra = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            private readonly SystemCard system;
            private readonly WorldClockView world;
            private readonly QuotaDetailView quotas;
            private WidgetReading current;

            internal Row(WidgetHubView hub, string id)
            {
                this.hub = hub; this.id = id; title = WidgetCatalog.Title(id) ?? id;
                var layout = new Grid();
                var menu = CreateWidthMenu();
                if (id == "quota")
                {
                    quotas = new QuotaDetailView(hub.Moves);
                    Button = CreateQuotaLayout(layout);
                }
                else
                {
                    Button = CreateTileButton(layout);
                    if (id == "system")
                    {
                        AddTwoRows(layout);
                        system = new SystemCard(delegate {
                            if (hub.expanded == id) hub.CloseDetail(true); else hub.Open(id);
                        }, delegate {
                            if (hub.expanded != id) hub.Open(id);
                            system.ToggleNetwork();
                        }, hub.Moves);
                        Grid.SetRow(system.Overview, 1); layout.Children.Add(system.Overview);
                        Button.Padding = new Thickness(10, 8, 11, 0);
                    }
                }
                Button.ContextMenu = menu;
                var more = WidgetHubView.Button("···", title + "卡片布局", delegate { });
                more.ContextMenu = menu;
                more.Padding = new Thickness(0); more.Width = 24; more.Height = 20;
                more.FontSize = 14; more.FontWeight = FontWeights.Bold;
                more.ToolTip = "卡片布局"; more.HorizontalAlignment = HorizontalAlignment.Right;
                more.VerticalAlignment = VerticalAlignment.Top; more.Margin = new Thickness(0, 8, 7, 0);
                more.Click += delegate { menu.PlacementTarget = more; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
                layout.Children.Add(more);
                Frame = WidgetHubView.Frame(layout, quotas == null ? "Raised" : "Canvas", new Thickness(1));
                Frame.ContextMenu = menu;
                Frame.VerticalAlignment = VerticalAlignment.Top;
                Frame.CornerRadius = new CornerRadius(9); Frame.Margin = new Thickness(4);
                AutomationProperties.SetName(Frame, title + "卡片");
                hub.AddTileDrag(id, Frame, layout);

                if (quotas != null) return;
                var reading = new StackPanel { Margin = new Thickness(12, 8, 12, 10) };
                detail.TextWrapping = TextWrapping.Wrap; detail.TextTrimming = TextTrimming.None;
                reading.Children.Add(detail);
                if (system != null) reading.Children.Add(system.Detail);
                if (id == "clock")
                {
                    world = new WorldClockView(hub.Moves);
                    reading.Children.Add(world);
                }
                Body = new Border { Child = reading };
            }

            private static void AddTwoRows(Grid layout)
            {
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }

            private DockPanel Header()
            {
                var header = new DockPanel();
                var icon = Icon(id); icon.Width = icon.Height = 21;
                icon.Margin = new Thickness(0, 0, 6, 0); DockPanel.SetDock(icon, Dock.Left); header.Children.Add(icon);
                var heading = Label(title, 12, "Ink", true);
                DockPanel.SetDock(heading, Dock.Left); header.Children.Add(heading);
                return header;
            }

            private Button CreateQuotaLayout(Grid layout)
            {
                AddTwoRows(layout);
                var top = new DockPanel { Margin = new Thickness(10, 7, 58, 0) };
                var shortcut = WidgetHubView.Button("小窗 ↗", "打开额度小窗", delegate { hub.openQuota("quota"); });
                shortcut.Padding = new Thickness(4, 2, 4, 2);
                shortcut.SetResourceReference(Control.ForegroundProperty, "Accent");
                DockPanel.SetDock(shortcut, Dock.Right); top.Children.Add(shortcut);
                var titlePanel = Header();
                var icon = titlePanel.Children[0];
                titlePanel.SizeChanged += delegate {
                    icon.Visibility = titlePanel.ActualWidth < 74 ? Visibility.Collapsed : Visibility.Visible;
                };
                top.Children.Add(titlePanel);
                layout.Children.Add(top);
                var body = new StackPanel { Margin = new Thickness(8, 2, 8, 8) };
                headerStatus.TextTrimming = TextTrimming.None; headerStatus.TextWrapping = TextWrapping.Wrap;
                detail.TextWrapping = TextWrapping.Wrap; detail.TextTrimming = TextTrimming.None;
                detail.Margin = new Thickness(2, 3, 2, 0);
                body.Children.Add(headerStatus); body.Children.Add(detail); body.Children.Add(quotas);
                Grid.SetRow(body, 1); layout.Children.Add(body);
                return shortcut;
            }

            private Button CreateTileButton(Grid layout)
            {
                var tile = WidgetHubView.Button("", "查看" + title, delegate {
                    if (hub.expanded == id) hub.CloseDetail(true);
                    else hub.Open(id);
                });
                tile.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                tile.VerticalContentAlignment = VerticalAlignment.Center;
                tile.Padding = new Thickness(11, 8, 11, 9);
                var content = new StackPanel();
                var header = Header(); header.Margin = new Thickness(0, 0, 65, 5);
                headerStatus.Margin = new Thickness(8, 0, 0, 0);
                header.Children.Add(headerStatus);
                content.Children.Add(header);
                metrics.ColumnDefinitions.Add(new ColumnDefinition());
                metrics.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0) });
                metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                metrics.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var primary = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                summary.FontSize = id == "feed" || id == "network" ? 16 : 23;
                primary.Children.Add(summary);
                caption.Margin = new Thickness(0, 2, 0, 0); primary.Children.Add(caption);
                metrics.Children.Add(primary);
                graph.Height = 30; extra.Children.Add(graph);
                preview.LineHeight = 17; preview.MaxHeight = 34; preview.TextWrapping = TextWrapping.Wrap;
                extra.Children.Add(preview); metrics.Children.Add(extra);
                metrics.SizeChanged += delegate { SetWidth(); };
                if (id != "system") content.Children.Add(metrics);
                tile.Content = content;
                layout.Children.Add(tile);
                disclosure.FontFamily = new FontFamily("Segoe MDL2 Assets");
                if (id == "feed") disclosure.Text = "\uE8A7";
                disclosure.HorizontalAlignment = HorizontalAlignment.Right;
                disclosure.VerticalAlignment = VerticalAlignment.Top;
                disclosure.Margin = new Thickness(0, 13, 62, 0);
                disclosure.IsHitTestVisible = false;
                layout.Children.Add(disclosure);
                return tile;
            }

            internal void SetExpanded(bool open)
            {
                Frame.SetResourceReference(Border.BorderBrushProperty, open ? "Accent" : "Line");
                disclosure.Text = open ? "\uE70E" : "\uE70D";
                if (!open && system != null) system.CollapseNetwork();
                AutomationProperties.SetItemStatus(Button, open ? "已展开" : "已收起");
                UpdateHelp(open);
            }

            private void UpdateHelp(bool open)
            {
                string status = current == null ? "" : current.Status;
                if (id == "feed") { AutomationProperties.SetHelpText(Button, "在独立窗口打开订阅阅读器"); return; }
                AutomationProperties.SetHelpText(Button, summary.Text + (string.IsNullOrEmpty(status) ? "" : " · " + status) +
                    (open ? " · 再次点击收起详情" : " · 点击展开详情"));
            }

            private ContextMenu CreateWidthMenu()
            {
                var menu = new ContextMenu();
                var full = new MenuItem { Header = "独占一行", IsCheckable = true };
                var half = new MenuItem { Header = "半行并排", IsCheckable = true };
                full.Click += delegate { if (hub.SetFull != null) hub.SetFull(id, true); };
                half.Click += delegate { if (hub.SetFull != null) hub.SetFull(id, false); };
                menu.Items.Add(full); menu.Items.Add(half);
                menu.Opened += delegate {
                    full.IsChecked = hub.IsFull(id); half.IsChecked = !full.IsChecked;
                    full.IsEnabled = half.IsEnabled = hub.SetFull != null;
                };
                return menu;
            }

            private void SetWidth()
            {
                bool story = id == "feed";
                bool side = metrics.ActualWidth >= (story ? 412 : 215);
                bool hasExtra = graph.Visibility == Visibility.Visible || preview.Visibility == Visibility.Visible;
                metrics.ColumnDefinitions[1].Width = side && hasExtra ?
                    new GridLength(story ? .85 : .6, GridUnitType.Star) : new GridLength(0);
                Grid.SetRow(extra, side ? 0 : 1); Grid.SetColumn(extra, side ? 1 : 0);
                extra.Margin = new Thickness(side ? 14 : 0, !side && hasExtra ? 4 : 0, 0, 0);
                graph.Height = side ? 31 : 16;
                summary.TextWrapping = id == "network" || id == "feed" ? TextWrapping.Wrap : TextWrapping.NoWrap;
                summary.MaxHeight = 45;
            }

            internal void Update(WidgetReading value)
            {
                current = value;
                if (quotas != null)
                {
                    bool structured = value != null && value.QuotaAccounts != null;
                    quotas.Visibility = structured ? Visibility.Visible : Visibility.Collapsed;
                    detail.Visibility = structured ? Visibility.Collapsed : Visibility.Visible;
                    if (structured) quotas.Update(value.QuotaAccounts);
                    else detail.Text = value != null && !string.IsNullOrWhiteSpace(value.Detail) ? value.Detail : "等待读取额度明细。";
                    headerStatus.Text = structured || value == null ? "" : value.Status ?? "";
                    headerStatus.Visibility = string.IsNullOrWhiteSpace(headerStatus.Text) ? Visibility.Collapsed : Visibility.Visible;
                    headerStatus.SetResourceReference(TextBlock.ForegroundProperty, value != null && value.Failed ? "Warning" : "Secondary");
                    return;
                }
                summary.Text = value == null || string.IsNullOrWhiteSpace(value.Summary) ? "等待读取" : value.Summary;
                string status = value == null ? "" : value.Status ?? "";
                headerStatus.Text = id == "system" || (value != null && value.Failed) ? status : "";
                headerStatus.SetResourceReference(TextBlock.ForegroundProperty, value != null && value.Failed ? "Warning" : "Secondary");
                headerStatus.Visibility = headerStatus.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
                string info = value == null ? "" : value.Detail ?? "";
                if (id == "feed")
                {
                    summary.Text = "打开阅读器";
                    caption.Text = ""; preview.Text = ""; headerStatus.Visibility = Visibility.Collapsed;
                }
                else
                {
                    caption.Text = id == "memory" && !string.IsNullOrWhiteSpace(info) ? info.Split('\n')[0].Trim() : status;
                    preview.Text = id == "clock" ? info.Split('\n').Skip(1).FirstOrDefault() ?? "" : "";
                }
                caption.Visibility = string.IsNullOrWhiteSpace(caption.Text) ? Visibility.Collapsed : Visibility.Visible;
                preview.Visibility = string.IsNullOrWhiteSpace(preview.Text) ? Visibility.Collapsed : Visibility.Visible;
                graph.Update(value);
                graph.Visibility = graph.HasData ? Visibility.Visible : Visibility.Collapsed;
                SetWidth();
                Button.ToolTip = title + " · " + summary.Text;
                if (system != null) system.Update(value);
                UpdateHelp(hub.expanded == id);
                if (hub.expanded == id) ShowDetail();
            }

            internal void ShowDetail()
            {
                hub.UpdateDetailHeading(id, current);
                UpdateDetail();
            }

            private void UpdateDetail()
            {
                string info = current == null ? null : current.Detail;
                detail.Text = string.IsNullOrWhiteSpace(info) ? current == null ? "等待读取。" : summary.Text : info;
                detail.Visibility = system == null && world == null ? Visibility.Visible : Visibility.Collapsed;
                if (system != null) system.UpdateDetail(current);
                if (world != null) world.Update(current != null && current.InstantUtc.HasValue ? current.InstantUtc.Value : DateTime.UtcNow);
            }
        }

        private sealed class Chart : FrameworkElement
        {
            private static readonly DependencyProperty AccentProperty = DependencyProperty.Register(
                "Accent", typeof(Brush), typeof(Chart), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
            private double[] samples = new double[0];
            private double? fraction;
            internal bool HasData { get { return samples.Length > 1 || fraction.HasValue; } }

            internal Chart() { SetResourceReference(AccentProperty, "Meter"); }

            internal void Update(WidgetReading value)
            {
                fraction = value == null ? null : value.Fraction;
                if (fraction.HasValue && !Finite(fraction.Value)) fraction = null;
                samples = value == null || value.History == null ? new double[0] :
                    value.History.Skip(Math.Max(0, value.History.Count - 60)).Where(Finite).ToArray();
                InvalidateVisual();
            }

            private static bool Finite(double d) { return !double.IsNaN(d) && !double.IsInfinity(d); }

            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight;
                if (w < 2 || h < 2 || !HasData) return;
                var accent = (Brush)GetValue(AccentProperty);
                if (samples.Length < 2)
                {
                    dc.DrawRoundedRectangle(Palette.Brush("Track"), null, new Rect(0, h / 2 - 2, w, 4), 2, 2);
                    dc.DrawRoundedRectangle(accent, null, new Rect(0, h / 2 - 2, w * Math.Max(0, Math.Min(fraction.Value, 1)), 4), 2, 2);
                    return;
                }
                // CPU and memory samples are percentages. Throughput uses its own peak above zero.
                double high = fraction.HasValue ? 100 : Math.Max(1, samples.Max());
                var line = new StreamGeometry();
                Point last = new Point();
                using (var ctx = line.Open())
                {
                    for (int i = 0; i < samples.Length; i++)
                    {
                        double ratio = Math.Max(0, Math.Min(1, samples[i] / high));
                        last = new Point(2 + (w - 4) * i / (samples.Length - 1), h - 2 - (h - 4) * ratio);
                        if (i == 0) ctx.BeginFigure(last, true, false); else ctx.LineTo(last, true, false);
                    }
                    // The sides close the area, but only the sampled curve receives a stroke.
                    ctx.LineTo(new Point(last.X, h - 1), false, false);
                    ctx.LineTo(new Point(2, h - 1), false, false);
                }
                dc.DrawLine(new Pen(Palette.Brush("Track"), 1), new Point(0, h - 2), new Point(w, h - 2));
                dc.PushOpacity(.13); dc.DrawGeometry(accent, null, line); dc.Pop();
                dc.DrawGeometry(null, new Pen(accent, 1.5) { LineJoin = PenLineJoin.Round }, line);
                dc.DrawEllipse(accent, null, last, 1.75, 1.75);
            }
        }
    }
}

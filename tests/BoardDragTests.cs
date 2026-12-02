using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class BoardDragTests
    {
        internal static void Run(string directory)
        {
            var store = new Store(directory);
            var prefs = store.Load();
            prefs.Widgets = new List<string> { "quota", "system", "clock", "feed" };
            prefs.TileWidths = TileLayout.WithWidth(null, TileLayout.WidgetKey("quota"), false);
            prefs.TileWidths = TileLayout.WithWidth(prefs.TileWidths, TileLayout.WidgetKey("system"), false);
            prefs.WidgetWidth = 900; prefs.WidgetHeight = 620;
            store.Save(prefs);
            using (var dashboard = new Dashboard(store, prefs, false))
            {
                var root = Layout(dashboard);
                var system = Named<Border>(root, "系统状态卡片");
                var quota = Named<Border>(root, "AI 额度卡片");
                Expect(Grid.GetColumn(system) == 1 && Grid.GetColumn(quota) == 0, "Initial half-card placement");
                var open = Named<Button>(root, "查看系统状态");
                open.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout(dashboard);
                var close = Named<Button>(root, "收起详情");
                Expect(TileReorder.MoveRelative(system, -1), "Moving the dashboard module");
                Layout(dashboard);
                Expect(ReferenceEquals(close, Named<Button>(root, "收起详情")) && Grid.GetColumn(system) == 0 && Grid.GetColumn(quota) == 1,
                    "Module movement preserves the drawer and pairs the half-cards in their new order");
                var network = Named<Button>(root, "展开网络详情");
                var memory = Named<Button>(root, "查看内存所在的系统状态");
                Expect(TileReorder.MoveRelative(network, -1), "Network item moves before memory");
                Layout(dashboard);
                Expect(Grid.GetRow(network) < Grid.GetRow(memory), "System overview slots follow new order");
                var networkDetail = Named<Border>(root, "网络明细");
                Expect(TileReorder.MoveRelative(networkDetail, -1), "System detail can reorder its overview");
                Layout(dashboard);
                Expect(Grid.GetRow(network) == 0 && Grid.GetColumn(network) == 0 && Grid.GetColumn(networkDetail) == 0,
                    "Overview and open detail share one ordering");
                var disk = store.Load();
                Expect(disk.Widgets.SequenceEqual(new[] { "system", "quota", "clock", "feed" }) &&
                    disk.ItemOrders["system/parts"].SequenceEqual(new[] { "network", "cpu", "memory", "disk" }) &&
                    !TileLayout.WidgetFull(disk, "quota") && !TileLayout.WidgetFull(disk, "system"),
                    "Encrypted storage preserves board order, nested order and both saved widths");
            }
            using (var reopened = new Dashboard(store, store.Load(), false))
            {
                var root = Layout(reopened);
                var net = Named<Button>(root, "展开网络详情");
                Expect(Grid.GetColumn(Named<Border>(root, "系统状态卡片")) == 0 && Grid.GetRow(net) == 0 && Grid.GetColumn(net) == 0,
                    "Reopening the dashboard restores both drag levels");
            }
            var moves = new TileReorder();
            List<string> saved = null, visible = null;
            bool allow = false;
            var history = new Dictionary<string, List<string>> { { "group", new List<string> { "a", "hidden", "b", "c" } } };
            moves.Configure(history, (group, next) => { if (allow) saved = next; return allow; });
            var current = new List<string> { "a", "b", "c" };
            Expect(!moves.Move("group", current, "a", "c", true, next => visible = next) && visible == null &&
                moves.Ordered("group", current).SequenceEqual(current), "Refused save leaves the visible and stored order intact");
            allow = true;
            Expect(moves.Move("group", current, "a", "c", true, next => visible = next) &&
                saved.SequenceEqual(new[] { "b", "hidden", "c", "a" }) && visible.SequenceEqual(new[] { "b", "c", "a" }),
                "Dropping after the last item keeps the place of a temporarily missing item");
        }

        private static FrameworkElement Layout(Dashboard dashboard)
        {
            var root = (FrameworkElement)dashboard.Window.Content;
            Size size = new Size(dashboard.Window.Width, dashboard.Window.Height);
            root.Measure(size); root.Arrange(new Rect(size)); root.UpdateLayout();
            return root;
        }

        private static T Named<T>(DependencyObject root, string name) where T : FrameworkElement
        {
            return Children(root).OfType<T>().Single(item => AutomationProperties.GetName(item) == name);
        }

        private static IEnumerable<DependencyObject> Children(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var nested in Children(child)) yield return nested;
            }
        }

        private static void Expect(bool pass, string message)
        {
            if (!pass) throw new Exception("Board drag test: " + message);
        }
    }
}

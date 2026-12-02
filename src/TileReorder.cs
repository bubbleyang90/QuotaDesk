using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace QuotaDesk
{
    // A drag belongs to one board and one semantic group. Only the item key is
    // needed to reorder it. No quota readings or account data enter the OS drag payload.
    internal sealed class TileReorder
    {
        private const string Format = "QuotaDesk.LocalReorder";
        private const string Board = "board";
        private sealed class Item
        {
            internal TileReorder Owner;
            internal FrameworkElement Target;
            internal string Key;
            internal Func<string> Scope;
            internal Func<List<string>> Visible;
            internal Action<List<string>> Apply;
        }
        private static readonly DependencyProperty ItemProperty = DependencyProperty.RegisterAttached(
            "ReorderItem", typeof(Item), typeof(TileReorder), new PropertyMetadata(null));
        private static readonly DependencyProperty HandleProperty = DependencyProperty.RegisterAttached(
            "ReorderHandle", typeof(Item), typeof(TileReorder), new PropertyMetadata(null));
        private Dictionary<string, List<string>> saved = new Dictionary<string, List<string>>();
        private Func<string, List<string>, bool> persist;
        private FrameworkElement root;
        private Item pending, active;
        private string activeScope;
        private Point pressed;
        private InsertLine line;
        private AdornerLayer layer;

        internal void Configure(Dictionary<string, List<string>> initial, Func<string, List<string>, bool> save)
        {
            saved = initial == null ? new Dictionary<string, List<string>>() : new Dictionary<string, List<string>>(initial);
            persist = save;
        }

        internal List<string> Ordered(string scope, IEnumerable<string> ids)
        {
            var current = ids.Where(k => !string.IsNullOrEmpty(k)).Distinct().ToList();
            List<string> stored;
            if (!saved.TryGetValue(scope, out stored) || stored == null) return current;
            var available = new HashSet<string>(current);
            return stored.Where(available.Remove).Concat(current.Where(available.Remove)).ToList();
        }

        internal bool Move(string scope, IList<string> visible, string source, string target, bool after, Action<List<string>> apply)
        {
            if (string.IsNullOrEmpty(scope) || source == target || !visible.Contains(source) || !visible.Contains(target)) return false;
            var next = visible.ToList();
            next.Remove(source);
            next.Insert(next.IndexOf(target) + (after ? 1 : 0), source);
            if (next.SequenceEqual(visible)) return false;
            var stored = next;
            List<string> previous;
            if (scope != Board && saved.TryGetValue(scope, out previous) && previous != null)
            {
                // Preserve temporarily absent members such as an account waiting for its next reading.
                var inGroup = new HashSet<string>(next);
                var queue = new Queue<string>(next);
                stored = new List<string>();
                foreach (string key in previous.Where(k => !string.IsNullOrEmpty(k)).Distinct())
                    stored.Add(inGroup.Contains(key) ? queue.Dequeue() : key);
                stored.AddRange(queue);
            }
            if (persist != null && !persist(scope, stored)) return false;
            if (scope != Board) saved[scope] = stored;
            apply(next);
            return true;
        }

        internal void Connect(FrameworkElement host, ScrollViewer scroll)
        {
            root = host;
            host.PreviewMouseLeftButtonDown += delegate { pending = null; };
            host.PreviewMouseLeftButtonUp += delegate { pending = null; };
            host.PreviewMouseMove += OnMouseMove;
            host.AllowDrop = true;
            var timer = new Stopwatch();
            host.PreviewDragOver += delegate(object sender, DragEventArgs e) {
                if (active == null || (timer.IsRunning && timer.ElapsedMilliseconds < 45)) return;
                double y = e.GetPosition(scroll).Y;
                if (y < 0 || y > scroll.ActualHeight) return;
                double edge = Math.Min(36, scroll.ActualHeight / 5);
                double delta = y < edge ? -18 : y > scroll.ActualHeight - edge ? 18 : 0;
                if (delta != 0) { scroll.ScrollToVerticalOffset(scroll.VerticalOffset + delta); timer.Restart(); }
            };
            host.DragOver += delegate(object sender, DragEventArgs e) {
                ClearLine(); e.Effects = DragDropEffects.None; e.Handled = true;
            };
        }

        internal void Attach(FrameworkElement target, FrameworkElement handle, Func<string> scope, string id,
            Func<List<string>> visibleOrder, Action<List<string>> apply, string title)
        {
            var item = (Item)target.GetValue(ItemProperty);
            if (item == null)
            {
                item = new Item { Owner = this, Target = target };
                target.SetValue(ItemProperty, item);
                target.AllowDrop = true;
                target.DragOver += OnDragOver;
                target.Drop += OnDrop;
                target.DragLeave += delegate { if (line != null && line.AdornedElement == target) ClearLine(); };
            }
            item.Key = id; item.Scope = scope; item.Visible = visibleOrder; item.Apply = apply;
            if (handle.GetValue(HandleProperty) == null)
            {
                handle.PreviewMouseLeftButtonDown += OnPress;
                handle.PreviewKeyDown += OnKey;
                handle.Focusable = true;
                handle.Cursor = Cursors.SizeAll;
                if (handle.ToolTip == null) handle.ToolTip = "拖动调整顺序 · Alt + 方向键";
            }
            handle.SetValue(HandleProperty, item);
            AutomationProperties.SetHelpText(handle, "拖动" + title + "调整顺序，或按 Alt 加方向键");
        }

        private void OnPress(object sender, MouseButtonEventArgs e)
        {
            var handle = (FrameworkElement)sender;
            // A nested handle replaces a parent handle during tunnelling.
            pending = (Item)handle.GetValue(HandleProperty);
            pressed = e.GetPosition(root);
        }

        private void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton != MouseButtonState.Pressed) { pending = null; return; }
            if (pending == null || active != null) return;
            Point position = e.GetPosition(root);
            if (Math.Abs(position.X - pressed.X) < SystemParameters.MinimumHorizontalDragDistance &&
                Math.Abs(position.Y - pressed.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var source = pending;
            pending = null;
            if (!source.Target.IsVisible || source.Visible().Count < 2) return;
            active = source; activeScope = source.Scope();
            e.Handled = true;
            Mouse.Capture(null);
            try
            {
                var payload = new DataObject();
                payload.SetData(Format, "move", false);
                DragDrop.DoDragDrop(source.Target, payload, DragDropEffects.Move);
            }
            finally { active = null; activeScope = null; ClearLine(); }
        }

        private static void OnKey(object sender, KeyEventArgs e)
        {
            if (Keyboard.Modifiers != ModifierKeys.Alt) return;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            int delta = key == Key.Up || key == Key.Left ? -1 : key == Key.Down || key == Key.Right ? 1 : 0;
            if (delta == 0) return;
            var handle = (FrameworkElement)sender;
            var item = (Item)handle.GetValue(HandleProperty);
            if (item != null && MoveRelative(item.Target, delta))
            {
                handle.Focus();
                handle.BringIntoView();
            }
            e.Handled = true;
        }

        internal static bool MoveRelative(FrameworkElement target, int delta)
        {
            var item = (Item)target.GetValue(ItemProperty);
            if (item == null || (delta != -1 && delta != 1)) return false;
            var ids = item.Visible();
            int index = ids.IndexOf(item.Key), other = index + delta;
            return index >= 0 && other >= 0 && other < ids.Count &&
                item.Owner.Move(item.Scope(), ids, item.Key, ids[other], delta > 0, item.Apply);
        }

        private bool Accepts(Item item)
        {
            return active != null && active.Key != item.Key && activeScope == active.Scope() && activeScope == item.Scope();
        }

        private void OnDragOver(object sender, DragEventArgs e)
        {
            var target = (FrameworkElement)sender;
            var item = (Item)target.GetValue(ItemProperty);
            if (!Accepts(item)) return;
            bool horizontal = HasHorizontalNeighbour(item);
            bool after = IsAfter(e.GetPosition(target), target, horizontal);
            if (line == null || line.AdornedElement != target || line.HorizontalOrder != horizontal || line.After != after)
            {
                ClearLine();
                layer = AdornerLayer.GetAdornerLayer(target);
                if (layer != null) { line = new InsertLine(target, horizontal, after); layer.Add(line); }
            }
            e.Effects = DragDropEffects.Move; e.Handled = true;
        }

        private void OnDrop(object sender, DragEventArgs e)
        {
            var target = (FrameworkElement)sender;
            var item = (Item)target.GetValue(ItemProperty);
            if (!Accepts(item)) return;
            bool after = IsAfter(e.GetPosition(target), target, HasHorizontalNeighbour(item));
            ClearLine();
            bool moved = Move(activeScope, item.Visible(), active.Key, item.Key, after, item.Apply);
            e.Effects = moved ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        }

        private static bool IsAfter(Point point, FrameworkElement element, bool horizontal)
        {
            return horizontal ? point.X >= element.ActualWidth / 2 : point.Y >= element.ActualHeight / 2;
        }

        private static bool HasHorizontalNeighbour(Item item)
        {
            var parent = VisualTreeHelper.GetParent(item.Target) as Panel;
            if (parent == null) return false;
            Point origin = item.Target.TranslatePoint(new Point(), parent);
            foreach (FrameworkElement other in parent.Children.OfType<FrameworkElement>())
            {
                var peer = (Item)other.GetValue(ItemProperty);
                if (peer == null || peer == item || peer.Scope() != item.Scope() || !other.IsVisible) continue;
                Point position = other.TranslatePoint(new Point(), parent);
                if (Math.Abs(position.Y - origin.Y) < 4 && Math.Abs(position.X - origin.X) > 4) return true;
            }
            return false;
        }

        private void ClearLine()
        {
            if (line != null) { layer.Remove(line); line = null; }
            layer = null;
        }

        private sealed class InsertLine : Adorner
        {
            internal readonly bool HorizontalOrder, After;
            internal InsertLine(FrameworkElement target, bool horizontal, bool after) : base(target)
            { HorizontalOrder = horizontal; After = after; IsHitTestVisible = false; }

            protected override void OnRender(DrawingContext dc)
            {
                double w = AdornedElement.RenderSize.Width, h = AdornedElement.RenderSize.Height;
                if (w < 5 || h < 5) return;
                double x = After ? w - 2 : 2, y = After ? h - 2 : 2;
                dc.DrawLine(new Pen(Palette.Brush("Accent"), 3), HorizontalOrder ? new Point(x, 2) : new Point(2, y),
                    HorizontalOrder ? new Point(x, h - 2) : new Point(w - 2, y));
            }
        }
    }
}

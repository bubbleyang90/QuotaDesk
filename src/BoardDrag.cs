using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuotaDesk
{
    internal sealed partial class WidgetHubView
    {
        internal readonly TileReorder Moves = new TileReorder();

        private void AddTileDrag(string id, Border frame, Grid layout)
        {
            string title = WidgetCatalog.Title(id);
            var handle = Button("", "拖动" + title + "卡片", delegate { });
            handle.Width = 22; handle.Height = 20;
            handle.Padding = new Thickness(1);
            handle.HorizontalAlignment = HorizontalAlignment.Right;
            handle.VerticalAlignment = VerticalAlignment.Top;
            handle.Margin = new Thickness(0, 8, 34, 0);
            handle.SetResourceReference(Control.ForegroundProperty, "Secondary");
            // Six dots distinguish the drag grip from the adjacent layout menu.
            var dots = new System.Windows.Shapes.Path { Width = 8, Height = 12, Stretch = Stretch.Uniform,
                Data = Geometry.Parse("M0,0 h2 v2 h-2 z M4,0 h2 v2 h-2 z M0,4 h2 v2 h-2 z M4,4 h2 v2 h-2 z M0,8 h2 v2 h-2 z M4,8 h2 v2 h-2 z") };
            dots.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Secondary");
            handle.Content = dots;
            layout.Children.Add(handle);
            Moves.Attach(frame, handle, () => "board", id, () => order.ToList(), ReorderCards, title);
        }

        private void ReorderCards(List<string> desired)
        {
            order.Clear(); order.AddRange(desired);
            for (int i = 0; i < order.Count; i++) Place(tiles, rows[order[i]].Frame, i);
            ArrangeTiles();
        }
    }
}

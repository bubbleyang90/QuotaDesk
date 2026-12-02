using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace QuotaDesk
{
    internal static class ThemeEditorTests
    {
        internal static void Run(string images)
        {
            var original = Palette.IsDark;
            try
            {
                foreach (bool dark in new[] { false, true })
                {
                    Palette.Install(Application.Current, dark);
                    var editor = new AccountEditor.Editor(null, Catalog.Find("manual-plan"));
                    var content = (FrameworkElement)editor.Content;
                    content.Measure(new Size(462, double.PositiveInfinity));
                    var height = (int)Math.Ceiling(content.DesiredSize.Height);
                    content.Arrange(new Rect(0, 0, 462, height));
                    content.UpdateLayout();
                    var tree = Descendants(content).ToList();
                    var combo = tree.OfType<ComboBox>().First();
                    var frame = (Border)combo.Template.FindName("Field", combo);
                    Assert(ColorOf(frame.Background) == Palette.Brush("Surface").Color, "combobox field");
                    var popup = (Popup)combo.Template.FindName("PART_Popup", combo);
                    Assert(ColorOf(((Border)popup.Child).Background) == Palette.Brush("Surface").Color, "combobox dropdown");
                    var option = new ComboBoxItem { Content = "账户", IsSelected = true, Style = combo.ItemContainerStyle };
                    option.ApplyTemplate();
                    var selection = (Border)option.Template.FindName("Fill", option);
                    Assert(ColorOf(selection.Background) == Palette.Brush("TabFill").Color &&
                        ColorOf(option.Foreground) == Palette.Brush("Ink").Color, "combobox option");

                    combo.IsEnabled = false;
                    Assert(ColorOf(frame.Background) == Palette.Brush("Raised").Color, "disabled provider field");
                    combo.IsEnabled = true;
                    var alias = tree.OfType<TextBox>().First(t => t.GetType() == typeof(TextBox));
                    Assert(ColorOf(alias.CaretBrush) == Palette.Brush("Ink").Color &&
                        ColorOf(alias.SelectionBrush) == Palette.Brush("Primary").Color &&
                        ColorOf(alias.SelectionTextBrush) == Palette.Brush("OnPrimary").Color, "text selection and caret");
                    var date = tree.OfType<DatePicker>().Single();
                    var dateBox = (DatePickerTextBox)date.Template.FindName("PART_TextBox", date);
                    Assert(ColorOf(date.Background) == Colors.White && ColorOf(dateBox.CaretBrush).R < 80,
                        "date input has dark ink on light canvas");
                    var calendar = new System.Windows.Controls.Calendar { Style = date.CalendarStyle };
                    Assert(ColorOf(calendar.Background) == Colors.White && ColorOf(calendar.Foreground).R < 80, "calendar popup");
                    var target = new RenderTargetBitmap(462, height, 96, 96, PixelFormats.Pbgra32);
                    target.Render(content);
                    var png = new PngBitmapEncoder();
                    png.Frames.Add(BitmapFrame.Create(target));
                    using (var file = File.Create(Path.Combine(images, dark ? "editor-dark.png" : "editor-light.png"))) png.Save(file);
                    editor.Close();
                }
            }
            finally { Palette.Install(Application.Current, original); }
        }

        private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                yield return child;
                foreach (var e in Descendants(child)) yield return e;
            }
        }

        private static Color ColorOf(Brush brush)
        {
            var solid = brush as SolidColorBrush;
            if (solid == null) throw new Exception("Account editor theme brush absent.");
            return solid.Color;
        }

        private static void Assert(bool ok, string control)
        {
            if (!ok) throw new Exception("Account editor theme mismatch: " + control);
        }
    }
}

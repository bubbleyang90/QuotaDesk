using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Shapes;

namespace QuotaDesk
{
    internal sealed class QuotaRingMetric : Grid
    {
        private const double Diameter = 40;
        private const double Stroke = 3;
        private readonly Grid face = new Grid { Width = Diameter, Height = Diameter };
        private readonly Path arc = new Path { Fill = null, StrokeThickness = Stroke, Stretch = Stretch.None };
        private readonly TextBlock center = Text(11, "Ink", FontWeights.SemiBold);
        private readonly TextBlock label = Text(11.5, "Ink", FontWeights.Medium);
        private readonly TextBlock amount = Text(16, "Ink", FontWeights.SemiBold);
        private readonly TextBlock ceiling = Text(10.5, "Secondary", FontWeights.Normal);
        private readonly TextBlock reset = Text(10.5, "Secondary", FontWeights.Normal);
        private readonly StackPanel copy = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

        // The actual sweep of the ring. A missing ratio means that the source supplied no valid scale.
        internal double? Fraction { get; private set; }

        internal QuotaRingMetric()
        {
            Margin = new Thickness(0, 2, 0, 2);
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition());
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var track = new Ellipse { StrokeThickness = Stroke };
            track.SetResourceReference(Shape.StrokeProperty, "RingTrack");
            face.Children.Add(track);
            face.Children.Add(arc);
            center.TextWrapping = TextWrapping.NoWrap;
            center.HorizontalAlignment = HorizontalAlignment.Center;
            center.VerticalAlignment = VerticalAlignment.Center;
            Typography.SetNumeralAlignment(center, FontNumeralAlignment.Tabular);
            face.Children.Add(center);
            face.HorizontalAlignment = HorizontalAlignment.Left;
            face.VerticalAlignment = VerticalAlignment.Center;
            face.Visibility = Visibility.Collapsed;
            Children.Add(face);
            copy.Children.Add(label);
            copy.Children.Add(amount);
            copy.Children.Add(ceiling);
            copy.Children.Add(reset);
            Children.Add(copy);
        }

        private static TextBlock Text(double size, string role, FontWeight weight)
        {
            var text = new TextBlock { FontSize = size, FontWeight = weight, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, role);
            return text;
        }

        internal void Update(Metric m, bool manual)
        {
            string unit = m.Unit ?? "";
            bool percent = unit == "%", money = unit == "USD" || unit == "CNY";
            decimal? limit = m.Limit ?? (percent ? (decimal?)100 : null);
            double? ratio = limit > 0
                ? (double?)Math.Max(0, Math.Min(1, (double)m.Value / (double)limit.Value)) : null;
            bool low = !(m.Label ?? "").Contains("已用") && (ratio <= .1 || (!ratio.HasValue && m.Value <= 0));
            if (Fraction != ratio)
            {
                Fraction = ratio;
                arc.Data = ratio > 0 ? RingGeometry.Sweep(ratio.Value, Diameter, Stroke) : null;
            }
            arc.SetResourceReference(Shape.StrokeProperty, low ? "Warning" : "Meter");
            center.SetResourceReference(TextBlock.ForegroundProperty, low ? "Warning" : "Ink");
            amount.SetResourceReference(TextBlock.ForegroundProperty, low ? "Warning" : "Ink");
            face.Visibility = ratio.HasValue ? Visibility.Visible : Visibility.Collapsed;

            string format = money ? "#,0.00##########################" : "0.############################";
            string suffix = percent ? "%" : string.IsNullOrEmpty(unit) || unit == "原始单位" ? "" : " " + unit;
            string valueText = m.Value.ToString(format, CultureInfo.InvariantCulture) + suffix;
            bool inCenter = ratio.HasValue && percent && valueText.Length <= 4;
            label.Text = m.Label ?? "";
            center.Text = inCenter ? valueText : "";
            amount.Text = inCenter ? "" : valueText;
            amount.FontSize = valueText.Length > 16 ? 12 : 16;
            amount.Visibility = inCenter ? Visibility.Collapsed : Visibility.Visible;
            string limitText = m.Limit.HasValue
                ? "上限 " + m.Limit.Value.ToString(format, CultureInfo.InvariantCulture) + suffix : "";
            SetOptional(ceiling, percent && m.Limit == 100 ? "" : limitText);
            var accessible = new List<string> { label.Text, valueText };
            if (unit == "原始单位") accessible.Add(unit);
            if (limitText.Length != 0) accessible.Add(limitText);
            string resetText = "";
            if (m.ResetUtc.HasValue)
            {
                DateTime utc = m.ResetUtc.Value;
                string overdue = utc.ToUniversalTime() <= DateTime.UtcNow ? (manual ? " · 待核对" : " · 待更新") : "";
                resetText = QuotaDetailView.LocalStamp(utc) + overdue;
                string resetDescription = utc.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + " 重置" + overdue;
                accessible.Add(resetDescription);
                reset.ToolTip = resetDescription;
                AutomationProperties.SetName(reset, resetDescription);
            }
            else
            {
                reset.ToolTip = null;
                AutomationProperties.SetName(reset, "");
            }
            SetOptional(reset, resetText);
            string description = string.Join("，", accessible);
            ToolTip = description;
            AutomationProperties.SetName(this, description);
            InvalidateMeasure();
        }

        private static void SetOptional(TextBlock block, string value)
        {
            block.Text = value;
            block.Visibility = value.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            bool ring = face.Visibility == Visibility.Visible;
            bool stacked = ring && availableSize.Width < 92;
            SetRow(copy, stacked ? 1 : 0);
            SetColumn(copy, ring && !stacked ? 1 : 0);
            SetColumnSpan(copy, ring && !stacked ? 1 : 2);
            copy.Margin = stacked ? new Thickness(0, 2, 0, 0) : new Thickness(ring ? 6 : 0, 0, 0, 0);
            return base.MeasureOverride(availableSize);
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }
    }
}

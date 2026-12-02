using System;
using System.Windows;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class RingGeometry
    {
        internal static Geometry Sweep(double fraction, double diameter, double stroke)
        {
            double middle = diameter / 2, radius = middle - stroke / 2;
            var top = new Point(middle, middle - radius);
            var radii = new Size(radius, radius);
            var geometry = new StreamGeometry();
            using (StreamGeometryContext path = geometry.Open())
            {
                // Keep the open figure available to WPF geometry inspection. The Path only paints its stroke.
                path.BeginFigure(top, true, false);
                if (fraction == 1)
                {
                    // A single arc with coincident endpoints has no length in WPF.
                    path.ArcTo(new Point(middle, middle + radius), radii, 0, false, SweepDirection.Clockwise, true, false);
                    path.ArcTo(top, radii, 0, false, SweepDirection.Clockwise, true, false);
                }
                else
                {
                    double angle = 2 * Math.PI * fraction;
                    var end = new Point(middle + radius * Math.Sin(angle), middle - radius * Math.Cos(angle));
                    path.ArcTo(end, radii, 0, fraction > .5, SweepDirection.Clockwise, true, false);
                }
            }
            geometry.Freeze();
            return geometry;
        }
    }
}

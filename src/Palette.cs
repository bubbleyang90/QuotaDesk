using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuotaDesk
{
    internal static class Palette
    {
        internal const string LightName = "雾白鸢尾";
        internal const string DarkName = "极夜冰蓝";
        internal static bool IsDark { get; private set; }

        // Semantic roles shared by WPF resources, the compact widget and account editors.
        // Light: Radix Slate / Iris. Dark: Nord Polar Night / Snow Storm / Frost.
        private static readonly string[,] Colors = {
            { "Ink",       "#1C2024", "#ECEFF4" },
            { "Secondary", "#60646C", "#C0CAD9" },
            { "Accent",    "#5753C6", "#8FBCBB" },
            { "Line",      "#E0E1E6", "#434C5E" },
            { "Primary",   "#5B5BD6", "#88C0D0" },
            { "OnPrimary", "#FFFFFF", "#242B39" },
            { "Header",    "#F0F1FE", "#3B4252" },
            { "Canvas",    "#F9F9FB", "#2E3440" },
            { "Surface",   "#FCFCFD", "#333A48" },
            { "Raised",    "#FFFFFF", "#3B4252" },
            { "TabFill",   "#E6E7FF", "#434F61" },
            { "Track",     "#E8E8EC", "#434C5E" },
            { "RingTrack", "#C9CDD8", "#626E82" },
            { "Meter",     "#5B5BD6", "#88C0D0" },
            { "SystemKernel", "#94601E", "#E5BD86" },
            { "SystemMemory", "#7261AC", "#C3ACDB" },
            { "SystemDisk",   "#387669", "#92C5B3" },
            { "Warning",   "#A53053", "#F2A7B0" },
            { "Hover",     "#E6E7FF", "#434C5E" },
            { "Focus",     "#5753C6", "#88C0D0" },
            { "Frame",     "#CDCED6", "#4C566A" },
            { "Mark",      "#44419B", "#485476" },
            { "OnMark",    "#F0F1FE", "#ECEFF4" },
            { "BadgeBlue", "#DEE9FC", "#3B4A63" },
            { "BadgeMauve","#EBE5F9", "#51465E" },
            { "BadgeSlate","#E5E7ED", "#434C5E" },
            { "BadgeIris", "#E3E4FC", "#444963" },
            { "BadgeSage", "#DDEEEB", "#384F53" }
        };

        internal static void Install(Application app, bool dark)
        {
            for (int i = 0; i < Colors.GetLength(0); i++)
                app.Resources[Colors[i, 0]] = Ui.Paint(Colors[i, dark ? 2 : 1]);
            IsDark = dark;
        }

        internal static SolidColorBrush Brush(string role)
        {
            return (SolidColorBrush)Application.Current.FindResource(role);
        }

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        internal static void ApplyChrome(Window window)
        {
            IntPtr hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero) return;
            int dark = IsDark ? 1 : 0;
            int caption = ColorRef(Brush("Header").Color), ink = ColorRef(Brush("Ink").Color);
            // Earlier Windows releases ignore unsupported caption attributes.
            DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
            DwmSetWindowAttribute(hwnd, 35, ref caption, 4);
            DwmSetWindowAttribute(hwnd, 36, ref ink, 4);
        }

        private static int ColorRef(Color color)
        {
            return color.R | color.G << 8 | color.B << 16;
        }
    }
}

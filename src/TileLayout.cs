using System;
using System.Collections.Generic;

namespace QuotaDesk
{
    internal struct TileSlot
    {
        public readonly int Row, Column, Span;
        internal TileSlot(int row, int column, int span) { Row = row; Column = column; Span = span; }
    }

    internal static class TileLayout
    {
        internal const double TwoColumnWidth = 520;
        internal static string WidgetKey(string id) { return "widget/" + id; }
        internal static string AccountKey(string id) { return "account/" + id; }

        internal static bool WidgetDefaultFull(string id) { return id == "feed" || id == "quota" || id == "system"; }
        internal static bool WidgetFull(Preferences prefs, string id)
        {
            return Full(prefs.TileWidths, WidgetKey(id), WidgetDefaultFull(id));
        }
        internal static bool AccountFull(Preferences prefs, string id)
        {
            return Full(prefs.TileWidths, AccountKey(id), false);
        }
        private static bool Full(Dictionary<string, int> widths, string key, bool fallback)
        {
            int span;
            return widths != null && widths.TryGetValue(key, out span) && (span == 1 || span == 2) ? span == 2 : fallback;
        }

        internal static Dictionary<string, int> WithWidth(Dictionary<string, int> widths, string key, bool full)
        {
            var updated = widths == null ? new Dictionary<string, int>() : new Dictionary<string, int>(widths);
            updated[key] = full ? 2 : 1;
            return updated;
        }

        // Keep the user's reading order. A full-width tile starts a new row even
        // when the previous half-width tile has no partner.
        internal static TileSlot[] Place(int count, bool twoColumns, Func<int, bool> full)
        {
            var slots = new TileSlot[count];
            int row = 0, column = 0;
            for (int i = 0; i < count; i++)
            {
                if (!twoColumns) { slots[i] = new TileSlot(i, 0, 1); continue; }
                int span = full(i) ? 2 : 1;
                if (column + span > 2) { row++; column = 0; }
                slots[i] = new TileSlot(row, column, span);
                column += span;
                if (column == 2) { row++; column = 0; }
            }
            return slots;
        }
    }
}

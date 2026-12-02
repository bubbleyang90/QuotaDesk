using System;
using System.Linq;

namespace QuotaDesk
{
    internal static class TileLayoutTests
    {
        internal static void Run(string directory)
        {
            // Half, full, half, half, full, half leaves only the intentional gaps.
            bool[] full = { false, true, false, false, true, false };
            var slots = TileLayout.Place(full.Length, true, i => full[i]);
            Check(slots.Select(s => s.Row).SequenceEqual(new[] { 0, 1, 2, 2, 3, 4 }) &&
                slots.Select(s => s.Column).SequenceEqual(new[] { 0, 0, 0, 1, 0, 0 }) &&
                slots.Select(s => s.Span).SequenceEqual(new[] { 1, 2, 1, 1, 2, 1 }), "Mixed tile order and spans");
            var narrow = TileLayout.Place(full.Length, false, i => full[i]);
            Check(narrow.Select(s => s.Row).SequenceEqual(Enumerable.Range(0, full.Length)) &&
                narrow.All(s => s.Column == 0 && s.Span == 1), "Narrow display has one full-width column");

            var store = new Store(directory);
            var prefs = store.Load();
            Check(TileLayout.WidgetFull(prefs, "feed") && TileLayout.WidgetFull(prefs, "quota") &&
                TileLayout.WidgetFull(prefs, "system") && !TileLayout.WidgetFull(prefs, "clock") && !TileLayout.AccountFull(prefs, "feed"),
                "System, feed and quota start at full width");
            Check(WidgetCatalog.Enabled(prefs).SequenceEqual(new[] { "feed", "quota", "system", "clock" }) &&
                !SystemWidgets.PartIds.Any(id => WidgetCatalog.All.Contains(id)), "One system group is offered on first launch");
            prefs.Widgets = new System.Collections.Generic.List<string> { "clock", "disk", "quota", "memory", "system", "cpu", "feed", "network" };
            Check(WidgetCatalog.Enabled(prefs).SequenceEqual(new[] { "clock", "system", "quota", "feed" }), "Legacy parts merge at the first enabled position");
            prefs.Widgets = new System.Collections.Generic.List<string> { "feed", "battery" };
            Check(WidgetCatalog.Enabled(prefs).SequenceEqual(new[] { "feed", "battery" }), "Disabling every legacy part leaves the group disabled");
            prefs.TileWidths = TileLayout.WithWidth(null, TileLayout.WidgetKey("feed"), false);
            var original = prefs.TileWidths;
            prefs.TileWidths = TileLayout.WithWidth(original, TileLayout.AccountKey("feed"), true);
            Check(original.Count == 1, "A tentative width change leaves the previous settings available for rollback");
            prefs.TileWidths[TileLayout.WidgetKey("clock")] = 9;
            store.Save(prefs);
            var reopened = new Store(directory).Load();
            Check(!TileLayout.WidgetFull(reopened, "feed") && TileLayout.AccountFull(reopened, "feed") &&
                !TileLayout.WidgetFull(reopened, "clock"), "Encrypted round trip keeps account and component identities separate");
        }
        private static void Check(bool ok, string name) { if (!ok) throw new Exception(name); }
    }
}

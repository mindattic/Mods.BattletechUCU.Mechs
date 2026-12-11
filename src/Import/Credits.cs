using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>The import's credits.json in words (pure: no game types, so it is unit-tested).</summary>
    public static class Credits
    {
        /// <summary>The NEWS page: how many Mechs, from which packs, by whom (pure, for tests).</summary>
        public static string NewsText(object credits, string sideName)
        {
            if (credits == null)
                return "No " + sideName + " Mechs imported yet.\nRun MechImport (Mods.BattletechUCU.Mechs) after downloading the Mech packs; it puts their Mechs into this mod on your PC.";
            var sb = new StringBuilder();
            int n = (int)Json.Num(credits, "Mechs");
            sb.Append(n).Append(' ').Append(sideName).Append(" Mechs from other mods, in stores, salvage and enemy lances.");
            foreach (var p in Json.Arr(credits, "Packs") ?? new List<object>())
            {
                var authors = (Json.Arr(p, "Authors") ?? new List<object>()).OfType<string>().ToList();
                sb.Append("\n").Append(Json.Str(p, "Pack")).Append(": ").Append((int)Json.Num(p, "Mechs")).Append(" Mechs");
                if (authors.Count > 0) sb.Append(", by ").Append(string.Join("; ", authors.Take(4))).Append(authors.Count > 4 ? " and others" : "");
            }
            var bundles = (Json.Arr(credits, "Bundles") ?? new List<object>()).OfType<string>().ToList();
            if (bundles.Count > 0) sb.Append("\nModels: the Community Asset Bundle (").Append(string.Join(", ", bundles)).Append("), used unchanged.");
            int dated = (int)Json.Num(credits, "WithYear");
            if (dated > 0) sb.Append("\nYears first built: MegaMek Data by the MegaMek Team (CC BY-NC-SA 4.0), for ").Append(dated).Append(" of them.");
            sb.Append("\nAll credit to their authors. Imported on this PC only; nothing of theirs is shared.");
            return sb.ToString();
        }
    }
}

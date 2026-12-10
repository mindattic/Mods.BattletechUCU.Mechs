using System;
using System.Collections.Generic;
using System.IO;
using Mods.BattletechUCU.Mechs.Import;
using Mods.BattletechUCU.Shared;

namespace Mods.BattletechUCU.Mechs
{
    /// <summary>
    /// The in-game half of ISMechs and ClanMechs (compiled into each). The Mechs themselves are plain ModTek data the import
    /// wrote into the mod's imported\ folder, listed in its mod.json; this says what was imported and who made it: the log,
    /// and a NEWS page crediting every pack and its authors.
    /// </summary>
    public static class ImportedMechs
    {
        /// <summary>Called from the mod's Init. <paramref name="shortName"/> is "ISMechs" or "ClanMechs".</summary>
        public static void Announce(string modDirectory, string shortName, string sideName)
        {
            try
            {
                string credits = Path.Combine(modDirectory, "imported", "credits.json");
                var j = File.Exists(credits) ? Json.TryParse(File.ReadAllText(credits), out _) : null;
                string text = Credits.NewsText(j, sideName);
                Log.Info(j == null ? "no Mechs imported yet (run MechImport)" : (int)Json.Num(j, "Mechs") + " " + sideName + " Mechs imported " + Json.Str(j, "Imported"));
                ModNews.Add(shortName, shortName, text);
            }
            catch (Exception e) { Log.Error("could not read the import's credits", e); }
        }

    }
}

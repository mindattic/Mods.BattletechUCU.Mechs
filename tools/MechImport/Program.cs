using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;

// MechImport: puts every Mech from the downloaded packs into the BattleMechs mod on this PC.
//   MechImport [--sources DIR] [--game DIR] [--packs A,B,...] [--no-bundles] [--dry-run] [--pin BATTLEMECHS_REPO]
// Defaults: sources D:\Games\BattletechMechSources, game D:\Games\Steam\steamapps\common\BATTLETECH-UCU.
static class Program
{
    static int Main(string[] args)
    {
        var o = new ImportOptions
        {
            SourcesDir = @"D:\Games\BattletechMechSources",
            GameDir = @"D:\Games\Steam\steamapps\common\BATTLETECH-UCU",
        };
        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            string Next() => i + 1 < args.Length ? args[++i] : throw new ArgumentException(a + " needs a value");
            switch (a)
            {
                case "--sources": o.SourcesDir = Next(); break;
                case "--game": o.GameDir = Next(); break;
                case "--packs": o.Packs = Next().Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList(); break;
                case "--no-bundles": o.InstallBundles = false; break;
                case "--dry-run": o.DryRun = true; break;
                case "--pin": o.PinDir = Next(); break;
                case "-h": case "--help": case "/?":
                    Console.WriteLine("MechImport [--sources DIR] [--game DIR] [--packs A,B] [--no-bundles] [--dry-run] [--pin BATTLEMECHS_REPO]");
                    return 0;
                default: Console.Error.WriteLine("unknown argument " + a); return 2;
            }
        }
        if (!Directory.Exists(o.SourcesDir)) { Console.Error.WriteLine("No downloads at " + o.SourcesDir); return 1; }
        if (!Directory.Exists(Path.Combine(o.GameDir, "BattleTech_Data"))) { Console.Error.WriteLine("Not a BATTLETECH install: " + o.GameDir); return 1; }
        var r = Importer.Run(o, Console.WriteLine);
        string report = Path.Combine(o.SourcesDir, "import-report.txt");
        File.WriteAllText(report, r.Report);
        Console.WriteLine();
        Console.WriteLine(r.Report.Split('\n').Take(12).Aggregate((x, y) => x + "\n" + y));
        Console.WriteLine("Full report: " + report);
        return 0;
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>What an import is given.</summary>
    public sealed class ImportOptions
    {
        /// <summary>Where the downloaded packs and asset bundles are (one folder each).</summary>
        public string SourcesDir;
        /// <summary>UCU's install (for its data and its Mods folder).</summary>
        public string GameDir;
        /// <summary>Packs to read, first wins when two have the same Mech; null = every folder that isn't an asset bundle.</summary>
        public List<string> Packs;
        /// <summary>Install the asset bundle folders the Mechs need into the game's Mods folder (as links to the downloads).</summary>
        public bool InstallBundles = true;
        /// <summary>Only write the report, change nothing in the game.</summary>
        public bool DryRun;
    }

    /// <summary>What an import did.</summary>
    public sealed class ImportResult
    {
        public readonly List<StandardMech> Mechs = new List<StandardMech>();
        public readonly List<string> Dropped = new List<string>();
        public readonly List<string> Problems = new List<string>();
        public readonly List<string> BundlesNeeded = new List<string>();
        public readonly List<PackIndex> Packs = new List<PackIndex>();
        public string Report;
    }

    /// <summary>
    /// The import: every Mech in every downloaded pack, converted to the standard (<see cref="MechConverter"/>), sorted into
    /// Inner Sphere and Clan, and written to the ISMechs and ClanMechs mods' imported\ folders in the game. Everything it writes
    /// stays on this PC: nothing of the packs' is ever committed or published.
    /// </summary>
    public static class Importer
    {
        public const string ISMod = "Mods.BattletechUCU.ISMechs", ClanMod = "Mods.BattletechUCU.ClanMechs";

        public static bool IsBundleRepo(string dir)
        {
            string n = Path.GetFileName(dir);
            return n.StartsWith("Community-Asset-Bundle", StringComparison.OrdinalIgnoreCase) || n.StartsWith("CAB-", StringComparison.OrdinalIgnoreCase) || n.StartsWith("CAB_", StringComparison.OrdinalIgnoreCase);
        }

        public static ImportResult Run(ImportOptions o, Action<string> log)
        {
            log = log ?? (s => { });
            var res = new ImportResult();
            string data = Path.Combine(o.GameDir, "BattleTech_Data", "StreamingAssets", "data");
            string sprites = Path.Combine(o.GameDir, "BattleTech_Data", "StreamingAssets", "sprites");
            log("reading the game's data");
            var game = GameCatalog.Load(data);
            log("game: " + game.Items.Count + " items, " + game.Prefabs.Count + " Mech models, " + game.Chassis.Count + " chassis");

            log("reading asset bundles");
            var bundles = BundleFolder.Scan(o.SourcesDir, res.Problems).Where(b => IsBundleRepo(Path.Combine(o.SourcesDir, b.Repo))).ToList();
            log("bundles: " + bundles.Count + " folders, " + bundles.Sum(b => b.Prefabs.Count) + " models");

            var packDirs = (o.Packs != null && o.Packs.Count > 0 ? o.Packs.Select(p => Path.Combine(o.SourcesDir, p)) : Directory.GetDirectories(o.SourcesDir).Where(d => !IsBundleRepo(d)).OrderBy(d => Path.GetFileName(d).Equals("RogueTech", StringComparison.OrdinalIgnoreCase) ? 1 : 0).ThenBy(d => d, StringComparer.OrdinalIgnoreCase))
                .Where(Directory.Exists).ToList();
            foreach (var d in packDirs)
            {
                log("reading pack " + Path.GetFileName(d));
                var p = PackIndex.Scan(Path.GetFileName(d), d);
                res.Packs.Add(p);
                res.Problems.AddRange(p.Problems);
            }

            // Lookups: a pack's own defs first, then any pack's.
            var byType = new Dictionary<string, Dictionary<string, SourceFile>>();
            foreach (var p in res.Packs)
                foreach (var f in p.Files)
                {
                    if (!byType.TryGetValue(f.Type, out var d)) byType[f.Type] = d = new Dictionary<string, SourceFile>(StringComparer.OrdinalIgnoreCase);
                    // Packs keep partial copies of some defs for ModTek to merge: the whole def is the biggest file.
                    if (!d.TryGetValue(f.Id, out var had) || Size(f.Path) > Size(had.Path)) d[f.Id] = f;
                }
            var cache = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            object Read(string path)
            {
                if (path == null) return null;
                if (cache.TryGetValue(path, out var v)) return v;
                string err = null;
                try { v = Json.TryParse(File.ReadAllText(path), out err); } catch (Exception e) { err = e.Message; }
                if (v == null) res.Problems.Add(path + ": " + err);
                if (cache.Count > 20000) cache.Clear();
                cache[path] = v;
                return v;
            }
            var ctx = new ConvertContext
            {
                Game = game, Bundles = bundles, Read = Read,
                PackFile = (id, type) => byType.TryGetValue(type, out var d) && d.TryGetValue(id, out var f) ? f : null,
                GameSprite = id => File.Exists(Path.Combine(sprites, "MechPortraits", id + ".dds")) || File.Exists(Path.Combine(sprites, "MechPortraits", id + ".png")),
                PackSprite = id => byType.TryGetValue(DefTypes.Sprite, out var d) && d.TryGetValue(id, out var f) ? f.Path : null,
            };

            var done = new HashSet<string>(game.Mechs, StringComparer.OrdinalIgnoreCase);
            foreach (var p in res.Packs)
            {
                var mechFiles = p.Files.Where(f => f.Type == DefTypes.Mech && !Junk(f.Id)).GroupBy(f => f.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.OrderByDescending(f => Size(f.Path)).First()).ToList();
                var groups = new Dictionary<string, List<KeyValuePair<SourceFile, Dictionary<string, object>>>>(StringComparer.OrdinalIgnoreCase);
                foreach (var mf in mechFiles)
                {
                    if (done.Contains(mf.Id)) continue;
                    var mj = Read(mf.Path) as Dictionary<string, object>;
                    if (mj == null) { res.Dropped.Add(mf.Id + ": can't be read"); continue; }
                    string cid = Json.Str(mj, "ChassisID");
                    if (string.IsNullOrEmpty(cid)) { res.Dropped.Add(mf.Id + ": names no chassis"); continue; }
                    if (!groups.TryGetValue(cid, out var l)) groups[cid] = l = new List<KeyValuePair<SourceFile, Dictionary<string, object>>>();
                    l.Add(new KeyValuePair<SourceFile, Dictionary<string, object>>(mf, mj));
                }
                int before = res.Mechs.Count;
                foreach (var g in groups)
                {
                    if (game.Chassis.Contains(g.Key)) { foreach (var m in g.Value) res.Dropped.Add(m.Key.Id + ": uses the plain game's chassis " + g.Key + " (a variant the plain game already has a model and stats for)"); continue; }
                    var cf = p.Files.Where(f => f.Type == DefTypes.Chassis && string.Equals(f.Id, g.Key, StringComparison.OrdinalIgnoreCase)).OrderByDescending(f => Size(f.Path)).FirstOrDefault() ?? ctx.PackFile(g.Key, DefTypes.Chassis);
                    var cj = cf != null ? Read(cf.Path) as Dictionary<string, object> : null;
                    if (cj == null) { foreach (var m in g.Value) res.Dropped.Add(m.Key.Id + ": its chassis " + g.Key + " isn't in any pack"); continue; }
                    string special = SpecialUnit(Json.Tags(cj, "ChassisTags"));
                    if (special != null) { foreach (var m in g.Value) res.Dropped.Add(m.Key.Id + ": a " + special + ", which needs CustomUnits (the plain game has only two-legged Mechs)"); continue; }
                    List<StandardMech> made;
                    try { made = MechConverter.Convert(cf, cj, g.Value, ctx, res.Dropped); }
                    catch (Exception e) { foreach (var m in g.Value) res.Dropped.Add(m.Key.Id + ": conversion failed (" + e.Message + ")"); continue; }
                    foreach (var m in made) if (done.Add(m.Id)) res.Mechs.Add(m);
                }
                log(p.Name + ": " + (res.Mechs.Count - before) + " Mechs");
            }

            res.BundlesNeeded.AddRange(res.Mechs.Select(m => m.PrefabFrom).Concat(res.Mechs.Where(m => m.HardpointsFrom.StartsWith("bundle:")).Select(m => m.HardpointsFrom.Substring(7)))
                .Where(b => b != "game").Distinct().OrderBy(b => b));
            res.Report = Report(res);
            if (!o.DryRun)
            {
                Write(o.GameDir, ISMod, res.Mechs.Where(m => m.Side == Side.InnerSphere).ToList(), res, game, log);
                Write(o.GameDir, ClanMod, res.Mechs.Where(m => m.Side == Side.Clan).ToList(), res, game, log);
                if (o.InstallBundles) InstallBundles(o.GameDir, bundles.Where(b => res.BundlesNeeded.Contains(b.Name)).ToList(), log);
            }
            return res;
        }

        static long Size(string path) { try { return new FileInfo(path).Length; } catch { return 0; } }

        static readonly string[] SquadTags = { "Squad", "MechSquad", "Trooper", "TrooperSquad" };
        static readonly string[] QuadTags = { "Quad", "QuadMech", "Quadruped", "FourLegged" };

        /// <summary>What kind of unit a chassis is when it isn't a two-legged Mech (by its exact tags), else null.</summary>
        public static string SpecialUnit(IEnumerable<string> chassisTags)
        {
            foreach (var t in chassisTags)
            {
                if (SquadTags.Contains(t, StringComparer.OrdinalIgnoreCase)) return "squad";
                if (QuadTags.Contains(t, StringComparer.OrdinalIgnoreCase)) return "quad";
                string n = t.ToLowerInvariant();
                if (n.Contains("vehicle")) return "vehicle";
                if (n.Contains("battlearmor") || n == "ba" || n.StartsWith("ba_")) return "battle armor";
                if (n.Contains("lam") && (n == "lam" || n.StartsWith("lam_") || n.EndsWith("_lam"))) return "LAM";
            }
            return null;
        }

        static bool Junk(string id)
        {
            string n = id.ToLowerInvariant();
            return n.Contains("dummy") || n.Contains("template") || n.Contains("_test") || n.Contains("placeholder") || n.Contains("debug");
        }

        /// <summary>Writes one mod's imported\ folder (replacing what an earlier import wrote there).</summary>
        static void Write(string gameDir, string mod, List<StandardMech> mechs, ImportResult res, GameCatalog game, Action<string> log)
        {
            string dir = Path.Combine(gameDir, "Mods", mod, "imported");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            foreach (var sub in new[] { "chassis", "mech", "movement", "hardpoints", "sprites" }) Directory.CreateDirectory(Path.Combine(dir, sub));
            var chassisDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var moveDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var hpDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var iconDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var m in mechs)
            {
                File.WriteAllText(Path.Combine(dir, "mech", m.Id + ".json"), Json.Write(m.MechJson));
                if (chassisDone.Add(m.ChassisId)) File.WriteAllText(Path.Combine(dir, "chassis", m.ChassisId + ".json"), Json.Write(m.ChassisJson));
                if (moveDone.Add(m.MovementId)) File.WriteAllText(Path.Combine(dir, "movement", m.MovementId + ".json"), Json.Write(game.MovementFor(m.WalkMp, m.MovementId)));
                if (File.Exists(m.HardpointsFrom) && hpDone.Add(m.HardpointsId)) File.Copy(m.HardpointsFrom, Path.Combine(dir, "hardpoints", m.HardpointsId + ".json"), true);
                if (m.IconFile != null && File.Exists(m.IconFile) && iconDone.Add(m.IconId)) File.Copy(m.IconFile, Path.Combine(dir, "sprites", Path.GetFileName(m.IconFile)), true);
            }
            WriteStores(gameDir, dir, mod == ClanMod ? Side.Clan : Side.InnerSphere, mechs);
            var credits = res.Packs.Where(p => mechs.Any(m => m.Pack == p.Name)).Select(p => (object)new Dictionary<string, object>
            {
                ["Pack"] = p.Name,
                ["Mechs"] = (double)mechs.Count(m => m.Pack == p.Name),
                ["Authors"] = p.Authors.Cast<object>().ToList(),
                ["Websites"] = p.Websites.Cast<object>().ToList(),
            }).ToList();
            var bundlesUsed = mechs.Select(m => m.PrefabFrom).Where(b => b != "game").Distinct().OrderBy(b => b).Cast<object>().ToList();
            File.WriteAllText(Path.Combine(dir, "credits.json"), Json.Write(new Dictionary<string, object>
            {
                ["Imported"] = DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                ["Mechs"] = (double)mechs.Count,
                ["Packs"] = credits,
                ["Bundles"] = bundlesUsed,
                ["List"] = mechs.OrderBy(m => m.Tonnage).ThenBy(m => m.Name).Select(m => (object)(m.Name + " (" + m.Tonnage + "t, " + m.Pack + ")")).ToList(),
            }));
            File.WriteAllText(Path.Combine(dir, "report.txt"), res.Report);
            log(mod + ": wrote " + mechs.Count + " Mechs to " + dir);
        }

        static readonly string[] Weights = { "Light", "Medium", "Heavy", "Assault" };

        /// <summary>
        /// Store stock: one collection per weight class of the imported Mechs (whole Mechs, and parts), and one row added to
        /// each of the plain game's store collections that points at it. Inner Sphere Mechs share the common stores about
        /// half and half with the plain game's; Clan Mechs turn up only on the black market, and rarely.
        /// </summary>
        static void WriteStores(string gameDir, string dir, Side side, List<StandardMech> mechs)
        {
            string stores = Path.Combine(dir, "stores"), append = Path.Combine(dir, "stores-append");
            Directory.CreateDirectory(stores);
            Directory.CreateDirectory(append);
            string vanillaDir = Path.Combine(gameDir, "BattleTech_Data", "StreamingAssets", "data", "itemCollections");
            string tag = side == Side.Clan ? "Clan" : "IS";
            var appendRows = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
            foreach (var w in Weights)
            {
                var sold = mechs.Where(m => string.Equals(MechConverter.WeightClass(m.Tonnage), w, StringComparison.OrdinalIgnoreCase) && Sellable(m)).OrderBy(m => m.Id).ToList();
                if (sold.Count == 0) continue;
                foreach (var kind in new[] { "Mechs", "MechParts" })
                {
                    string name = "itemCollection_bucu_" + tag + "_" + kind + "_" + w;
                    var sb = new StringBuilder(name + ",,,\n");
                    foreach (var m in sold) sb.Append(m.Id).Append(kind == "Mechs" ? ",Mech,1,1\n" : ",MechPart,1,1\n");
                    File.WriteAllText(Path.Combine(stores, name + ".csv"), sb.ToString());

                    string target = side == Side.Clan ? "itemCollection_systemStores_" + kind + "_BlackMarket_Assault" : "itemCollection_systemStores_" + kind + "_common_" + w;
                    int vanillaWeight = CollectionWeight(Path.Combine(vanillaDir, target + ".csv"));
                    if (vanillaWeight <= 0) continue;
                    int weight = side == Side.Clan ? Math.Max(1, vanillaWeight / 16) : Math.Max(1, vanillaWeight);
                    if (!appendRows.TryGetValue(target, out var rows)) appendRows[target] = rows = new List<string>();
                    rows.Add(name + ",Reference,1," + weight);
                }
            }
            foreach (var kv in appendRows) File.WriteAllText(Path.Combine(append, kv.Key + ".csv"), string.Join("\n", kv.Value) + "\n");
        }

        static bool Sellable(StandardMech m)
        {
            var tags = Json.Tags(m.MechJson, "MechTags");
            return !tags.Contains("BLACKLISTED") && Json.Bool(Json.Obj(m.MechJson, "Description"), "Purchasable", true);
        }

        /// <summary>The sum of a collection's row weights (its 4th column), 0 when there's no such collection.</summary>
        public static int CollectionWeight(string csv)
        {
            if (!File.Exists(csv)) return 0;
            int sum = 0;
            foreach (var line in File.ReadLines(csv).Skip(1))
            {
                var c = line.Split(',');
                if (c.Length >= 4 && int.TryParse(c[3].Trim(), out int w)) sum += w;
            }
            return sum;
        }

        /// <summary>Links each asset bundle folder the Mechs need into the game's Mods folder, whole and unchanged.</summary>
        static void InstallBundles(string gameDir, List<BundleFolder> bundles, Action<string> log)
        {
            foreach (var b in bundles)
            {
                string target = Path.Combine(gameDir, "Mods", Path.GetFileName(b.Dir));
                if (Directory.Exists(target)) { log("bundle " + b.Name + ": already in Mods"); continue; }
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + target + "\" \"" + b.Dir + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
                using (var p = System.Diagnostics.Process.Start(psi)) { p.WaitForExit(); log("bundle " + b.Name + ": " + (p.ExitCode == 0 ? "linked into Mods" : "could not link (" + p.StandardError.ReadToEnd().Trim() + ")")); }
            }
        }

        public static string Report(ImportResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine("Mech import " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"));
            sb.AppendLine(r.Mechs.Count + " Mechs imported: " + r.Mechs.Count(m => m.Side == Side.InnerSphere) + " Inner Sphere, " + r.Mechs.Count(m => m.Side == Side.Clan) + " Clan; " + r.Dropped.Count + " left out.");
            foreach (var p in r.Packs)
                sb.AppendLine("  " + p.Name + ": " + r.Mechs.Count(m => m.Pack == p.Name) + " Mechs" + (p.Authors.Count > 0 ? " by " + string.Join(", ", p.Authors.Take(6)) + (p.Authors.Count > 6 ? " and others" : "") : ""));
            sb.AppendLine(r.Mechs.Select(m => m.Prefab).Distinct(StringComparer.OrdinalIgnoreCase).Count() + " unique models (" + r.Mechs.Where(m => m.PrefabFrom == "game").Select(m => m.Prefab).Distinct(StringComparer.OrdinalIgnoreCase).Count() + " from the plain game), " + r.Mechs.Select(m => m.ChassisId).Distinct(StringComparer.OrdinalIgnoreCase).Count() + " chassis.");
            sb.AppendLine("Asset bundles used: " + (r.BundlesNeeded.Count == 0 ? "none" : string.Join(", ", r.BundlesNeeded)));
            sb.AppendLine();
            sb.AppendLine("Why Mechs were left out:");
            foreach (var g in r.Dropped.GroupBy(Reason).OrderByDescending(g => g.Count()))
                sb.AppendLine("  " + g.Count() + "x " + g.Key + "  e.g. " + string.Join(", ", g.Take(3).Select(d => d.Split(':')[0])));
            sb.AppendLine();
            sb.AppendLine("Imported:");
            foreach (var m in r.Mechs.OrderBy(m => m.Side).ThenBy(m => m.Tonnage).ThenBy(m => m.Id))
                sb.AppendLine("  " + (m.Side == Side.Clan ? "Clan " : "IS   ") + m.Tonnage.ToString().PadLeft(3) + "t " + m.Id + " [" + m.Pack + ", model " + m.Prefab + " from " + m.PrefabFrom + "]" + (m.Notes.Count > 0 ? "  " + string.Join("; ", m.Notes.Distinct().Take(4)) : ""));
            if (r.Problems.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("Files that couldn't be read (" + r.Problems.Count + "):");
                foreach (var p in r.Problems.Take(50)) sb.AppendLine("  " + p);
            }
            return sb.ToString();
        }

        static string Reason(string dropped)
        {
            int i = dropped.IndexOf(": ", StringComparison.Ordinal);
            string why = i < 0 ? dropped : dropped.Substring(i + 2);
            // Group "its model X is not ..." by the sentence, not by X.
            return System.Text.RegularExpressions.Regex.Replace(why, @"\b(chrprfmech_\S+|chassisdef_\S+|hardpointdatadef_\S+|\(none\))", "…");
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>One data file a pack provides, as its ModTek manifest (or its file name) says.</summary>
    public sealed class SourceFile
    {
        public string Pack, Mod, Author, Type, Path, Id;
        public override string ToString() => Type + " " + Id + " (" + Pack + "/" + Mod + ")";
    }

    /// <summary>The ModTek manifest types the importer reads.</summary>
    public static class DefTypes
    {
        public const string Chassis = "ChassisDef", Mech = "MechDef", Hardpoints = "HardpointDataDef", Movement = "MovementCapabilitiesDef",
            Sprite = "Sprite", Weapon = "WeaponDef", Ammo = "AmmunitionBoxDef", HeatSink = "HeatSinkDef", JumpJet = "JumpJetDef", Upgrade = "UpgradeDef";

        public static readonly string[] Read = { Chassis, Mech, Hardpoints, Movement, Sprite, Weapon, Ammo, HeatSink, JumpJet, Upgrade };

        /// <summary>The def type a file name says, for packs whose manifest doesn't (null when it says none).</summary>
        public static string FromName(string fileName)
        {
            string n = fileName.ToLowerInvariant();
            if (!n.EndsWith(".json")) return null;
            if (n.StartsWith("chassisdef_")) return Chassis;
            if (n.StartsWith("mechdef_")) return Mech;
            if (n.StartsWith("hardpointdatadef_")) return Hardpoints;
            if (n.StartsWith("movedef_")) return Movement;
            if (n.StartsWith("weapon_")) return Weapon;
            return null;
        }
    }

    /// <summary>
    /// Every def a pack folder provides. A pack is any folder tree of ModTek mods (RogueTech, BTA, BEX, JK_Variants, ...):
    /// each mod.json's Manifest says which folders hold which defs. Files outside any manifest are found by name.
    /// </summary>
    public sealed class PackIndex
    {
        public readonly string Name, Root;
        public readonly List<SourceFile> Files = new List<SourceFile>();
        public readonly List<string> Authors = new List<string>();
        public readonly List<string> Websites = new List<string>();
        public readonly List<string> Problems = new List<string>();

        public PackIndex(string name, string root) { Name = name; Root = root; }

        static readonly string[] SkipDirs = { ".git", "- old - not used", "old", "backup", "deprecated", "unused" };

        static bool Skipped(string dir) => SkipDirs.Any(s => string.Equals(System.IO.Path.GetFileName(dir), s, StringComparison.OrdinalIgnoreCase));

        public static PackIndex Scan(string name, string root)
        {
            var p = new PackIndex(name, root);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var modJson in Find(root, "mod.json"))
            {
                string dir = System.IO.Path.GetDirectoryName(modJson);
                var mod = Json.TryParse(File.ReadAllText(modJson), out string err);
                if (mod == null) { p.Problems.Add(modJson + ": " + err); continue; }
                string modName = Json.Str(mod, "Name") ?? System.IO.Path.GetFileName(dir);
                string author = Json.Str(mod, "Author");
                if (!string.IsNullOrWhiteSpace(author) && !p.Authors.Contains(author.Trim())) p.Authors.Add(author.Trim());
                string site = Json.Str(mod, "Website");
                if (!string.IsNullOrWhiteSpace(site) && !p.Websites.Contains(site.Trim())) p.Websites.Add(site.Trim());
                foreach (var e in Json.Arr(mod, "Manifest") ?? new List<object>())
                {
                    string type = Json.Str(e, "Type"), rel = Json.Str(e, "Path");
                    if (type == null || rel == null || !DefTypes.Read.Contains(type)) continue;
                    string abs = System.IO.Path.Combine(dir, rel.Replace('/', '\\'));
                    IEnumerable<string> files = File.Exists(abs) ? new[] { abs } : Directory.Exists(abs) ? FilesUnder(abs) : Enumerable.Empty<string>();
                    foreach (var f in files)
                    {
                        if (type != DefTypes.Sprite && !f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!seen.Add(f)) continue;
                        p.Files.Add(new SourceFile { Pack = name, Mod = modName, Author = author, Type = type, Path = f, Id = System.IO.Path.GetFileNameWithoutExtension(f) });
                    }
                }
            }
            // Files no manifest names (packs without a mod.json, or with entries ModTek merges at run time).
            foreach (var f in FilesUnder(root))
            {
                if (seen.Contains(f)) continue;
                string type = DefTypes.FromName(System.IO.Path.GetFileName(f));
                // Portraits a pack keeps outside its manifest (RogueTech: InstallOptions\MechPortraits\<set>\portrait).
                if (type == null && IsImage(f) && f.IndexOf("portrait", StringComparison.OrdinalIgnoreCase) >= 0) type = DefTypes.Sprite;
                if (type == null) continue;
                seen.Add(f);
                p.Files.Add(new SourceFile { Pack = name, Mod = "(no manifest)", Type = type, Path = f, Id = System.IO.Path.GetFileNameWithoutExtension(f) });
            }
            return p;
        }

        static bool IsImage(string f)
        {
            string e = System.IO.Path.GetExtension(f).ToLowerInvariant();
            return e == ".dds" || e == ".png" || e == ".jpg" || e == ".tga";
        }

        static IEnumerable<string> Find(string root, string fileName)
        {
            if (!Directory.Exists(root)) yield break;
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string f = System.IO.Path.Combine(d, fileName);
                if (File.Exists(f)) yield return f;
                string[] subs;
                try { subs = Directory.GetDirectories(d); } catch { continue; }
                foreach (var s in subs) if (!Skipped(s)) stack.Push(s);
            }
        }

        static IEnumerable<string> FilesUnder(string root)
        {
            var stack = new Stack<string>();
            stack.Push(root);
            while (stack.Count > 0)
            {
                string d = stack.Pop();
                string[] files, subs;
                try { files = Directory.GetFiles(d); subs = Directory.GetDirectories(d); } catch { continue; }
                foreach (var f in files) yield return f;
                foreach (var s in subs) if (!Skipped(s)) stack.Push(s);
            }
        }
    }

    /// <summary>
    /// A Community Asset Bundle (CAB) folder: a ModTek mod of Mech models, used exactly as it is (its license forbids taking
    /// anything out of it). The importer only reads which models (prefabs) and hardpoint defs it has, so a Mech that needs one
    /// of them is kept and the folder is installed whole.
    /// </summary>
    public sealed class BundleFolder
    {
        public string Name, Dir, Repo;
        public readonly HashSet<string> Prefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Hardpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Every CAB mod folder (a mod.json with Prefab entries) under <paramref name="root"/>.</summary>
        public static List<BundleFolder> Scan(string root, List<string> problems)
        {
            var r = new List<BundleFolder>();
            if (!Directory.Exists(root)) return r;
            foreach (var repo in Directory.GetDirectories(root))
            {
                foreach (var modJson in Directory.GetFiles(repo, "mod.json", SearchOption.AllDirectories))
                {
                    if (modJson.IndexOf("\\.git\\", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    var mod = Json.TryParse(File.ReadAllText(modJson), out string err);
                    if (mod == null) { problems?.Add(modJson + ": " + err); continue; }
                    var b = new BundleFolder { Name = Json.Str(mod, "Name") ?? Path.GetFileName(Path.GetDirectoryName(modJson)), Dir = Path.GetDirectoryName(modJson), Repo = Path.GetFileName(repo) };
                    foreach (var e in Json.Arr(mod, "Manifest") ?? new List<object>())
                    {
                        string type = Json.Str(e, "Type");
                        if (type == "Prefab")
                        {
                            string bundle = Json.Str(e, "AssetBundleName");
                            if (!string.IsNullOrEmpty(bundle)) b.Prefabs.Add(bundle);
                            string path = Json.Str(e, "Path");
                            if (!string.IsNullOrEmpty(path)) b.Prefabs.Add(Path.GetFileNameWithoutExtension(path));
                        }
                    }
                    string hp = Path.Combine(b.Dir, "hardpoints");
                    if (Directory.Exists(hp)) foreach (var f in Directory.GetFiles(hp, "*.json")) b.Hardpoints.Add(Path.GetFileNameWithoutExtension(f));
                    if (b.Prefabs.Count > 0) r.Add(b);
                }
            }
            return r;
        }

        public bool Clan => Repo.IndexOf("Clan", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}

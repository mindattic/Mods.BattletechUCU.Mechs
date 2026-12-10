using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>An item's weight and size (plain game).</summary>
    public struct ItemSize
    {
        public double Tons;
        public int Slots;
        public ItemSize(double tons, int slots) { Tons = tons; Slots = slots; }
    }

    /// <summary>
    /// What the plain game (UCU's StreamingAssets\data) has: items with their weight and size, Mech models, hardpoint and
    /// movement defs, chassis to borrow missing stats from, and the Mech tags its lances and stores look for.
    /// </summary>
    public sealed class GameCatalog
    {
        public readonly Dictionary<string, ItemSize> Items = new Dictionary<string, ItemSize>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Prefabs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Hardpoints = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Chassis = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Mechs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> Pathing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public readonly HashSet<string> MechTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        /// <summary>Movement defs, each with its walk distance (metres).</summary>
        public readonly List<KeyValuePair<double, Dictionary<string, object>>> Movement = new List<KeyValuePair<double, Dictionary<string, object>>>();
        /// <summary>The plain game's chassis, to borrow stats (melee, stability, LOS points) for a pack chassis that lacks them.</summary>
        public readonly List<Dictionary<string, object>> ChassisTemplates = new List<Dictionary<string, object>>();
        /// <summary>The most common inventory slots per location across the plain game's chassis.</summary>
        public readonly Dictionary<string, int> Slots = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        public bool HasItem(string id) => id != null && Items.ContainsKey(id);

        public static GameCatalog Load(string dataDir)
        {
            var c = new GameCatalog();
            foreach (var dir in new[] { "weapon", "ammunitionBox", "heatsinks", "jumpjets", "upgrades" })
            {
                string d = Path.Combine(dataDir, dir);
                if (!Directory.Exists(d)) continue;
                foreach (var f in Directory.GetFiles(d, "*.json", SearchOption.AllDirectories))
                {
                    object j;
                    try { j = Json.TryParse(File.ReadAllText(f), out _); } catch { continue; }
                    string id = Json.Str(Json.Obj(j, "Description"), "Id");
                    if (string.IsNullOrEmpty(id)) continue;
                    c.Items[id] = new ItemSize(Json.Num(j, "Tonnage"), (int)Json.Num(j, "InventorySize", 1));
                }
            }

            string manifest = Path.Combine(dataDir, "VersionManifest.csv");
            if (File.Exists(manifest))
                foreach (var line in File.ReadLines(manifest))
                {
                    var cols = line.Split(',');
                    if (cols.Length > 7 && cols[1] == "Prefab" && cols[7].StartsWith("chrprfmech_", StringComparison.OrdinalIgnoreCase))
                        c.Prefabs.Add(cols[7]);
                }

            foreach (var f in Files(dataDir, "hardpoints")) c.Hardpoints.Add(Path.GetFileNameWithoutExtension(f));
            foreach (var f in Files(dataDir, "pathing")) c.Pathing.Add(Path.GetFileNameWithoutExtension(f));
            foreach (var f in Files(dataDir, "movement"))
            {
                var j = Json.TryParse(File.ReadAllText(f), out _) as Dictionary<string, object>;
                if (j == null || Path.GetFileName(f).IndexOf("movedef_", StringComparison.OrdinalIgnoreCase) < 0) continue;
                double walk = Json.Num(j, "MaxWalkDistance");
                if (walk > 0 && f.IndexOf("Wheeled", StringComparison.OrdinalIgnoreCase) < 0 && f.IndexOf("Tracked", StringComparison.OrdinalIgnoreCase) < 0 && f.IndexOf("Hover", StringComparison.OrdinalIgnoreCase) < 0)
                    c.Movement.Add(new KeyValuePair<double, Dictionary<string, object>>(walk, j));
            }
            var slotVotes = new Dictionary<string, Dictionary<int, int>>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in Files(dataDir, "chassis"))
            {
                var j = Json.TryParse(File.ReadAllText(f), out _) as Dictionary<string, object>;
                if (j == null) continue;
                c.Chassis.Add(Path.GetFileNameWithoutExtension(f));
                c.ChassisTemplates.Add(j);
                foreach (var loc in Json.Arr(j, "Locations") ?? new List<object>())
                {
                    string name = Json.Str(loc, "Location");
                    if (name == null) continue;
                    if (!slotVotes.TryGetValue(name, out var votes)) slotVotes[name] = votes = new Dictionary<int, int>();
                    int s = (int)Json.Num(loc, "InventorySlots");
                    votes[s] = votes.TryGetValue(s, out int n) ? n + 1 : 1;
                }
            }
            foreach (var kv in slotVotes) c.Slots[kv.Key] = kv.Value.OrderByDescending(v => v.Value).First().Key;
            foreach (var f in Files(dataDir, "mech"))
            {
                var j = Json.TryParse(File.ReadAllText(f), out _);
                if (j == null) continue;
                c.Mechs.Add(Path.GetFileNameWithoutExtension(f));
                foreach (var t in Json.Tags(j, "MechTags")) c.MechTags.Add(t);
            }
            return c;
        }

        static IEnumerable<string> Files(string dataDir, string sub)
        {
            string d = Path.Combine(dataDir, sub);
            return Directory.Exists(d) ? Directory.GetFiles(d, "*.json", SearchOption.AllDirectories) : Enumerable.Empty<string>();
        }

        /// <summary>The plain game's chassis closest in tonnage, to borrow stats from.</summary>
        public Dictionary<string, object> TemplateFor(double tonnage)
        {
            return ChassisTemplates.OrderBy(t => Math.Abs(Json.Num(t, "Tonnage") - tonnage)).FirstOrDefault();
        }

        /// <summary>A movement def for a walk speed in MP (30 m per MP), copied from the plain game's closest one.</summary>
        public Dictionary<string, object> MovementFor(int walkMp, string id)
        {
            if (Movement.Count == 0) return null;
            double walk = walkMp * 30.0;
            var best = Movement.OrderBy(m => Math.Abs(m.Key - walk)).First();
            var m2 = (Dictionary<string, object>)Json.Clone(best.Value);
            double scale = best.Key > 0 ? walk / best.Key : 1;
            m2["MaxWalkDistance"] = walk;
            m2["MaxSprintDistance"] = Math.Round(Json.Num(best.Value, "MaxSprintDistance") * scale);
            foreach (var k in new[] { "WalkVelocity", "RunVelocity", "SprintVelocity", "LimpVelocity" })
                if (m2.ContainsKey(k)) m2[k] = Math.Round(Json.Num(best.Value, k) * scale, 1);
            m2["Description"] = new Dictionary<string, object> { ["Id"] = id, ["Name"] = "Walk " + walkMp, ["Details"] = "", ["Icon"] = "" };
            return m2;
        }
    }
}

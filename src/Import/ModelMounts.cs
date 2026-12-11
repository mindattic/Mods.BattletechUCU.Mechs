using System;
using System.Collections.Generic;
using System.Linq;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>
    /// A Mech model's weapon mounts, read from its HardpointDataDef: per location, one group of weapon models per mount.
    /// The game picks a weapon's model from the groups in its location (MechHardpointRules.GetWeaponPrefabName); a weapon in
    /// a location with no free group that fits it falls through to a fallback that can crash the load. So every imported
    /// Mech's weapons are fitted to these groups, and its chassis offers exactly one mount per group.
    /// </summary>
    public static class ModelMounts
    {
        public static readonly string[] Types = { "Energy", "Ballistic", "Missile", "AntiPersonnel" };

        /// <summary>The mount types a group of weapon models can show (the game's own filters: _bh, _eh, _mh, _ah; support also takes small lasers, flamers and MGs).</summary>
        public static HashSet<string> Supports(IEnumerable<string> group)
        {
            var s = new HashSet<string>();
            foreach (var raw in group)
            {
                string n = (raw ?? "").ToLowerInvariant();
                if (n.Contains("_bh")) s.Add("Ballistic");
                if (n.Contains("_eh")) s.Add("Energy");
                if (n.Contains("_mh")) s.Add("Missile");
                if (n.Contains("_ah") || n.Contains("_laser_eh") || n.Contains("_flamer_eh") || n.Contains("_mg_bh")) s.Add("AntiPersonnel");
            }
            return s;
        }

        /// <summary>Per location (MechConverter.Locations names), the groups and what each can show; null if the def has none.</summary>
        public static Dictionary<string, List<HashSet<string>>> Read(object hardpointDef)
        {
            var map = new Dictionary<string, List<HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in Json.Arr(hardpointDef, "HardpointData") ?? new List<object>())
            {
                string loc = MechConverter.Locations.FirstOrDefault(l => string.Equals(l, Json.Str(e, "location"), StringComparison.OrdinalIgnoreCase));
                if (loc == null) continue;
                if (!map.TryGetValue(loc, out var groups)) map[loc] = groups = new List<HashSet<string>>();
                foreach (var g in Json.Arr(e, "weapons") ?? new List<object>())
                {
                    var names = (g as List<object> ?? new List<object>()).OfType<string>().ToList();
                    var s = Supports(names);
                    if (s.Count > 0) groups.Add(s);
                }
            }
            return map.Values.Any(g => g.Count > 0) ? map : null;
        }

        /// <summary>
        /// The mounts every copy has, when several loaded mods define the same hardpoint def differently (the game uses
        /// whichever loads last): per location the fewest groups, each showing only what that group shows in every copy.
        /// </summary>
        public static Dictionary<string, List<HashSet<string>>> ReadAll(IEnumerable<object> hardpointDefs)
        {
            var copies = hardpointDefs.Select(Read).ToList();
            if (copies.Count == 0 || copies.Any(c => c == null)) return null;
            var map = new Dictionary<string, List<HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var loc in copies[0].Keys)
            {
                var per = copies.Select(c => c.TryGetValue(loc, out var g) ? g.OrderBy(s => s.Count).ThenBy(s => string.Join(",", s.OrderBy(x => x))).ToList() : new List<HashSet<string>>()).ToList();
                int n = per.Min(p => p.Count);
                var groups = new List<HashSet<string>>();
                for (int g = 0; g < n; g++)
                {
                    var s = new HashSet<string>(per[0][g]);
                    foreach (var p in per.Skip(1)) s.IntersectWith(p[g]);
                    if (s.Count > 0) groups.Add(s);
                }
                map[loc] = groups;
            }
            return map.Values.Any(g => g.Count > 0) ? map : null;
        }

        /// <summary>Where a weapon that doesn't fit its own location tries next: the nearest locations first, then any.</summary>
        static readonly Dictionary<string, string[]> Near = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["Head"] = new[] { "CenterTorso", "LeftTorso", "RightTorso" },
            ["CenterTorso"] = new[] { "LeftTorso", "RightTorso", "Head" },
            ["LeftTorso"] = new[] { "LeftArm", "CenterTorso", "RightTorso" },
            ["RightTorso"] = new[] { "RightArm", "CenterTorso", "LeftTorso" },
            ["LeftArm"] = new[] { "LeftTorso", "RightArm", "CenterTorso" },
            ["RightArm"] = new[] { "RightTorso", "LeftArm", "CenterTorso" },
            ["LeftLeg"] = new[] { "LeftTorso", "RightLeg", "CenterTorso" },
            ["RightLeg"] = new[] { "RightTorso", "LeftLeg", "CenterTorso" },
        };

        public struct Placed
        {
            public string Location; // null: no free mount anywhere on the model
            public int Group;
        }

        /// <summary>
        /// Fits weapons (location, mount type) to the model's groups, one weapon per group: its own location first, then the
        /// nearest; within a location the free group that can show the fewest other types. Deterministic.
        /// </summary>
        public static List<Placed> Fit(IList<KeyValuePair<string, string>> weapons, Dictionary<string, List<HashSet<string>>> groups)
        {
            var used = new HashSet<string>();
            var result = new List<Placed>();
            foreach (var w in weapons)
            {
                var order = new List<string> { w.Key };
                if (Near.TryGetValue(w.Key ?? "", out var near)) order.AddRange(near);
                order.AddRange(MechConverter.Locations);
                Placed p = new Placed { Location = null, Group = -1 };
                foreach (var loc in order.Distinct())
                {
                    if (!groups.TryGetValue(loc, out var gs)) continue;
                    int best = -1;
                    for (int g = 0; g < gs.Count; g++)
                        if (gs[g].Contains(w.Value) && !used.Contains(loc + "#" + g) && (best < 0 || gs[g].Count < gs[best].Count)) best = g;
                    if (best >= 0) { p = new Placed { Location = loc, Group = best }; used.Add(loc + "#" + best); break; }
                }
                result.Add(p);
            }
            return result;
        }
    }
}

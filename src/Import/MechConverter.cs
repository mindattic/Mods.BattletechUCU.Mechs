using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mods.BattletechUCU.Mechs.Import
{
    public enum Side { InnerSphere, Clan }

    /// <summary>One converted Mech: plain-game ChassisDef and MechDef JSON, plus what they need installed beside them.</summary>
    public sealed class StandardMech
    {
        public string Id, ChassisId, Name, Pack, Mod, Author;
        public Side Side;
        public double Tonnage;
        public string Prefab, PrefabFrom;          // "game" or the bundle folder's name
        public int? Year;                          // first built (MegaMek), or null
        public string HardpointsId, HardpointsFrom; // "game", "bundle:<name>", or a pack file path to copy
        public int WalkMp;
        public string MovementId;
        public string IconId, IconFile;             // IconFile: a pack sprite to copy, or null
        public Dictionary<string, object> ChassisJson, MechJson;
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>What the converter needs to look things up; filled by the importer, faked in tests.</summary>
    public sealed class ConvertContext
    {
        public GameCatalog Game;
        public List<BundleFolder> Bundles = new List<BundleFolder>();
        /// <summary>A pack def by id and type (WeaponDef, HardpointDataDef, MovementCapabilitiesDef), or null.</summary>
        public Func<string, string, SourceFile> PackFile = (id, type) => null;
        /// <summary>Reads a pack file's JSON (cached by the importer).</summary>
        public Func<string, object> Read = path => null;
        /// <summary>Whether the game has a sprite with this id (StreamingAssets\sprites).</summary>
        public Func<string, bool> GameSprite = id => false;
        /// <summary>A pack sprite file for an icon id, or null.</summary>
        public Func<string, string> PackSprite = id => null;
        /// <summary>Every loaded copy of a hardpoint def (JSON) by id and where it was found ("game", "bundle:&lt;name&gt;", or a pack file path), or null.</summary>
        public Func<string, string, List<object>> HardpointDef = (id, from) => new List<object>();
        /// <summary>When each Mech was first built (MegaMek's data); empty when it isn't downloaded.</summary>
        public IntroYears Years = new IntroYears();
    }

    /// <summary>
    /// The standard conversion: any pack's ChassisDef + MechDefs become plain-game defs that load with nothing but the
    /// plain game and the CAB folders the models come from. Items map through <see cref="ItemMap"/>; ammo is rebuilt from the
    /// weapons; speed comes from the engine (or the pack's movement def); weight is set so armor and loadout fit; stats the
    /// pack leaves to MechEngineer are taken from the plain game's chassis closest in tonnage.
    /// </summary>
    public static class MechConverter
    {
        public static readonly string[] Locations = { "Head", "LeftArm", "LeftTorso", "CenterTorso", "RightTorso", "RightArm", "LeftLeg", "RightLeg" };
        static readonly string[] Torsos = { "CenterTorso", "LeftTorso", "RightTorso" };
        static readonly Regex EngineCore = new Regex(@"engine_?core_?(\d{2,3})|engine_?(\d{2,3})(?!\d)", RegexOptions.IgnoreCase);
        public const double ArmorPerTon = 80.0;

        sealed class Item
        {
            public string Id, Type, Location, Ammo;
        }

        /// <summary>
        /// Converts a chassis and the MechDefs that use it. Returns the Mechs that made it; <paramref name="dropped"/> gets
        /// "id: why" for every Mech left out.
        /// </summary>
        public static List<StandardMech> Convert(SourceFile chassisFile, Dictionary<string, object> chassis, List<KeyValuePair<SourceFile, Dictionary<string, object>>> mechs, ConvertContext ctx, List<string> dropped)
        {
            var result = new List<StandardMech>();
            string chassisId = Json.Str(Json.Obj(chassis, "Description"), "Id") ?? chassisFile.Id;

            // ---- the model ----
            string prefab = Json.Str(chassis, "PrefabIdentifier");
            string prefabFrom = null;
            BundleFolder bundle = null;
            if (!string.IsNullOrEmpty(prefab))
            {
                if (ctx.Game.Prefabs.Contains(prefab)) prefabFrom = "game";
                else
                {
                    bundle = ctx.Bundles.FirstOrDefault(b => b.Prefabs.Contains(prefab));
                    if (bundle != null) prefabFrom = bundle.Name;
                }
            }
            if (prefabFrom == null)
            {
                foreach (var m in mechs) dropped.Add(m.Key.Id + ": its model " + (prefab ?? "(none)") + " is not in the game or in any downloaded asset bundle");
                return result;
            }

            // ---- hardpoint visuals ----
            string hpId = Json.Str(chassis, "HardpointDataDefID");
            string hpFrom = null;
            if (!string.IsNullOrEmpty(hpId))
            {
                if (ctx.Game.Hardpoints.Contains(hpId)) hpFrom = "game";
                else if (bundle != null && bundle.Hardpoints.Contains(hpId)) hpFrom = "bundle:" + bundle.Name;
                else
                {
                    var other = ctx.Bundles.FirstOrDefault(b => b.Hardpoints.Contains(hpId));
                    if (other != null) hpFrom = "bundle:" + other.Name;
                    else { var f = ctx.PackFile(hpId, DefTypes.Hardpoints); if (f != null) hpFrom = f.Path; }
                }
            }
            if (hpFrom == null)
            {
                foreach (var m in mechs) dropped.Add(m.Key.Id + ": no hardpoint def " + (hpId ?? "(none)") + " for its model");
                return result;
            }

            var model = ModelMounts.ReadAll(ctx.HardpointDef(hpId, hpFrom));
            if (model == null)
            {
                foreach (var m in mechs) dropped.Add(m.Key.Id + ": its model's hardpoint def " + hpId + " has no weapon mounts");
                return result;
            }

            double tonnage = Json.Num(chassis, "Tonnage");
            if (tonnage < 10 || tonnage > 200)
            {
                foreach (var m in mechs) dropped.Add(m.Key.Id + ": chassis tonnage " + tonnage + " is not a Mech's");
                return result;
            }
            var template = ctx.Game.TemplateFor(tonnage);

            // ---- loadouts first: the chassis' hardpoints must take every variant's weapons ----
            var fixedItems = Json.Arr(chassis, "FixedEquipment") ?? new List<object>();
            var loadouts = new List<KeyValuePair<KeyValuePair<SourceFile, Dictionary<string, object>>, List<Item>>>();
            int walkFromEngine = 0;
            foreach (var e in fixedItems)
            {
                int r = EngineRating(Json.Str(e, "ComponentDefID"));
                if (r > 0) walkFromEngine = Math.Max(walkFromEngine, (int)Math.Floor(r / tonnage));
            }
            var notes = new HashSet<string>();
            foreach (var m in mechs)
            {
                var items = new List<Item>();
                var ammoBoxes = new Dictionary<string, List<string>>();
                var all = (Json.Arr(m.Value, "inventory") ?? new List<object>()).Concat(fixedItems);
                foreach (var e in all)
                {
                    string id = Json.Str(e, "ComponentDefID");
                    string type = Json.Str(e, "ComponentDefType");
                    string loc = Json.Str(e, "MountedLocation");
                    if (string.IsNullOrEmpty(id) || !Locations.Contains(loc)) continue;
                    int er = EngineRating(id);
                    if (er > 0) { walkFromEngine = Math.Max(walkFromEngine, (int)Math.Floor(er / tonnage)); continue; }
                    if ((type ?? "").Equals("AmmunitionBox", StringComparison.OrdinalIgnoreCase) || id.StartsWith("Ammo", StringComparison.OrdinalIgnoreCase))
                    {
                        string fam = AmmoFamily(id);
                        if (fam != null) { if (!ammoBoxes.TryGetValue(fam, out var l)) ammoBoxes[fam] = l = new List<string>(); l.Add(loc); }
                        continue;
                    }
                    string sub = null, cat = null;
                    var wf = ctx.PackFile(id, DefTypes.Weapon);
                    if (wf != null) { var wj = ctx.Read(wf.Path); sub = Json.Str(wj, "WeaponSubType") ?? Json.Str(wj, "Type"); cat = Json.Str(wj, "Category"); }
                    var choice = ItemMap.Map(id, type, sub, cat, ctx.Game.HasItem);
                    if (choice.Id == null || !ctx.Game.HasItem(choice.Id))
                    {
                        if (choice.Dropped != null && (type ?? "").Equals("Weapon", StringComparison.OrdinalIgnoreCase)) notes.Add("left out " + id + " (" + choice.Dropped + ")");
                        continue;
                    }
                    if (choice.Id != id && choice.Type == "Weapon") notes.Add(id + " -> " + choice.Id);
                    items.Add(new Item { Id = choice.Id, Type = choice.Type, Location = loc, Ammo = choice.AmmoFamily });
                }
                // Ammo: the pack's boxes per family, at least one per family a weapon fires.
                foreach (var fam in items.Where(i => i.Ammo != null).Select(i => i.Ammo).Distinct().ToList())
                {
                    string box = ItemMap.AmmoBox(fam);
                    if (box == null || !ctx.Game.HasItem(box)) continue;
                    var boxLocs = ammoBoxes.TryGetValue(fam, out var l) ? l : (fam.StartsWith("AC") && ammoBoxes.TryGetValue("AC", out var any) ? any : null);
                    int n = Math.Max(1, Math.Min(4, boxLocs?.Count ?? 1));
                    string home = items.First(i => i.Ammo == fam).Location;
                    for (int k = 0; k < n; k++)
                    {
                        string loc = boxLocs != null && k < boxLocs.Count ? boxLocs[k] : (Torsos.Contains(home) ? home : "CenterTorso");
                        items.Add(new Item { Id = box, Type = "AmmunitionBox", Location = loc });
                    }
                }
                loadouts.Add(new KeyValuePair<KeyValuePair<SourceFile, Dictionary<string, object>>, List<Item>>(m, items));
            }

            // ---- weapons to the model's mounts (see ModelMounts): first each variant freely, so each mount takes the type
            //      most variants want there; then every variant against those fixed mounts, moving or leaving out what can't show ----
            var votes = new Dictionary<string, Dictionary<string, int>>();
            foreach (var l in loadouts)
            {
                var ws = l.Value.Where(i => i.Type == "Weapon").ToList();
                var fit = ModelMounts.Fit(ws.Select(w => new KeyValuePair<string, string>(w.Location, ItemMap.MountOf(w.Id))).ToList(), model);
                for (int k = 0; k < ws.Count; k++)
                {
                    if (fit[k].Location == null) continue;
                    string key = fit[k].Location + "#" + fit[k].Group;
                    if (!votes.TryGetValue(key, out var v)) votes[key] = v = new Dictionary<string, int>();
                    string mt = ItemMap.MountOf(ws[k].Id);
                    v[mt] = (v.TryGetValue(mt, out int c) ? c : 0) + 1;
                }
            }
            var mountTypes = new Dictionary<string, List<HashSet<string>>>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in model)
            {
                var list = new List<HashSet<string>>();
                for (int g = 0; g < kv.Value.Count; g++)
                {
                    string type = votes.TryGetValue(kv.Key + "#" + g, out var v) && v.Count > 0
                        ? v.OrderByDescending(x => x.Value).ThenBy(x => Array.IndexOf(ModelMounts.Types, x.Key)).First().Key
                        : ModelMounts.Types.First(x => kv.Value[g].Contains(x));
                    list.Add(new HashSet<string> { type });
                }
                mountTypes[kv.Key] = list;
            }
            foreach (var l in loadouts)
            {
                var ws = l.Value.Where(i => i.Type == "Weapon").ToList();
                var fit = ModelMounts.Fit(ws.Select(w => new KeyValuePair<string, string>(w.Location, ItemMap.MountOf(w.Id))).ToList(), mountTypes);
                for (int k = 0; k < ws.Count; k++)
                {
                    if (fit[k].Location == null) { l.Value.Remove(ws[k]); notes.Add("left out " + ws[k].Id + " (the model has no free mount for it)"); }
                    else if (fit[k].Location != ws[k].Location) { notes.Add(ws[k].Id + " moved from " + ws[k].Location + " to " + fit[k].Location + " (where the model can show it)"); ws[k].Location = fit[k].Location; }
                }
                // Ammo for a weapon that was left out goes too.
                var boxesKept = new HashSet<string>(l.Value.Where(i => i.Ammo != null).Select(i => ItemMap.AmmoBox(i.Ammo)).Where(b => b != null));
                l.Value.RemoveAll(i => i.Type == "AmmunitionBox" && !boxesKept.Contains(i.Id));
            }

            // ---- speed ----
            int walk = walkFromEngine;
            string moveId = Json.Str(chassis, "MovementCapDefID");
            if (walk <= 0 && !string.IsNullOrEmpty(moveId))
            {
                var mf = ctx.PackFile(moveId, DefTypes.Movement);
                double dist = mf != null ? Json.Num(ctx.Read(mf.Path), "MaxWalkDistance") : 0;
                if (dist <= 0) { var gm = ctx.Game.Movement.FirstOrDefault(x => string.Equals(Json.Str(Json.Obj(x.Value, "Description"), "Id"), moveId, StringComparison.OrdinalIgnoreCase)); dist = gm.Key; }
                if (dist > 0) walk = (int)Math.Round(dist / 30.0);
            }
            if (walk <= 0) walk = tonnage <= 35 ? 6 : tonnage <= 55 ? 5 : tonnage <= 75 ? 4 : 3;
            walk = Math.Max(2, Math.Min(10, walk));

            // ---- the chassis ----
            var ch = new Dictionary<string, object>();
            var desc = (Json.Obj(chassis, "Description") != null ? (Dictionary<string, object>)Json.Clone(Json.Obj(chassis, "Description")) : new Dictionary<string, object>());
            desc["Id"] = chassisId;
            string icon = Json.Str(desc, "Icon");
            string iconFile = null;
            if (string.IsNullOrEmpty(icon) || !ctx.GameSprite(icon))
            {
                iconFile = string.IsNullOrEmpty(icon) ? null : ctx.PackSprite(icon);
                if (iconFile == null) { icon = Json.Str(Json.Obj(template, "Description"), "Icon"); desc["Icon"] = icon; }
            }
            ch["Description"] = desc;
            ch["MovementCapDefID"] = "movedef_bucu_walk" + walk;
            string weight = WeightClass(tonnage);
            string pathing = Json.Str(chassis, "PathingCapDefID");
            ch["PathingCapDefID"] = pathing != null && ctx.Game.Pathing.Contains(pathing) ? pathing : "pathingdef_" + weight.ToLowerInvariant();
            ch["HardpointDataDefID"] = hpId;
            ch["PrefabIdentifier"] = prefab;
            ch["PrefabBase"] = Json.Str(chassis, "PrefabBase") ?? Json.Str(template, "PrefabBase");
            ch["Tonnage"] = tonnage;
            ch["weightClass"] = weight;
            foreach (var k in new[] { "BattleValue", "TopSpeed", "TurnRadius", "Stability", "SpotterDistanceMultiplier", "VisibilityMultiplier", "SensorRangeMultiplier", "Signature", "Radius", "MeleeDamage", "MeleeInstability", "MeleeToHitModifier", "DFADamage", "DFAToHitModifier", "DFASelfDamage", "DFAInstability" })
            {
                double v = Json.Num(chassis, k, double.NaN);
                if (double.IsNaN(v) || (v == 0 && Json.Num(template, k) != 0 && (k.StartsWith("Melee") || k.StartsWith("DFA") || k == "Stability" || k == "Radius" || k == "TopSpeed")))
                {
                    double t = Json.Num(template, k);
                    double tt = Json.Num(template, "Tonnage", tonnage);
                    v = (k.StartsWith("Melee") && k != "MeleeToHitModifier") || (k.StartsWith("DFA") && k != "DFAToHitModifier") || k == "Stability" || k == "BattleValue" ? Math.Round(t * tonnage / Math.Max(1, tt)) : t;
                }
                ch[k] = v;
            }
            ch["StabilityDefenses"] = Json.Arr(chassis, "StabilityDefenses") ?? Json.Arr(template, "StabilityDefenses") ?? new List<object> { 0.0, 0.0, 0.0, 0.0, 0.0, 0.0 };
            ch["PunchesWithLeftArm"] = Json.Bool(chassis, "PunchesWithLeftArm");
            ch["MaxJumpjets"] = (double)Math.Max(Json.Num(chassis, "MaxJumpjets"), loadouts.Count == 0 ? 0 : loadouts.Max(l => l.Value.Count(i => i.Type == "JumpJet")));
            ch["Heatsinks"] = 0.0;
            ch["LOSSourcePositions"] = Json.Arr(chassis, "LOSSourcePositions") ?? Json.Arr(template, "LOSSourcePositions") ?? new List<object>();
            ch["LOSTargetPositions"] = Json.Arr(chassis, "LOSTargetPositions") ?? Json.Arr(template, "LOSTargetPositions") ?? new List<object>();
            ch["VariantName"] = Json.Str(chassis, "VariantName") ?? "";
            ch["StockRole"] = Json.Str(chassis, "StockRole") ?? "";
            ch["YangsThoughts"] = Json.Str(chassis, "YangsThoughts") ?? "";

            var srcLocs = (Json.Arr(chassis, "Locations") ?? new List<object>()).OfType<Dictionary<string, object>>().ToDictionary(l => Json.Str(l, "Location") ?? "", l => l, StringComparer.OrdinalIgnoreCase);
            var tplLocs = (Json.Arr(template, "Locations") ?? new List<object>()).OfType<Dictionary<string, object>>().ToDictionary(l => Json.Str(l, "Location") ?? "", l => l, StringComparer.OrdinalIgnoreCase);
            var locs = new List<object>();
            var maxArmor = new Dictionary<string, double>();
            var maxRear = new Dictionary<string, double>();
            foreach (var name in Locations)
            {
                srcLocs.TryGetValue(name, out var src);
                tplLocs.TryGetValue(name, out var tpl);
                double tplScale = tonnage / Math.Max(1, Json.Num(template, "Tonnage", tonnage));
                double structure = Json.Num(src, "InternalStructure");
                if (structure <= 0) structure = Math.Round(Json.Num(tpl, "InternalStructure") * tplScale);
                double armor = Json.Num(src, "MaxArmor");
                if (armor <= 0) armor = Math.Round(Json.Num(tpl, "MaxArmor") * tplScale);
                double rear = Json.Num(src, "MaxRearArmor", -1);
                if (Torsos.Contains(name) && rear <= 0) rear = Math.Round(Math.Max(Json.Num(tpl, "MaxRearArmor"), armor * 0.5));
                if (!Torsos.Contains(name)) rear = -1;
                maxArmor[name] = armor;
                maxRear[name] = rear;

                // Hardpoints: exactly the model's mounts here, one per group of weapon models, so no refit can ask the
                // game for a weapon model this Mech doesn't have.
                var hps = new List<object>();
                if (mountTypes.TryGetValue(name, out var groupTypes))
                    foreach (var g in groupTypes)
                        hps.Add(new Dictionary<string, object> { ["WeaponMount"] = g.First(), ["Omni"] = false });

                int slots = ctx.Game.Slots.TryGetValue(name, out int s) ? s : 8;
                foreach (var l in loadouts)
                {
                    int used = l.Value.Where(i => i.Location == name).Sum(i => ctx.Game.Items.TryGetValue(i.Id, out var sz) ? Math.Max(1, sz.Slots) : 1);
                    slots = Math.Max(slots, used);
                }
                locs.Add(new Dictionary<string, object>
                {
                    ["Location"] = name, ["Hardpoints"] = hps, ["Tonnage"] = 0.0, ["InventorySlots"] = (double)slots,
                    ["MaxArmor"] = armor, ["MaxRearArmor"] = rear, ["InternalStructure"] = structure,
                });
            }
            ch["Locations"] = locs;
            var chassisTags = Json.Tags(chassis, "ChassisTags").Where(t => !t.StartsWith("ArmLimit", StringComparison.OrdinalIgnoreCase)).ToList();

            // ---- weight: the plain game's structure+engine share for this tonnage, the rest for armor and loadout ----
            double ratio = Json.Num(template, "InitialTonnage") / Math.Max(1, Json.Num(template, "Tonnage", tonnage));
            if (ratio <= 0.05 || ratio > 0.8) ratio = 0.3;
            double initial = Math.Round(tonnage * ratio * 2, MidpointRounding.AwayFromZero) / 2;
            // A variant whose plain-game weapons (heavier than tabletop) don't fit: the chassis gives up structure and engine
            // weight for it, down to a tenth of its tonnage, before heat sinks and armor are cut.
            foreach (var l in loadouts)
            {
                double items = l.Value.Where(i => i.Type != "HeatSink").Sum(i => ctx.Game.Items.TryGetValue(i.Id, out var sz) ? sz.Tons : 1);
                double armor = (Json.Arr(l.Key.Value, "Locations") ?? new List<object>()).Sum(x => Math.Max(0, Json.Num(x, "AssignedArmor")) + Math.Max(0, Json.Num(x, "AssignedRearArmor"))) / ArmorPerTon;
                double room = tonnage - items - armor * 0.6;
                if (room < initial) initial = Math.Max(Math.Ceiling(tonnage * 0.1 * 2) / 2, Math.Floor(room * 2) / 2);
            }
            ch["InitialTonnage"] = initial;

            // ---- each MechDef ----
            foreach (var l in loadouts)
            {
                var src = l.Key.Value;
                var file = l.Key.Key;
                string mechId = Json.Str(Json.Obj(src, "Description"), "Id") ?? file.Id;
                var items = l.Value;
                double ItemsTons() => items.Sum(i => ctx.Game.Items.TryGetValue(i.Id, out var sz) ? sz.Tons : 1);

                var armorBy = new Dictionary<string, double[]>();
                foreach (var loc in (Json.Arr(src, "Locations") ?? new List<object>()))
                {
                    string n = Json.Str(loc, "Location");
                    if (n == null || !maxArmor.ContainsKey(n)) continue;
                    double a = Math.Min(maxArmor[n], Math.Max(0, Json.Num(loc, "AssignedArmor", Json.Num(loc, "CurrentArmor"))));
                    double r = maxRear[n] < 0 ? -1 : Math.Min(maxRear[n], Math.Max(0, Json.Num(loc, "AssignedRearArmor", Json.Num(loc, "CurrentRearArmor"))));
                    armorBy[n] = new[] { a, r };
                }
                foreach (var n in Locations) if (!armorBy.ContainsKey(n)) armorBy[n] = new[] { maxArmor[n] * 0.7, maxRear[n] < 0 ? -1 : maxRear[n] * 0.5 };
                double ArmorTons() => armorBy.Values.Sum(v => v[0] + Math.Max(0, v[1])) / ArmorPerTon;

                double budget = tonnage - initial;
                // Too heavy for the plain game's rules: heat sinks go first (the engine has ten), then armor evenly.
                while (ItemsTons() + ArmorTons() > budget + 1e-6 && items.Any(i => i.Type == "HeatSink"))
                {
                    items.Remove(items.Last(i => i.Type == "HeatSink"));
                    notes.Add("fewer heat sinks to fit the plain game's weights");
                }
                double over = ItemsTons() + ArmorTons() - budget;
                if (over > 1e-6)
                {
                    double armorPts = ArmorTons() * ArmorPerTon;
                    double keep = Math.Max(0, (armorPts - over * ArmorPerTon) / Math.Max(1, armorPts));
                    foreach (var v in armorBy.Values) { v[0] = Math.Floor(v[0] * keep / 5) * 5; if (v[1] > 0) v[1] = Math.Floor(v[1] * keep / 5) * 5; }
                    notes.Add("armor trimmed to fit the plain game's weights");
                }
                if (ItemsTons() + ArmorTons() > budget + 1e-6)
                {
                    dropped.Add(mechId + ": its loadout alone outweighs the chassis under the plain game's rules");
                    continue;
                }

                var mechLocs = Locations.Select(n => (object)new Dictionary<string, object>
                {
                    ["DamageLevel"] = "Functional", ["Location"] = n,
                    ["CurrentArmor"] = armorBy[n][0], ["CurrentRearArmor"] = armorBy[n][1], ["CurrentInternalStructure"] = Json.Num(locs.OfType<Dictionary<string, object>>().First(x => (string)x["Location"] == n), "InternalStructure"),
                    ["AssignedArmor"] = armorBy[n][0], ["AssignedRearArmor"] = armorBy[n][1],
                }).ToList();
                // Weapons are numbered per location (0, 1, ...) like the plain game's MechDefs, so their models attach.
                var slotIndex = new Dictionary<string, int>();
                var inv = items.Select(i =>
                {
                    double hs = -1;
                    if (i.Type == "Weapon") { int k = slotIndex.TryGetValue(i.Location, out int c) ? c : 0; slotIndex[i.Location] = k + 1; hs = k; }
                    return (object)new Dictionary<string, object>
                    {
                        ["MountedLocation"] = i.Location, ["ComponentDefID"] = i.Id, ["SimGameUID"] = null, ["ComponentDefType"] = i.Type,
                        ["HardpointSlot"] = hs, ["GUID"] = null, ["DamageLevel"] = "Functional", ["prefabName"] = null, ["hasPrefabName"] = false,
                    };
                }).ToList();

                var side = SideOf(chassisTags, Json.Tags(src, "MechTags"), mechId, bundle);
                var tags = MechTags(Json.Tags(src, "MechTags"), ctx.Game.MechTags, weight, side, file.Pack);
                var mdesc = Json.Obj(src, "Description") != null ? (Dictionary<string, object>)Json.Clone(Json.Obj(src, "Description")) : new Dictionary<string, object>();
                mdesc["Id"] = mechId;
                int? year = YearOf(ctx.Years, mechId, Json.Str(desc, "Name"), Json.Str(ch, "VariantName"), Json.Str(mdesc, "UIName"));
                Mark(mdesc, side, file.Pack, prefabFrom, year);
                if (string.IsNullOrEmpty(Json.Str(mdesc, "Icon")) || Json.Str(mdesc, "Icon") != icon) mdesc["Icon"] = icon;
                if (Json.Num(mdesc, "Cost") <= 0) mdesc["Cost"] = Math.Round(tonnage * 60000);
                if (!mdesc.ContainsKey("Rarity")) mdesc["Rarity"] = 3.0;
                if (!mdesc.ContainsKey("Purchasable")) mdesc["Purchasable"] = true;
                var mech = new Dictionary<string, object>
                {
                    ["MechTags"] = new Dictionary<string, object> { ["items"] = tags.Cast<object>().ToList(), ["tagSetSourceFile"] = "" },
                    ["ChassisID"] = chassisId,
                    ["HeraldryID"] = null,
                    ["Description"] = mdesc,
                    ["simGameMechPartCost"] = Json.Num(src, "simGameMechPartCost") > 0 ? Json.Num(src, "simGameMechPartCost") : Math.Round(Json.Num(mdesc, "Cost") / 10),
                    ["Version"] = 1.0,
                    ["Locations"] = mechLocs,
                    ["inventory"] = inv,
                };

                var sm = new StandardMech
                {
                    Id = mechId, ChassisId = chassisId, Name = Json.Str(mdesc, "UIName") ?? Json.Str(mdesc, "Name") ?? mechId,
                    Pack = file.Pack, Mod = file.Mod, Author = file.Author, Side = side, Tonnage = tonnage,
                    Prefab = prefab, PrefabFrom = prefabFrom, Year = year, HardpointsId = hpId, HardpointsFrom = hpFrom,
                    WalkMp = walk, MovementId = "movedef_bucu_walk" + walk, IconId = icon, IconFile = iconFile,
                    MechJson = mech,
                };
                sm.Notes.AddRange(notes);
                result.Add(sm);
            }
            if (result.Count > 0)
            {
                var sideTag = result.Any(r => r.Side == Side.Clan) ? "bucu_clan" : "bucu_innersphere";
                chassisTags.Add("bucu_imported");
                chassisTags.Add(sideTag);
                ch["ChassisTags"] = new Dictionary<string, object> { ["items"] = chassisTags.Distinct().Cast<object>().ToList(), ["tagSetSourceFile"] = "" };
                var chassisSide = result.Count(r => r.Side == Side.Clan) * 2 >= result.Count ? Side.Clan : Side.InnerSphere;
                Mark((Dictionary<string, object>)ch["Description"], chassisSide, chassisFile.Pack, prefabFrom, result.Where(r => r.Year.HasValue).Select(r => r.Year).Min());
                foreach (var r in result) r.ChassisJson = ch;
            }
            return result;
        }

        /// <summary>
        /// The tell (owner, 2026-12-10): every imported Mech says it is one, so an odd Mech is never mistaken for a bug.
        /// Its names end in " (IS)" or " (Clan)" (Mech Bay, stores, salvage, lance screen, combat), and its description
        /// starts with its era stamp (owner, 2026-12-11: BattleTech's era and the year it was first built, "(Star League,
        /// 2572)", or a best guess, "(Jihad, ~3070)") and the pack it was imported from:
        /// "Unofficial (BattleMechs, Clan Invasion, 3051): imported from RogueTech."
        /// </summary>
        public static void Mark(Dictionary<string, object> desc, Side side, string pack, string modelFrom, int? year = null)
        {
            string tell = Tell(side);
            foreach (var k in new[] { "Name", "UIName" })
            {
                string v = Json.Str(desc, k);
                if (!string.IsNullOrEmpty(v) && !v.EndsWith(tell)) desc[k] = v + tell;
            }
            string line = "Unofficial (BattleMechs, " + EraStamp(year, modelFrom) + "): imported from " + pack + ".";
            string details = Json.Str(desc, "Details") ?? "";
            if (!details.StartsWith("Unofficial (")) desc["Details"] = details.Length == 0 ? line : line + "\n\n" + details;
        }

        /// <summary>BattleTech's timeline eras (Sarna, the official era names): the first year of each.</summary>
        static readonly (int From, string Name)[] TimelineEras =
        {
            (2005, "Age of War"), (2571, "Star League"), (2781, "Early Succession Wars"), (2901, "Late Succession Wars"),
            (3050, "Clan Invasion"), (3062, "Civil War"), (3068, "Jihad"), (3081, "Early Republic"), (3101, "Late Republic"),
            (3131, "Dark Age"), (3151, "ilClan"),
        };

        /// <summary>The BattleTech era a year falls in: 2572 -> "Star League", 3055 -> "Clan Invasion", 3139 -> "Dark Age".</summary>
        public static string TimelineEra(int year)
        {
            string name = TimelineEras[0].Name;
            foreach (var e in TimelineEras) if (year >= e.From) name = e.Name;
            return name;
        }

        /// <summary>
        /// A best guess at when a Mech with no known year was first built, from the era of the model collection it uses
        /// (a Star League model: ~2750); a collection with no era of its own: ~3070 (owner, 2026-12-11).
        /// </summary>
        public static int GuessYear(string modelFrom)
        {
            switch (Era(modelFrom))
            {
                case "Base Game": case "3025": return 3025;
                case "Star League": return 2750;
                case "Golden Century": return 2950;
                case "Clan Invasion": return 3050;
                case "Modern Clan": return 3060;
                case "Civil War": return 3062;
                case "Dark Age": return 3135;
                default: return 3070;
            }
        }

        /// <summary>"Star League, 2572" for a known year; "Jihad, ~3070" for a guess (<see cref="GuessYear"/>).</summary>
        public static string EraStamp(int? year, string modelFrom)
        {
            if (year.HasValue) return TimelineEra(year.Value) + ", " + year.Value;
            int guess = GuessYear(modelFrom);
            return TimelineEra(guess) + ", ~" + guess;
        }

        public static string Tell(Side side) => side == Side.Clan ? " (Clan)" : " (IS)";

        /// <summary>
        /// The year a Mech was first built: its chassis' names (the chassis def's Name, and the one in its id) and its variant
        /// codes (from its id, the chassis' VariantName, and its UIName after the chassis name).
        /// </summary>
        public static int? YearOf(IntroYears years, string mechId, string chassisName, string variantName, string uiName)
        {
            if (years == null || years.Count == 0) return null;
            var names = new List<string> { chassisName };
            var variants = new List<string> { variantName };
            var m = System.Text.RegularExpressions.Regex.Match(mechId ?? "", "^mechdef_(.+?)_([A-Z0-9].*)$");
            if (m.Success) { names.Add(m.Groups[1].Value.Replace('_', ' ')); variants.Add(m.Groups[2].Value); }
            if (!string.IsNullOrEmpty(uiName) && !string.IsNullOrEmpty(chassisName) && uiName.StartsWith(chassisName + " ", StringComparison.OrdinalIgnoreCase))
                variants.Add(uiName.Substring(chassisName.Length + 1).Trim());
            return years.Year(names, variants);
        }

        /// <summary>
        /// Where a Mech's model comes from, as players say it: "game" is the base game; a Community Asset Bundle folder is
        /// named by its era or collection ("CAB-IS-CivilWar" -> "Civil War", "CAB-Clan-GoldenCentury" -> "Golden Century",
        /// "CAB-3025" -> "3025"). An unknown folder is spelled out from its name.
        /// </summary>
        public static string Era(string modelFrom)
        {
            if (string.IsNullOrEmpty(modelFrom) || modelFrom == "game") return "Base Game";
            switch (modelFrom)
            {
                case "CAB-IS Mech": return "Inner Sphere Collection";
                case "CAB-Clan Mech": return "Clan Collection";
                case "CAB-Clan-Modern": return "Modern Clan";
                case "CAB-IS-Customs": return "Custom Designs";
            }
            string n = modelFrom;
            foreach (string p in new[] { "CAB-IS-", "CAB-Clan-", "CAB-", "Community-Asset-Bundle-" })
                if (n.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { n = n.Substring(p.Length); break; }
            n = System.Text.RegularExpressions.Regex.Replace(n.Replace('-', ' ').Replace('_', ' '), "(?<=[a-z])(?=[A-Z])", " ").Trim();
            return n.Length == 0 ? modelFrom : n;
        }

        public static int EngineRating(string id)
        {
            if (string.IsNullOrEmpty(id) || id.IndexOf("engine", StringComparison.OrdinalIgnoreCase) < 0) return 0;
            var m = EngineCore.Match(id);
            if (!m.Success) return 0;
            string g = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            return int.TryParse(g, NumberStyles.Integer, CultureInfo.InvariantCulture, out int r) && r >= 10 && r <= 500 && r % 5 == 0 ? r : 0;
        }

        /// <summary>The ammo family a pack's ammo box feeds (matches <see cref="ItemChoice.AmmoFamily"/>), or null.</summary>
        public static string AmmoFamily(string ammoId)
        {
            string n = (ammoId ?? "").ToLowerInvariant();
            if (n.Contains("gauss")) return "GAUSS";
            if (n.Contains("flamer")) return "Flamer";
            if (n.Contains("mg") || n.Contains("machinegun")) return "MG";
            if (n.Contains("lrm") || n.Contains("atm") || n.Contains("mml")) return "LRM";
            if (n.Contains("srm") || n.Contains("streak") || n.Contains("mrm")) return "SRM";
            var m = Regex.Match(n, @"(?:ac|uac|lbx|lb|rac|lac|hvac)_?(\d+)");
            if (m.Success && int.TryParse(m.Groups[1].Value, out int cal))
            {
                int ac = new[] { 2, 5, 10, 20 }.OrderBy(s => Math.Abs(s - cal)).ThenByDescending(s => s).First();
                return "AC" + ac;
            }
            if (n.Contains("autocannon") || n.Contains("_ac")) return "AC";
            return null;
        }

        public static string WeightClass(double tonnage) => tonnage <= 35 ? "LIGHT" : tonnage <= 55 ? "MEDIUM" : tonnage <= 75 ? "HEAVY" : "ASSAULT";

        public static Side SideOf(IEnumerable<string> chassisTags, IEnumerable<string> mechTags, string id, BundleFolder bundle)
        {
            bool clan = chassisTags.Any(t => t.Equals("ClanMech", StringComparison.OrdinalIgnoreCase) || t.Equals("Clan", StringComparison.OrdinalIgnoreCase))
                        || mechTags.Any(t => t.Equals("unit_clan", StringComparison.OrdinalIgnoreCase) || t.Equals("ClanMech", StringComparison.OrdinalIgnoreCase))
                        || (id ?? "").IndexOf("_clan", StringComparison.OrdinalIgnoreCase) >= 0
                        || (bundle != null && bundle.Clan);
            return clan ? Side.Clan : Side.InnerSphere;
        }

        /// <summary>
        /// The MechDef's tags: only those the plain game's lances and stores know, plus the weight class, unit_mech, the side
        /// and the pack. A Mech its author blacklisted stays blacklisted (never spawned or sold).
        /// </summary>
        public static List<string> MechTags(List<string> source, HashSet<string> vanilla, string weight, Side side, string pack)
        {
            var tags = new List<string>();
            foreach (var t in source) if (vanilla.Contains(t) && !t.StartsWith("unit_light") && !t.StartsWith("unit_medium") && !t.StartsWith("unit_heavy") && !t.StartsWith("unit_assault")) tags.Add(t);
            tags.Add("unit_mech");
            tags.Add("unit_" + weight.ToLowerInvariant());
            bool black = source.Any(t => t.Equals("BLACKLISTED", StringComparison.OrdinalIgnoreCase));
            if (black) tags.Add("BLACKLISTED");
            else if (!tags.Contains("unit_release")) tags.Add("unit_release");
            tags.Add(side == Side.Clan ? "bucu_clan" : "bucu_innersphere");
            tags.Add("bucu_pack_" + Regex.Replace(pack ?? "pack", "[^A-Za-z0-9]+", "").ToLowerInvariant());
            return tags.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        }
    }
}

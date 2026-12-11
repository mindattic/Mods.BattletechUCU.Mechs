using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>What a pack's item becomes in the plain game.</summary>
    public sealed class ItemChoice
    {
        /// <summary>The plain game's item id, or null when the item is left out.</summary>
        public string Id;
        /// <summary>Weapon, AmmunitionBox, HeatSink or JumpJet (the MechDef's ComponentDefType).</summary>
        public string Type;
        /// <summary>For a weapon: its ammo family ("AC10", "LRM", "SRM", "MG", "GAUSS", ...), or null for energy weapons.</summary>
        public string AmmoFamily;
        /// <summary>Why it was left out (null when it maps).</summary>
        public string Dropped;

        public static ItemChoice Drop(string why) => new ItemChoice { Dropped = why };
        public static ItemChoice Of(string id, string type, string ammo = null) => new ItemChoice { Id = id, Type = type, AmmoFamily = ammo };
    }

    /// <summary>
    /// The standard: every pack item maps to the closest plain-game item of the same family and size, so any Mech from any
    /// pack runs on the plain game (and on UCU co-op) with nothing else installed. Engines, gyros, cockpits, armor and
    /// structure types, quirks and other MechEngineer parts are part of the chassis in the plain game, so they're left out.
    /// Pure: works on ids and a few def fields, no game types.
    /// </summary>
    public static class ItemMap
    {
        public const string MG = "Weapon_MachineGun_MachineGun_0-STOCK";
        public const string Flamer = "Weapon_Flamer_Flamer_0-STOCK";
        public const string Gauss = "Weapon_Gauss_Gauss_0-STOCK";
        public const string HeatSink = "Gear_HeatSink_Generic_Standard";
        public const string DoubleHeatSink = "Gear_HeatSink_Generic_Double";

        static string Ac(int n) => "Weapon_Autocannon_AC" + n + "_0-STOCK";
        static string Lrm(int n) => "Weapon_LRM_LRM" + n + "_0-STOCK";
        static string Srm(int n) => "Weapon_SRM_SRM" + n + "_0-STOCK";

        /// <summary>The plain game's ammo box for an ammo family.</summary>
        public static string AmmoBox(string family)
        {
            switch (family)
            {
                case "AC2": case "AC5": case "AC10": case "AC20": return "Ammo_AmmunitionBox_Generic_" + family;
                case "LRM": return "Ammo_AmmunitionBox_Generic_LRM";
                case "SRM": return "Ammo_AmmunitionBox_Generic_SRM";
                case "MG": return "Ammo_AmmunitionBox_Generic_MG";
                case "GAUSS": return "Ammo_AmmunitionBox_Generic_GAUSS";
                case "Flamer": return "Ammo_AmmunitionBox_Generic_Flamer";
                default: return null;
            }
        }

        static readonly Regex Number = new Regex(@"(\d+)");

        static int Closest(int n, params int[] sizes) => sizes.OrderBy(s => Math.Abs(s - n)).ThenByDescending(s => s).First();

        /// <summary>
        /// Maps one item. <paramref name="id"/> is the pack's ComponentDefID, <paramref name="type"/> its ComponentDefType;
        /// <paramref name="subType"/> and <paramref name="category"/> are the pack's WeaponSubType and Category when its
        /// WeaponDef was found (they help, the id alone usually suffices). <paramref name="vanilla"/> says whether an id is
        /// already a plain-game item, which is kept as it is.
        /// </summary>
        public static ItemChoice Map(string id, string type, string subType, string category, Func<string, bool> vanilla)
        {
            if (string.IsNullOrEmpty(id)) return ItemChoice.Drop("no id");
            if (vanilla != null && vanilla(id)) return ItemChoice.Of(id, VanillaType(id, type), AmmoOfVanilla(id));
            string t = (type ?? "").Trim();
            string n = id.ToLowerInvariant();
            if (t.Equals("Weapon", StringComparison.OrdinalIgnoreCase) || n.StartsWith("weapon_")) return Weapon(id, n, subType, category);
            if (t.Equals("AmmunitionBox", StringComparison.OrdinalIgnoreCase) || n.StartsWith("ammo")) return ItemChoice.Drop("ammo is rebuilt from the weapons");
            if (n.Contains("jumpjet") || n.Contains("jump_jet") || t.Equals("JumpJet", StringComparison.OrdinalIgnoreCase)) return ItemChoice.Of("Gear_JumpJet_Generic_Standard", "JumpJet");
            if (t.Equals("HeatSink", StringComparison.OrdinalIgnoreCase) || n.Contains("heatsink") || n.Contains("heat_sink"))
            {
                if (n.Contains("engine") || n.Contains("kit") || n.Contains("cooling")) return ItemChoice.Drop("engine heat sinks are built into the plain game's engine");
                return ItemChoice.Of(n.Contains("double") || n.Contains("dhs") || n.Contains("laser") ? DoubleHeatSink : HeatSink, "HeatSink");
            }
            return ItemChoice.Drop("no plain-game counterpart (" + (t.Length > 0 ? t : "item") + ")");
        }

        static string VanillaType(string id, string type)
        {
            if (!string.IsNullOrEmpty(type)) return type;
            string n = id.ToLowerInvariant();
            if (n.StartsWith("weapon_")) return "Weapon";
            if (n.StartsWith("ammo")) return "AmmunitionBox";
            if (n.Contains("jumpjet")) return "JumpJet";
            if (n.Contains("heatsink")) return "HeatSink";
            return "Upgrade";
        }

        static string AmmoOfVanilla(string id)
        {
            string n = id.ToLowerInvariant();
            if (!n.StartsWith("weapon_")) return null;
            if (n.Contains("autocannon_ac20")) return "AC20";
            if (n.Contains("autocannon_ac10")) return "AC10";
            if (n.Contains("autocannon_ac5")) return "AC5";
            if (n.Contains("autocannon_ac2")) return "AC2";
            if (n.Contains("lrm")) return "LRM";
            if (n.Contains("srm")) return "SRM";
            if (n.Contains("machinegun")) return "MG";
            if (n.Contains("gauss")) return "GAUSS";
            if (n.Contains("flamer")) return "Flamer";
            return null;
        }

        static ItemChoice Weapon(string id, string n, string subType, string category)
        {
            string s = (subType ?? "").ToLowerInvariant();
            string key = n + " " + s;
            int size = 0;
            var m = Number.Matches(n.Replace("_0-stock", "")).Cast<Match>().Select(x => int.Parse(x.Groups[1].Value)).Where(x => x > 1 && x <= 40).ToList();
            if (m.Count > 0) size = m[0];

            bool Has(params string[] words) => words.Any(w => key.Contains(w));

            // Not weapons the plain game has, and nothing close: support gear.
            if (Has("ams", "antimissile", "anti-missile", "laser_ams", "_tag", "tag_", "narc", "c3", "ecm", "probe", "artemis", "apollo", "artillery", "arrowiv", "arrow_iv", "longtom", "long_tom", "sniper_art", "thumper", "melee", "hatchet", "sword", "claw", "mace", "talon", "_bomb", "mine", "vibro", "retractable", "lance_", "spike", "chainsaw"))
                return ItemChoice.Drop("support or melee gear with no plain-game counterpart");

            if (Has("flamer", "plasma")) return ItemChoice.Of(Flamer, "Weapon", "Flamer");
            if (Has("machinegun", "machine_gun", "_mg", "mg_", "gatling")) return ItemChoice.Of(MG, "Weapon", "MG");
            if (Has("gauss", "magshot", "_hag"))return ItemChoice.Of(Gauss, "Weapon", "GAUSS");

            if (Has("ppc"))
                return ItemChoice.Of(Has("_er", "ppcer", "erppc") && !Has("heavy", "snub") ? "Weapon_PPC_PPCER_0-STOCK" : "Weapon_PPC_PPC_0-STOCK", "Weapon");

            if (Has("laser"))
            {
                string sz = Has("small", "micro", "_sml", "_sm_") ? "Small" : Has("large", "_lrg", "heavy_large") ? "Large" : "Medium";
                // "laser_" and "laser " end in "er": look for ER with the word laser taken out.
                string bare = key.Replace("laserer", "_er").Replace("erlaser", "er_").Replace("laser", "#");
                bool er = new[] { "_er", "er_", "er ", "extended" }.Any(w => bare.Contains(w));
                string kind = Has("pulse") ? "Pulse" : er ? "ER" : "";
                string vanillaKind = kind == "Pulse" ? sz + "LaserPulse" : kind == "ER" ? sz + "LaserER" : sz + "Laser";
                return ItemChoice.Of("Weapon_Laser_" + vanillaKind + "_0-STOCK", "Weapon");
            }

            if (Has("lrm", "atm", "mml", "thunderbolt", "_elrm", "nlrm", "longrange"))
            {
                int tubes = size > 0 ? size : 10;
                if (Has("thunderbolt")) tubes = 20;
                return ItemChoice.Of(Lrm(Closest(tubes, 5, 10, 15, 20)), "Weapon", "LRM");
            }
            if (Has("srm", "streak", "mrm", "rocket", "rl_", "_rl", "torpedo"))
            {
                int tubes = size > 0 ? size : 4;
                if (Has("mrm") && size >= 10) return ItemChoice.Of(Srm(6), "Weapon", "SRM");
                return ItemChoice.Of(Srm(Closest(tubes, 2, 4, 6)), "Weapon", "SRM");
            }

            if (Has("autocannon", "_ac", "ac_", "uac", "lbx", "lb_", "rac", "lac", "hvac", "rifle", "cannon"))
            {
                int cal = size > 0 ? size : 5;
                int ac = Closest(cal, 2, 5, 10, 20);
                return ItemChoice.Of(Ac(ac), "Weapon", "AC" + ac);
            }

            // Last resort: the pack's own category.
            switch ((category ?? "").ToLowerInvariant())
            {
                case "energy": return ItemChoice.Of("Weapon_Laser_MediumLaser_0-STOCK", "Weapon");
                case "missile": return ItemChoice.Of(Srm(4), "Weapon", "SRM");
                case "ballistic": return ItemChoice.Of(Ac(5), "Weapon", "AC5");
                case "antipersonnel": case "support": return ItemChoice.Of("Weapon_Laser_SmallLaser_0-STOCK", "Weapon");
            }
            return ItemChoice.Drop("unknown weapon");
        }

        /// <summary>The hardpoint a plain-game weapon needs.</summary>
        public static string MountOf(string vanillaWeaponId)
        {
            string n = (vanillaWeaponId ?? "").ToLowerInvariant();
            if (n.Contains("smalllaser") || n.Contains("machinegun") || n.Contains("flamer")) return "AntiPersonnel";
            if (n.Contains("laser") || n.Contains("ppc")) return "Energy";
            if (n.Contains("lrm") || n.Contains("srm")) return "Missile";
            return "Ballistic";
        }
    }
}

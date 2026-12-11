using System.Collections.Generic;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    public class ConverterRuleTests
    {
        [TestCase("Gear_EngineCore_375", 375)]
        [TestCase("Gear_Engine_300", 300)]
        [TestCase("Gear_Engine_XL_Clan", 0)]
        [TestCase("Weapon_PPC_ER_Clan", 0)]
        public void TheEngineRatingSetsTheSpeed(string id, int rating)
        {
            Assert.That(MechConverter.EngineRating(id), Is.EqualTo(rating));
        }

        [TestCase("Ammo_AmmunitionBox_SRM_Streak_Clan", "SRM")]
        [TestCase("Ammo_AmmunitionBox_UAC20_Clan", "AC20")]
        [TestCase("Ammo_AmmunitionBox_LB10X", "AC10")]
        [TestCase("Ammo_AmmunitionBox_ATM", "LRM")]
        [TestCase("Ammo_AmmunitionBox_Gauss_Light", "GAUSS")]
        public void AmmoFeedsTheFamilyItsWeaponsMapTo(string id, string family)
        {
            Assert.That(MechConverter.AmmoFamily(id), Is.EqualTo(family));
        }

        [Test]
        public void ClanIsToldByTagsIdOrBundle()
        {
            Assert.That(MechConverter.SideOf(new[] { "ClanMech" }, new string[0], "x", null), Is.EqualTo(Side.Clan));
            Assert.That(MechConverter.SideOf(new string[0], new[] { "unit_clan" }, "x", null), Is.EqualTo(Side.Clan));
            Assert.That(MechConverter.SideOf(new string[0], new string[0], "mechdef_x_clan", null), Is.EqualTo(Side.Clan));
            Assert.That(MechConverter.SideOf(new[] { "SLDFMech" }, new[] { "unit_release" }, "mechdef_griffin_GRF-2N", null), Is.EqualTo(Side.InnerSphere));
        }

        [Test]
        public void TagsAreOnlyWhatThePlainGameKnowsPlusSideAndPack()
        {
            var vanilla = new HashSet<string> { "unit_release", "unit_lance_vanguard", "unit_role_sniper" };
            var tags = MechConverter.MechTags(new List<string> { "unit_release", "unit_lance_vanguard", "clanwolf", "unit_heavy", "ai_heat_normal" }, vanilla, "HEAVY", Side.Clan, "Rogue Tech");
            Assert.That(tags, Is.EquivalentTo(new[] { "unit_release", "unit_lance_vanguard", "unit_mech", "unit_heavy", "bucu_clan", "bucu_pack_roguetech" }));
        }

        [Test]
        public void ABlacklistedMechStaysOutOfLancesAndStores()
        {
            var tags = MechConverter.MechTags(new List<string> { "BLACKLISTED" }, new HashSet<string>(), "LIGHT", Side.InnerSphere, "p");
            Assert.That(tags, Does.Contain("BLACKLISTED"));
            Assert.That(tags, Does.Not.Contain("unit_release"));
        }

        static Dictionary<string, List<HashSet<string>>> Wasp() => ModelMounts.Read(Json.Parse(@"{""HardpointData"":[
            {""location"":""leftleg"",""weapons"":[[""chrprfweap_wasp_leftleg_laser_eh1"",""chrprfweap_wasp_leftleg_missile2_mh1""]]},
            {""location"":""lefttorso"",""weapons"":[[""chrprfweap_wasp_lefttorso_mg_bh1"",""chrprfweap_wasp_lefttorso_missile10_mh1""],[""chrprfweap_wasp_lefttorso_laser_eh2""]]},
            {""location"":""leftarm"",""weapons"":[]}]}"));

        [Test]
        public void AModelsMountsAreReadPerLocation()
        {
            var m = Wasp();
            Assert.That(m["LeftTorso"].Count, Is.EqualTo(2));
            Assert.That(m["LeftTorso"][0], Is.EquivalentTo(new[] { "Ballistic", "Missile", "AntiPersonnel" }));
            Assert.That(m.ContainsKey("LeftArm") ? m["LeftArm"].Count : 0, Is.EqualTo(0));
        }

        [Test]
        public void AWeaponTheModelCantShowMovesOrIsLeftOut()
        {
            var fit = ModelMounts.Fit(new List<KeyValuePair<string, string>>
            {
                new KeyValuePair<string, string>("LeftArm", "AntiPersonnel"), // no models in the arm: the torso's laser mount
                new KeyValuePair<string, string>("LeftTorso", "Energy"),      // no energy mount left in the torso: the leg
                new KeyValuePair<string, string>("LeftTorso", "Missile"),     // the torso's other mount
                new KeyValuePair<string, string>("LeftTorso", "Energy"),      // nowhere left
            }, Wasp());
            Assert.That(fit[0].Location, Is.EqualTo("LeftTorso"));
            Assert.That(fit[1].Location, Is.EqualTo("LeftLeg"));
            Assert.That(fit[2].Location, Is.EqualTo("LeftTorso"));
            Assert.That(fit[3].Location, Is.Null);
        }

        [Test]
        public void EveryImportedMechSaysItIsOne()
        {
            var d = new Dictionary<string, object> { ["Name"] = "Timber Wolf", ["UIName"] = "Timber Wolf TW-A", ["Details"] = "Mad Cat." };
            MechConverter.Mark(d, Side.Clan, "RogueTech", "CAB-Clan-GoldenCentury");
            MechConverter.Mark(d, Side.Clan, "RogueTech", "CAB-Clan-GoldenCentury");
            Assert.That(d["Name"], Is.EqualTo("Timber Wolf (Clan)"));
            Assert.That(d["UIName"], Is.EqualTo("Timber Wolf TW-A (Clan)"));
            Assert.That(d["Details"], Is.EqualTo("Unofficial (BattleMechs, Late Succession Wars, ~2950): imported from RogueTech.\n\nMad Cat."));
            var i = new Dictionary<string, object> { ["UIName"] = "Griffin GRF-2N" };
            MechConverter.Mark(i, Side.InnerSphere, "JK_Variants", "game");
            Assert.That(i["UIName"], Is.EqualTo("Griffin GRF-2N (IS)"));
            Assert.That(i["Details"], Is.EqualTo("Unofficial (BattleMechs, Late Succession Wars, ~3025): imported from JK_Variants."));
        }

        [TestCase(2572, "Star League")]
        [TestCase(3055, "Clan Invasion")]
        [TestCase(3139, "Dark Age")]
        [TestCase(3070, "Jihad")]
        [TestCase(2780, "Star League")]
        [TestCase(2781, "Early Succession Wars")]
        [TestCase(3049, "Late Succession Wars")]
        [TestCase(3062, "Civil War")]
        [TestCase(3151, "ilClan")]
        [TestCase(2400, "Age of War")]
        public void AYearIsInItsBattleTechEra(int year, string era)
        {
            Assert.That(MechConverter.TimelineEra(year), Is.EqualTo(era));
        }

        [TestCase(2572, "CAB-IS-DarkAge", "Star League, 2572")]
        [TestCase(null, "CAB-IS-StarLeague", "Star League, ~2750")]
        [TestCase(null, "CAB-IS-DarkAge", "Dark Age, ~3135")]
        [TestCase(null, "CAB-IS Mech", "Jihad, ~3070")]
        [TestCase(null, "CAB-IS-Customs", "Jihad, ~3070")]
        public void AnUnknownYearIsAMarkedGuessFromTheModelsEra(int? year, string folder, string stamp)
        {
            Assert.That(MechConverter.EraStamp(year, folder), Is.EqualTo(stamp));
        }

        [TestCase("CAB-IS-CivilWar", "Civil War")]
        [TestCase("CAB-Clan-GoldenCentury", "Golden Century")]
        [TestCase("CAB-IS-StarLeague", "Star League")]
        [TestCase("CAB-IS-ClanInvasion", "Clan Invasion")]
        [TestCase("CAB-IS-DarkAge", "Dark Age")]
        [TestCase("CAB-3025", "3025")]
        [TestCase("CAB-IS Mech", "Inner Sphere Collection")]
        [TestCase("CAB-Clan-Modern", "Modern Clan")]
        [TestCase("game", "Base Game")]
        public void AModelsEraIsNamedAsPlayersSayIt(string folder, string era)
        {
            Assert.That(MechConverter.Era(folder), Is.EqualTo(era));
        }

        [TestCase(20, "LIGHT")]
        [TestCase(35, "LIGHT")]
        [TestCase(40, "MEDIUM")]
        [TestCase(75, "HEAVY")]
        [TestCase(80, "ASSAULT")]
        public void WeightClassByTonnage(double t, string w)
        {
            Assert.That(MechConverter.WeightClass(t), Is.EqualTo(w));
        }

        [TestCase(new[] { "Squad" }, "squad")]
        [TestCase(new[] { "MechSquad", "x" }, "squad")]
        [TestCase(new[] { "QuadMech" }, "quad")]
        [TestCase(new[] { "fake_vehicle_chassis" }, "vehicle")]
        [TestCase(new[] { "BattleArmor" }, "battle armor")]
        [TestCase(new[] { "SLDFMech", "OmniMech" }, null)]
        public void OnlyTwoLeggedMechsAreImported(string[] tags, string special)
        {
            Assert.That(Importer.SpecialUnit(tags), Is.EqualTo(special));
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    public class JsonTests
    {
        [Test]
        public void ReadsGameDataAsLenientlyAsTheGame()
        {
            var j = Json.Parse("﻿{ // a comment\n \"a\": [1, 2, ], /* more */ \"b\": { \"c\": \"x\\ny\", }, }");
            Assert.That(Json.Arr(j, "a").Count, Is.EqualTo(2));
            Assert.That(Json.Str(Json.Obj(j, "b"), "c"), Is.EqualTo("x\ny"));
        }

        [Test]
        public void WritesWhatItReads()
        {
            var j = Json.Parse("{\"Id\":\"mechdef_x\",\"Cost\":1000,\"Ratio\":0.5,\"On\":true,\"None\":null,\"Tags\":{\"items\":[\"a\",\"b\"]}}");
            var again = Json.Parse(Json.Write(j));
            Assert.That(Json.Write(again), Is.EqualTo(Json.Write(j)));
            Assert.That(Json.Write(j), Does.Contain("\"Cost\": 1000,"));
            Assert.That(Json.Tags(again, "Tags"), Is.EqualTo(new[] { "a", "b" }));
        }

        [Test]
        public void BadJsonIsAnErrorNotACrash()
        {
            Assert.That(Json.TryParse("{\"a\": ", out string err), Is.Null);
            Assert.That(err, Does.Contain("line 1"));
        }
    }

    public class ItemMapTests
    {
        static readonly HashSet<string> Vanilla = new HashSet<string> { "Weapon_Laser_MediumLaser_0-STOCK", "Gear_HeatSink_Generic_Standard" };

        static ItemChoice Map(string id, string type = "Weapon") => ItemMap.Map(id, type, null, null, Vanilla.Contains);

        [TestCase("Weapon_PPC_ER_Clan", "Weapon_PPC_PPCER_0-STOCK")]
        [TestCase("Weapon_PPC_Heavy", "Weapon_PPC_PPC_0-STOCK")]
        [TestCase("Weapon_Laser_Pulse_Medium_Clan", "Weapon_Laser_MediumLaserPulse_0-STOCK")]
        [TestCase("Weapon_Laser_ER_Small_Clan", "Weapon_Laser_SmallLaserER_0-STOCK")]
        [TestCase("Weapon_Laser_Large_Heavy_Clan", "Weapon_Laser_LargeLaser_0-STOCK")]
        [TestCase("Weapon_SRM_6_Streak_Clan", "Weapon_SRM_SRM6_0-STOCK")]
        [TestCase("Weapon_LRM_15_Clan", "Weapon_LRM_LRM15_0-STOCK")]
        [TestCase("Weapon_ATM_9_Clan", "Weapon_LRM_LRM10_0-STOCK")]
        [TestCase("Weapon_Autocannon_UAC20_Clan", "Weapon_Autocannon_AC20_0-STOCK")]
        [TestCase("Weapon_Autocannon_LB10X_0-STOCK", "Weapon_Autocannon_AC10_0-STOCK")]
        [TestCase("Weapon_Gauss_Light", "Weapon_Gauss_Gauss_0-STOCK")]
        [TestCase("Weapon_MachineGun_Heavy_Clan", "Weapon_MachineGun_MachineGun_0-STOCK")]
        [TestCase("Weapon_Flamer_ER", "Weapon_Flamer_Flamer_0-STOCK")]
        public void EveryPackWeaponBecomesTheClosestPlainGameWeapon(string pack, string plain)
        {
            Assert.That(Map(pack).Id, Is.EqualTo(plain));
        }

        [Test]
        public void PlainGameItemsStayAsTheyAre()
        {
            Assert.That(Map("Weapon_Laser_MediumLaser_0-STOCK").Id, Is.EqualTo("Weapon_Laser_MediumLaser_0-STOCK"));
        }

        [TestCase("Gear_Engine_XL_Clan", "Upgrade")]
        [TestCase("Gear_Gyro_Omnimech", "Upgrade")]
        [TestCase("Gear_EngineCooling_Heatsinks_5", "HeatSink")]
        [TestCase("Weapon_AMS_Clan", "Weapon")]
        [TestCase("Weapon_TAG_Clan", "Weapon")]
        [TestCase("Ammo_AmmunitionBox_SRM_Streak_Clan", "AmmunitionBox")]
        public void PartsThePlainGameBuildsInAreLeftOut(string id, string type)
        {
            var c = Map(id, type);
            Assert.That(c.Id, Is.Null);
            Assert.That(c.Dropped, Is.Not.Null);
        }

        [Test]
        public void DoubleHeatSinksStayDouble()
        {
            Assert.That(Map("Gear_HeatSink_Double_Clan", "HeatSink").Id, Is.EqualTo(ItemMap.DoubleHeatSink));
        }

        [TestCase("Weapon_Laser_SmallLaser_0-STOCK", "AntiPersonnel")]
        [TestCase("Weapon_PPC_PPCER_0-STOCK", "Energy")]
        [TestCase("Weapon_LRM_LRM20_0-STOCK", "Missile")]
        [TestCase("Weapon_Gauss_Gauss_0-STOCK", "Ballistic")]
        public void EachWeaponNeedsItsMount(string id, string mount)
        {
            Assert.That(ItemMap.MountOf(id), Is.EqualTo(mount));
        }
    }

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
            MechConverter.Mark(d, Side.Clan, "RogueTech");
            MechConverter.Mark(d, Side.Clan, "RogueTech");
            Assert.That(d["Name"], Is.EqualTo("Timber Wolf (Clan)"));
            Assert.That(d["UIName"], Is.EqualTo("Timber Wolf TW-A (Clan)"));
            Assert.That(d["Details"], Is.EqualTo("Unofficial (ClanMechs): imported from RogueTech.\n\nMad Cat."));
            var i = new Dictionary<string, object> { ["UIName"] = "Griffin GRF-2N" };
            MechConverter.Mark(i, Side.InnerSphere, "JK_Variants");
            Assert.That(i["UIName"], Is.EqualTo("Griffin GRF-2N (IS)"));
            Assert.That(i["Details"], Is.EqualTo("Unofficial (ISMechs): imported from JK_Variants."));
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

    public class CreditsTests
    {
        [Test]
        public void NewsCreditsEveryPackAndItsAuthors()
        {
            var j = Json.Parse("{\"Mechs\": 12, \"Packs\": [{\"Pack\": \"RogueTech\", \"Mechs\": 10, \"Authors\": [\"RT Crew\"]}, {\"Pack\": \"JK_Variants\", \"Mechs\": 2, \"Authors\": [\"Justin Kase\"]}], \"Bundles\": [\"CAB-Clan Mech\"]}");
            string t = Credits.NewsText(j, "Clan");
            Assert.That(t, Does.StartWith("12 Clan Mechs"));
            Assert.That(t, Does.Contain("RogueTech: 10 Mechs, by RT Crew"));
            Assert.That(t, Does.Contain("JK_Variants: 2 Mechs, by Justin Kase"));
            Assert.That(t, Does.Contain("Community Asset Bundle (CAB-Clan Mech)"));
            Assert.That(t, Does.Not.Contain("'Mech"));
        }

        [Test]
        public void NothingImportedSaysHowToImport()
        {
            Assert.That(Credits.NewsText(null, "Inner Sphere"), Does.Contain("Run MechImport"));
        }
    }
}

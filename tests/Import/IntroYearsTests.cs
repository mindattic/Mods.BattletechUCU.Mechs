using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    /// <summary>Each Mech's first year, from MegaMek's unit files (MAT-T646).</summary>
    public class IntroYearsTests
    {
        static IntroYears Sample()
        {
            var y = new IntroYears();
            y.Add(new[] { "chassis:Atlas", "model:AS7-D", "era:2755" });
            y.Add(new[] { "chassis:Atlas", "model:AS7-K", "era:3050" });
            y.Add(new[] { "chassis:Timber Wolf", "clanname:Mad Cat", "model:Prime", "era:2945" });
            y.Add(new[] { "chassis:Marauder IIC", "model:10", "era:3085" });
            y.Add(new[] { "chassis:Marauder IIC", "model:", "era:2828" });
            return y;
        }

        [Test]
        public void AVariantGetsItsOwnYear()
        {
            Assert.That(Sample().Year(new[] { "Atlas" }, new[] { "AS7-K" }), Is.EqualTo(3050));
            Assert.That(MechConverter.YearOf(Sample(), "mechdef_atlas_AS7-D", "Atlas", "AS7-D", "Atlas AS7-D"), Is.EqualTo(2755));
        }

        [Test]
        public void ClanNamesChassisCodesAndHeroSuffixesStillMatch()
        {
            Assert.That(MechConverter.YearOf(Sample(), "mechdef_madcat_TBR-Prime", "Mad Cat", "TBR-Prime", "Mad Cat TBR-Prime"), Is.EqualTo(2945));
            Assert.That(MechConverter.YearOf(Sample(), "mechdef_marauder_iic_MAD-IIC-10_Hero", "Marauder IIC", "MAD-IIC-10", null), Is.EqualTo(3085));
        }

        [Test]
        public void AnUnknownVariantGetsItsChassisFirstYearAndAnUnknownChassisNone()
        {
            Assert.That(Sample().Year(new[] { "Atlas" }, new[] { "AS7-ZZZ" }), Is.EqualTo(2755));
            Assert.That(Sample().Year(new[] { "Flea" }, new[] { "FLE-4" }), Is.Null);
            Assert.That(MechConverter.YearOf(new IntroYears(), "mechdef_atlas_AS7-D", "Atlas", "AS7-D", null), Is.Null, "no MegaMek data: no year");
        }

        [Test]
        public void TheYearIsInTheDescription()
        {
            var d = new System.Collections.Generic.Dictionary<string, object> { ["UIName"] = "Atlas AS7-K" };
            MechConverter.Mark(d, Side.InnerSphere, "RogueTech", "CAB-IS-ClanInvasion", 3050);
            Assert.That(d["Details"], Is.EqualTo("Unofficial (BattleMechs, Clan Invasion, 3050): imported from RogueTech."));
        }
    }
}

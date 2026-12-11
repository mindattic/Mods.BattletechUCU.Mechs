using System.Collections.Generic;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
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
}

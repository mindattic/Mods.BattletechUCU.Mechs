using System.Collections.Generic;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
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

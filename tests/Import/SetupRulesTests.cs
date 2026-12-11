using System.Collections.Generic;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    /// <summary>BattleMechs' in-game setup: download, unpack, import, restart (MAT-T640, MAT-T641).</summary>
    public class SetupRulesTests
    {
        static SourcePin P(string name, long bytes, string kind = "models") => new SourcePin { Name = name, Repo = "o/" + name, Commit = new string('a', 40), Kind = kind, Bytes = bytes };

        [Test]
        public void ItIsOfferedOnlyWithoutMechsAndWithPins()
        {
            Assert.That(SetupRules.Offer(0, 13), Is.True);
            Assert.That(SetupRules.Offer(5985, 13), Is.False);
            Assert.That(SetupRules.Offer(0, 0), Is.False);
        }

        [TestCase("RogueTech-9f6d237/mod.json", "mod.json")]
        [TestCase("CAB-3025-abc/CAB-3025/assetbundles/x", "CAB-3025\\assetbundles\\x")]
        [TestCase("RogueTech-9f6d237/", null)]
        [TestCase("RogueTech-9f6d237/../evil.dll", null)]
        [TestCase("RogueTech-9f6d237/a/../../evil.dll", null)]
        [TestCase("RogueTech-9f6d237/C:/Windows/x", null)]
        [TestCase("loose.txt", null)]
        public void AnArchiveEntryStaysInsideItsFolder(string entry, string expected) =>
            Assert.That(SetupRules.EntryPath(entry), Is.EqualTo(expected));

        [Test]
        public void SpaceCountsWhatIsLeftAndTheBiggestArchive()
        {
            var pins = new List<SourcePin> { P("A", 100), P("B", 1000), P("C", 400) };
            Assert.That(SetupRules.Remaining(pins, new HashSet<string> { "B" }), Is.EqualTo(500));
            Assert.That(SetupRules.SpaceNeeded(pins, new HashSet<string> { "B" }), Is.EqualTo(500 + 400 + 25));
            Assert.That(SetupRules.SpaceNeeded(pins, new HashSet<string> { "A", "B", "C" }), Is.EqualTo(0));
        }

        [Test]
        public void RetriesWaitLongerUpToAMinute()
        {
            Assert.That(SetupRules.RetryDelay(1), Is.EqualTo(2));
            Assert.That(SetupRules.RetryDelay(3), Is.EqualTo(8));
            Assert.That(SetupRules.RetryDelay(20), Is.EqualTo(60));
        }

        [Test]
        public void TheTextsSayHowMuchAndHowLong()
        {
            var pins = new List<SourcePin> { P("RogueTech", 2L << 30, "pack"), P("CAB-3025", 22L << 30) };
            string offer = SetupRules.OfferText(pins, 1);
            Assert.That(offer, Does.Contain("1 Mech packs and 1 Mech model folders (about 24 GB)"));
            Assert.That(offer, Does.Contain("1 of 2 are downloaded already"));
            Assert.That(SetupRules.ProgressText(12L << 30, 24L << 30, 8.2 * (1 << 20)), Is.EqualTo("12 GB of 24 GB, 8.2 MB/s, about 25 minutes left"));
            Assert.That(SetupRules.ProgressText(0, 1L << 30, 0), Is.EqualTo("0 KB of 1.0 GB"));
        }

        [Test]
        public void TheRestartWaitsCleansAndStartsTheGame()
        {
            string cmd = SetupRules.RestartCommand(42, @"D:\Games\It's\BattleTech.exe", new[] { "-x" }, new[] { @"D:\db\MetadataDatabase.db" });
            Assert.That(cmd, Does.StartWith("Wait-Process -Id 42 "));
            Assert.That(cmd, Does.Contain(@"Remove-Item -LiteralPath 'D:\db\MetadataDatabase.db' -Force"));
            Assert.That(cmd, Does.Contain(@"Start-Process -FilePath 'D:\Games\It''s\BattleTech.exe' -WorkingDirectory 'D:\Games\It''s' -ArgumentList '-x'"));
        }
    }
}

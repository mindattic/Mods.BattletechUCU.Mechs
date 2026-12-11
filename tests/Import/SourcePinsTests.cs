using System.IO;
using System.Linq;
using Mods.BattletechUCU.Mechs.Import;
using NUnit.Framework;

namespace Mods.BattletechUCU.Mechs.Tests
{
    /// <summary>The import's exact source versions and its year table, for the in-game setup (MAT-T638).</summary>
    public class SourcePinsTests
    {
        [Test]
        public void AGitCloneIsReadWithoutGit()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pin-" + System.Guid.NewGuid().ToString("N"), "RogueTech");
            Directory.CreateDirectory(Path.Combine(dir, ".git", "refs", "heads"));
            File.WriteAllText(Path.Combine(dir, ".git", "HEAD"), "ref: refs/heads/master\n");
            File.WriteAllText(Path.Combine(dir, ".git", "refs", "heads", "master"), "9f6d23773bba2754f2b94402961cc307982e0f7a\n");
            File.WriteAllText(Path.Combine(dir, ".git", "config"), "[remote \"origin\"]\n\turl = https://github.com/BattletechModders/RogueTech.git\n");
            SourcePin p = SourcePins.Read(dir, "pack");
            Assert.That(p.Name, Is.EqualTo("RogueTech"));
            Assert.That(p.Repo, Is.EqualTo("BattletechModders/RogueTech"));
            Assert.That(p.Commit, Is.EqualTo("9f6d23773bba2754f2b94402961cc307982e0f7a"));
            Assert.That(SourcePins.ArchiveUrl(p), Is.EqualTo("https://codeload.github.com/BattletechModders/RogueTech/zip/9f6d23773bba2754f2b94402961cc307982e0f7a"));
            Directory.Delete(Path.GetDirectoryName(dir), true);
        }

        [Test]
        public void PinsSurviveTheirFileAndBadOnesAreDropped()
        {
            var pins = new[]
            {
                new SourcePin { Name = "CAB-3025", Repo = "BattletechModders/CAB-3025", Commit = new string('a', 40), Kind = "models" },
                new SourcePin { Name = "..\\evil", Repo = "x/y", Commit = new string('b', 40), Kind = "pack" },
                new SourcePin { Name = "Short", Repo = "x/y", Commit = "abc", Kind = "pack" },
            };
            var back = SourcePins.FromJson(SourcePins.ToJson(pins));
            Assert.That(back.Select(p => p.Name), Is.EqualTo(new[] { "CAB-3025" }));
            Assert.That(back[0].Kind, Is.EqualTo("models"));
        }

        [Test]
        public void TheYearTableAnswersLikeMegaMeksFiles()
        {
            var y = new IntroYears();
            y.Add(new[] { "chassis:Atlas", "model:AS7-D", "era:2755" });
            y.Add(new[] { "chassis:Atlas", "model:AS7-K", "era:3050" });
            string path = Path.GetTempFileName();
            y.Save(path);
            var t = IntroYears.LoadTable(path);
            File.Delete(path);
            Assert.That(t.Count, Is.EqualTo(2));
            Assert.That(t.Year(new[] { "Atlas" }, new[] { "AS7-K" }), Is.EqualTo(3050));
            Assert.That(t.Year(new[] { "Atlas" }, new[] { "AS7-X" }), Is.EqualTo(2755));
        }
    }
}

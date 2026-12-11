using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>
    /// The decisions of BattleMechs' in-game setup (owner, 2026-12-10: the first start offers to download the pinned
    /// packs and Mech model folders from GitHub, import them and restart), kept apart so they are tested without the game.
    /// </summary>
    public static class SetupRules
    {
        /// <summary>How many times a download is tried before the setup stops (it resumes where it left off).</summary>
        public const int Attempts = 6;

        /// <summary>Seconds to wait before try <paramref name="attempt"/> (2, 4, 8, ... up to 60).</summary>
        public static int RetryDelay(int attempt) => Math.Min(60, 1 << Math.Max(1, Math.Min(attempt, 6)));

        /// <summary>The setup is offered when no Mechs are imported yet and there are pinned sources to get them from.</summary>
        public static bool Offer(int importedMechs, int pins) => importedMechs == 0 && pins > 0;

        /// <summary>
        /// Where a GitHub archive entry goes, relative to the source's folder: the archive's top folder
        /// ("RogueTech-&lt;commit&gt;/") is dropped. Null for the top folder itself and for anything that would leave the
        /// folder ("..", a rooted path, a drive).
        /// </summary>
        public static string EntryPath(string entry)
        {
            if (string.IsNullOrEmpty(entry)) return null;
            string e = entry.Replace('\\', '/');
            int slash = e.IndexOf('/');
            if (slash < 0) return null;
            string rest = e.Substring(slash + 1);
            if (rest.Length == 0 || rest.StartsWith("/", StringComparison.Ordinal) || rest.Contains(":")) return null;
            string[] parts = rest.Split('/');
            if (parts.Any(p => p == ".." || p == ".")) return null;
            return string.Join("\\", parts);
        }

        /// <summary>Bytes still to download: the sources not done yet.</summary>
        public static long Remaining(IEnumerable<SourcePin> pins, ICollection<string> done) =>
            pins.Where(p => !done.Contains(p.Name)).Sum(p => Math.Max(0, p.Bytes));

        /// <summary>Free space the rest of the setup needs: what is left, plus room for the biggest archive while it is unpacked, plus 5%.</summary>
        public static long SpaceNeeded(IList<SourcePin> pins, ICollection<string> done)
        {
            var left = pins.Where(p => !done.Contains(p.Name)).ToList();
            if (left.Count == 0) return 0;
            long rest = left.Sum(p => Math.Max(0, p.Bytes));
            return rest + left.Max(p => Math.Max(0, p.Bytes)) + rest / 20;
        }

        /// <summary>"1.4 GB", "820 MB", "12 KB".</summary>
        public static string Size(long bytes)
        {
            var c = CultureInfo.InvariantCulture;
            if (bytes >= 1L << 30) return (bytes / (double)(1L << 30)).ToString(bytes >= 10L << 30 ? "0" : "0.0", c) + " GB";
            if (bytes >= 1L << 20) return (bytes / (double)(1L << 20)).ToString("0", c) + " MB";
            return Math.Max(0, bytes / 1024).ToString(c) + " KB";
        }

        /// <summary>The offer at the main menu.</summary>
        public static string OfferText(IList<SourcePin> pins, int alreadyDone)
        {
            int packs = pins.Count(p => p.Kind == "pack"), models = pins.Count(p => p.Kind == "models");
            return "BattleMechs has no Mechs yet. It can build them now, on this PC: it downloads " + packs + " Mech packs and " + models +
                   " Mech model folders (about " + Size(pins.Sum(p => Math.Max(0, p.Bytes))) + ") from their authors' pages on GitHub, " +
                   "converts the Mechs to the plain game and restarts the game." +
                   (alreadyDone > 0 ? "\n\n" + alreadyDone + " of " + pins.Count + " are downloaded already; it carries on from there." : "") +
                   "\n\nYou can keep using the menus meanwhile, and stop it at any time: it continues where it stopped next time." +
                   "\n\nEvery player in co-op needs the same Mechs, so friends run this setup too.";
        }

        /// <summary>The progress line under the bar: "12 GB of 24 GB, 8.2 MB/s, about 25 minutes left".</summary>
        public static string ProgressText(long done, long total, double bytesPerSecond)
        {
            var c = CultureInfo.InvariantCulture;
            string s = Size(done) + " of " + Size(total);
            if (bytesPerSecond > 1024)
            {
                s += ", " + (bytesPerSecond / (1 << 20)).ToString(bytesPerSecond >= 10 << 20 ? "0" : "0.0", c) + " MB/s";
                double secs = Math.Max(0, total - done) / bytesPerSecond;
                if (secs >= 1) s += ", about " + Left(secs) + " left";
            }
            return s;
        }

        static string Left(double secs) =>
            secs < 90 ? "a minute" : secs < 3600 ? Math.Round(secs / 60) + " minutes" : (secs / 3600).ToString("0.0", CultureInfo.InvariantCulture) + " hours";

        /// <summary>
        /// The command that restarts the game after it quits: waits for this game to close, removes ModTek's Mech database so
        /// the next start builds it with the new Mechs (it is open while the game runs), and starts the game again.
        /// </summary>
        public static string RestartCommand(int pid, string exe, IEnumerable<string> args, IEnumerable<string> remove)
        {
            string Q(string s) => "'" + (s ?? "").Replace("'", "''") + "'";
            string cmd = "Wait-Process -Id " + pid + " -ErrorAction SilentlyContinue; Start-Sleep -Seconds 2; ";
            var files = (remove ?? Enumerable.Empty<string>()).ToList();
            if (files.Count > 0) cmd += "Remove-Item -LiteralPath " + string.Join(",", files.Select(Q).ToArray()) + " -Force -ErrorAction SilentlyContinue; ";
            var a = (args ?? Enumerable.Empty<string>()).ToList();
            cmd += "Start-Process -FilePath " + Q(exe) + " -WorkingDirectory " + Q(System.IO.Path.GetDirectoryName(exe)) +
                   (a.Count > 0 ? " -ArgumentList " + string.Join(",", a.Select(Q).ToArray()) : "");
            return cmd;
        }
    }
}

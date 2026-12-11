using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>One downloaded source: a pack or a model folder repo, the GitHub repo it came from and the exact commit.</summary>
    public sealed class SourcePin
    {
        public string Name = "";    // the folder name in the downloads ("RogueTech", "Community-Asset-Bundle-IS-Mech")
        public string Repo = "";    // "owner/name" on GitHub
        public string Commit = "";  // 40 hex digits
        public string Kind = "";    // "pack" or "models"
        public long Bytes;          // its files' size, without .git: for progress and the free-space check
    }

    /// <summary>
    /// The exact versions an import used (owner, 2026-12-10: every player gets the same Mechs). Read from each download's
    /// .git folder (no git needed: HEAD, refs, packed-refs, config), written as data\sources.json into BattleMechs by
    /// MechImport --pin, and read by the in-game setup, which downloads those commits from GitHub.
    /// </summary>
    public static class SourcePins
    {
        static readonly Regex Sha = new Regex("^[0-9a-f]{40}$");
        static readonly Regex GitHubUrl = new Regex(@"github\.com[/:]([^/\s]+)/([^/\s]+?)(\.git)?/?$", RegexOptions.IgnoreCase);

        /// <summary>The pin of a git clone at <paramref name="dir"/>, or null when it isn't a GitHub clone.</summary>
        public static SourcePin Read(string dir, string kind)
        {
            try
            {
                string git = Path.Combine(dir, ".git");
                if (!Directory.Exists(git)) return null;
                string head = File.ReadAllText(Path.Combine(git, "HEAD")).Trim();
                string commit = head;
                if (head.StartsWith("ref:", StringComparison.Ordinal))
                {
                    string r = head.Substring(4).Trim();
                    string loose = Path.Combine(git, r.Replace('/', Path.DirectorySeparatorChar));
                    commit = File.Exists(loose) ? File.ReadAllText(loose).Trim() : null;
                    if (commit == null && File.Exists(Path.Combine(git, "packed-refs")))
                        commit = File.ReadLines(Path.Combine(git, "packed-refs")).Select(l => l.Split(' ')).Where(p => p.Length == 2 && p[1] == r).Select(p => p[0]).FirstOrDefault();
                }
                if (commit == null || !Sha.IsMatch(commit)) return null;
                string url = File.ReadLines(Path.Combine(git, "config")).Select(l => l.Trim()).Where(l => l.StartsWith("url", StringComparison.Ordinal)).Select(l => l.Substring(l.IndexOf('=') + 1).Trim()).FirstOrDefault();
                Match m = url == null ? Match.Empty : GitHubUrl.Match(url);
                if (!m.Success) return null;
                long bytes = new DirectoryInfo(dir).GetDirectories().Where(d => d.Name != ".git").SelectMany(d => d.GetFiles("*", SearchOption.AllDirectories))
                    .Concat(new DirectoryInfo(dir).GetFiles()).Sum(f => f.Length);
                return new SourcePin { Name = Path.GetFileName(dir.TrimEnd('\\', '/')), Repo = m.Groups[1].Value + "/" + m.Groups[2].Value, Commit = commit, Kind = kind, Bytes = bytes };
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        public static string ToJson(IEnumerable<SourcePin> pins) => Json.Write(new Dictionary<string, object>
        {
            ["Comment"] = "The exact GitHub commits BattleMechs' Mechs were imported from. The in-game setup downloads these, so every player gets the same Mechs.",
            ["Sources"] = pins.Select(p => (object)new Dictionary<string, object> { ["Name"] = p.Name, ["Repo"] = p.Repo, ["Commit"] = p.Commit, ["Kind"] = p.Kind, ["Bytes"] = (double)p.Bytes }).ToList(),
        });

        public static List<SourcePin> FromJson(string text)
        {
            var list = new List<SourcePin>();
            var j = Json.TryParse(text, out _);
            foreach (var s in Json.Arr(j, "Sources") ?? new List<object>())
            {
                var p = new SourcePin { Name = Json.Str(s, "Name") ?? "", Repo = Json.Str(s, "Repo") ?? "", Commit = Json.Str(s, "Commit") ?? "", Kind = Json.Str(s, "Kind") ?? "", Bytes = (long)Json.Num(s, "Bytes") };
                if (p.Name.Length > 0 && p.Repo.Contains("/") && Sha.IsMatch(p.Commit) && p.Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0) list.Add(p);
            }
            return list;
        }

        /// <summary>GitHub's archive of a pinned commit.</summary>
        public static string ArchiveUrl(SourcePin p) => "https://codeload.github.com/" + p.Repo + "/zip/" + p.Commit;
    }
}

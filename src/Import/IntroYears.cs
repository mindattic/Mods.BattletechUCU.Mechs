using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>
    /// When each Mech was first built (owner, 2026-12-10: "(2786)", "(3043)", "(3051)" in the description). The years come
    /// from MegaMek's open unit data (github.com/MegaMek/mm-data, data/mekfiles/meks: one .mtf per variant with "chassis:",
    /// "clanname:", "model:" and "era:", its introduction year), downloaded beside the packs like them and read at import
    /// time only: nothing of it is copied into the mod but the year. A variant MegaMek doesn't list gets its chassis' first
    /// year; a chassis it doesn't know gets none.
    /// </summary>
    public sealed class IntroYears
    {
        /// <summary>Where MegaMek's Mech files are, under the downloads folder.</summary>
        public static readonly string[] Folder = { "MegaMek-data", "data", "mekfiles", "meks" };

        readonly Dictionary<string, int> _variant = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, int> _chassis = new Dictionary<string, int>(StringComparer.Ordinal);
        readonly Dictionary<string, HashSet<int>> _model = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);

        /// <summary>How many variants have a year.</summary>
        public int Count => _variant.Count;

        static string Norm(string s) => s == null ? "" : Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

        /// <summary>Every .mtf under <paramref name="dir"/>; an empty index when the folder isn't there.</summary>
        public static IntroYears Load(string dir)
        {
            var y = new IntroYears();
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return y;
            foreach (string f in Directory.GetFiles(dir, "*.mtf", SearchOption.AllDirectories))
            {
                try { y.Add(File.ReadLines(f).TakeWhile(l => !l.StartsWith("mass:", StringComparison.OrdinalIgnoreCase))); }
                catch (IOException) { }
            }
            return y;
        }

        /// <summary>Adds one MegaMek unit file's header lines.</summary>
        public void Add(IEnumerable<string> lines)
        {
            string chassis = null, clan = null, model = null;
            int year = 0;
            foreach (string raw in lines)
            {
                string l = raw.Trim();
                int c = l.IndexOf(':');
                if (c <= 0) continue;
                string k = l.Substring(0, c).Trim().ToLowerInvariant(), v = l.Substring(c + 1).Trim();
                if (k == "chassis") chassis = v;
                else if (k == "clanname") clan = v;
                else if (k == "model") model = v;
                else if (k == "era") int.TryParse(v, out year);
            }
            if (string.IsNullOrEmpty(chassis) || year < 2000 || year > 3300) return;
            foreach (string name in new[] { chassis, clan })
            {
                if (string.IsNullOrEmpty(name)) continue;
                string n = Norm(name);
                _variant[n + "|" + Norm(model)] = year;
                _chassis[n] = _chassis.TryGetValue(n, out int y) ? Math.Min(y, year) : year;
            }
            string m = Norm(model);
            if (m.Length > 0)
            {
                if (!_model.TryGetValue(m, out var set)) _model[m] = set = new HashSet<int>();
                set.Add(year);
            }
        }

        /// <summary>
        /// The year a Mech was first built, or null. <paramref name="chassisNames"/> are its chassis' names ("Atlas", "Mad Cat"),
        /// <paramref name="variants"/> its variant codes ("AS7-D", "TBR-Prime", "MAD-IIC-10_Hero"). Tries each variant as
        /// written, without a "_suffix", and without its "XXX-" chassis code (or everything up to its last dash); then a variant code only one year has; then the
        /// chassis' first year.
        /// </summary>
        public int? Year(IEnumerable<string> chassisNames, IEnumerable<string> variants)
        {
            var names = chassisNames.Where(s => !string.IsNullOrEmpty(s)).Select(Norm).Where(s => s.Length > 0).Distinct().ToList();
            var forms = new List<string>();
            foreach (string v in variants.Where(s => !string.IsNullOrEmpty(s)))
            {
                forms.Add(v);
                int u = v.IndexOf('_');
                string head = u > 0 ? v.Substring(0, u) : v;
                forms.Add(head);
                int d = head.IndexOf('-');
                if (d > 0 && d < head.Length - 1) forms.Add(head.Substring(d + 1));
                int e = head.LastIndexOf('-');
                if (e > d && e < head.Length - 1) forms.Add(head.Substring(e + 1));
            }
            var keys = forms.Select(Norm).Where(s => s.Length > 0).Distinct().ToList();
            foreach (string n in names)
                foreach (string k in keys)
                    if (_variant.TryGetValue(n + "|" + k, out int y)) return y;
            foreach (string k in keys)
                if (k.Length >= 4 && _model.TryGetValue(k, out var set) && set.Count == 1) return set.First();
            foreach (string n in names)
                if (_chassis.TryGetValue(n, out int y)) return y;
            return null;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Threading;

namespace Mods.BattletechUCU.Mechs.Import
{
    /// <summary>
    /// BattleMechs' in-game setup, on a background thread: downloads each pinned source (data\sources.json) from GitHub
    /// as the archive of its exact commit (resuming a broken download, retrying with a growing wait), unpacks it whole and
    /// unchanged into the downloads folder, then runs the import (Importer.Run) with the pinned year table. The screen
    /// (Runtime\SetupScreen) shows <see cref="State"/>. Nothing here touches the game's objects.
    /// </summary>
    public sealed class Setup
    {
        public sealed class Snapshot
        {
            public string Step = "";       // what it is doing, one line
            public long Done, Total;       // bytes downloaded of all
            public double Speed;           // bytes a second
            public bool Running, Finished, Failed, Stopped;
            public string Error = "";
            public int Mechs;              // imported, when finished
        }

        readonly object _gate = new object();
        readonly Snapshot _s = new Snapshot();
        volatile bool _stop;
        Thread _thread;

        public string ModDir, GameDir, DownloadsDir;
        public List<SourcePin> Pins = new List<SourcePin>();
        /// <summary>Only write the report (a test of the setup that changes nothing in the game).</summary>
        public bool DryRun;
        public Action<string> Log = _ => { };

        public Snapshot State
        {
            get { lock (_gate) return new Snapshot { Step = _s.Step, Done = _s.Done, Total = _s.Total, Speed = _s.Speed, Running = _s.Running, Finished = _s.Finished, Failed = _s.Failed, Stopped = _s.Stopped, Error = _s.Error, Mechs = _s.Mechs }; }
        }

        void Set(Action<Snapshot> change) { lock (_gate) change(_s); }

        string DoneDir => Path.Combine(DownloadsDir, ".done");

        /// <summary>The sources whose pinned commit is downloaded and unpacked.</summary>
        public HashSet<string> Done()
        {
            var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var p in Pins)
            {
                string mark = Path.Combine(DoneDir, p.Name + ".txt");
                string dir = Path.Combine(DownloadsDir, p.Name);
                // A git clone at the pinned commit (MechImport's own downloads) counts, and a clone is never replaced.
                if (SourcePins.Read(dir, p.Kind)?.Commit == p.Commit) { done.Add(p.Name); continue; }
                try { if (File.Exists(mark) && File.ReadAllText(mark).Trim() == p.Commit && Directory.Exists(dir)) done.Add(p.Name); }
                catch (IOException) { }
            }
            return done;
        }

        public void Start()
        {
            lock (_gate)
            {
                if (_s.Running) return;
                _s.Running = true; _s.Finished = _s.Failed = _s.Stopped = false; _s.Error = ""; _s.Step = "Starting";
            }
            _stop = false;
            _thread = new Thread(Work) { IsBackground = true, Name = "BattleMechs setup" };
            _thread.Start();
        }

        /// <summary>Stops after the current block; the next start carries on from there.</summary>
        public void Stop() => _stop = true;

        void Work()
        {
            try
            {
                Directory.CreateDirectory(DoneDir);
                var done = Done();
                long total = Pins.Sum(p => Math.Max(0, p.Bytes));
                long before = Pins.Where(p => done.Contains(p.Name)).Sum(p => Math.Max(0, p.Bytes));
                Set(s => { s.Total = total; s.Done = before; });
                long need = SetupRules.SpaceNeeded(Pins, done), free = FreeSpace(DownloadsDir);
                if (free >= 0 && free < need)
                    throw new IOException("Not enough free space on " + Path.GetPathRoot(Path.GetFullPath(DownloadsDir)) + ": it needs about " + SetupRules.Size(need) + ", " + SetupRules.Size(free) + " is free.");
                for (int i = 0; i < Pins.Count; i++)
                {
                    SourcePin p = Pins[i];
                    if (done.Contains(p.Name)) continue;
                    string label = p.Name + " (" + (i + 1) + " of " + Pins.Count + ")";
                    string zip = Path.Combine(DownloadsDir, p.Name + "." + p.Commit.Substring(0, 12) + ".zip");
                    long baseDone = before;
                    Set(s => s.Step = "Downloading " + label);
                    Download(SourcePins.ArchiveUrl(p), zip + ".part", got => Set(s => s.Done = baseDone + Math.Min(got, Math.Max(p.Bytes, got))));
                    if (_stop) { Stopped(); return; }
                    File.Delete(zip); File.Move(zip + ".part", zip);
                    Set(s => s.Step = "Unpacking " + label);
                    Unpack(zip, Path.Combine(DownloadsDir, p.Name));
                    if (_stop) { Stopped(); return; }
                    File.WriteAllText(Path.Combine(DoneDir, p.Name + ".txt"), p.Commit);
                    File.Delete(zip);
                    before += Math.Max(0, p.Bytes);
                    Set(s => s.Done = before);
                    Log("setup: " + p.Name + " " + p.Commit.Substring(0, 12) + " downloaded and unpacked");
                }
                Set(s => s.Step = "Converting the Mechs");
                var o = new ImportOptions
                {
                    SourcesDir = DownloadsDir,
                    GameDir = GameDir,
                    Packs = Pins.Where(p => p.Kind == "pack").Select(p => p.Name).ToList(),
                    YearsTable = Path.Combine(Path.Combine(ModDir, "data"), "years.txt"),
                    DryRun = DryRun,
                };
                ImportResult r = Importer.Run(o, line => { Log("setup: " + line); Set(s => s.Step = "Converting the Mechs: " + line); });
                Set(s => { s.Running = false; s.Finished = true; s.Mechs = r.Mechs.Count; s.Step = r.Mechs.Count.ToString("N0") + " Mechs are ready. Restart the game to meet them."; });
                Log("setup: finished, " + r.Mechs.Count + " Mechs" + (DryRun ? " (dry run)" : ""));
            }
            catch (Exception e)
            {
                Log("setup: stopped by an error: " + e);
                Set(s => { s.Running = false; s.Failed = true; s.Error = e.Message; });
            }
        }

        void Stopped()
        {
            Log("setup: stopped by the player");
            Set(s => { s.Running = false; s.Stopped = true; s.Step = "Stopped. It continues where it stopped next time."; });
        }

        static long FreeSpace(string dir)
        {
            try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir))).AvailableFreeSpace; }
            catch (Exception) { return -1; }
        }

        /// <summary>Downloads url into part, resuming what part already holds when the server allows it, retrying on errors.</summary>
        void Download(string url, string part, Action<long> progress)
        {
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (NotSupportedException) { } // TLS 1.2 for GitHub
            var clock = System.Diagnostics.Stopwatch.StartNew();
            long speedFrom = 0; double speedAt = 0;
            for (int attempt = 1; ; attempt++)
            {
                long have = File.Exists(part) ? new FileInfo(part).Length : 0;
                try
                {
                    var req = (HttpWebRequest)WebRequest.Create(url);
                    req.UserAgent = "BattletechUCU-BattleMechs-Setup";
                    req.Timeout = 60000; req.ReadWriteTimeout = 120000;
                    req.AutomaticDecompression = DecompressionMethods.None;
                    if (have > 0) req.AddRange(have);
                    using (var resp = (HttpWebResponse)req.GetResponse())
                    {
                        bool resumed = have > 0 && resp.StatusCode == HttpStatusCode.PartialContent;
                        if (!resumed) have = 0;
                        using (var body = resp.GetResponseStream())
                        using (var file = new FileStream(part, resumed ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.Read, 1 << 20))
                        {
                            var buf = new byte[1 << 20];
                            int n;
                            while ((n = body.Read(buf, 0, buf.Length)) > 0)
                            {
                                file.Write(buf, 0, n);
                                have += n;
                                progress(have);
                                double now = clock.Elapsed.TotalSeconds;
                                if (now - speedAt >= 2) { double v = (have - speedFrom) / Math.Max(0.001, now - speedAt); Set(s => s.Speed = v); speedFrom = have; speedAt = now; }
                                if (_stop) return;
                            }
                        }
                    }
                    return;
                }
                catch (WebException e) when (e.Response is HttpWebResponse r && (int)r.StatusCode == 416 && have > 0)
                {
                    return; // asked for bytes past the end: it was already whole
                }
                catch (Exception e) when (e is WebException || e is IOException)
                {
                    if (_stop) return;
                    if (attempt >= SetupRules.Attempts) throw new IOException("Could not download " + url + " (" + e.Message + "). Check the connection and try again: it continues where it stopped.", e);
                    int wait = SetupRules.RetryDelay(attempt);
                    Log("setup: download try " + attempt + " failed (" + e.Message + "), again in " + wait + " s");
                    Set(s => s.Speed = 0);
                    for (int t = 0; t < wait * 10 && !_stop; t++) Thread.Sleep(100);
                    speedFrom = File.Exists(part) ? new FileInfo(part).Length : 0; speedAt = clock.Elapsed.TotalSeconds;
                }
            }
        }

        /// <summary>Unpacks a GitHub archive into dir, whole: the archive's top folder is dropped, nothing leaves dir.</summary>
        void Unpack(string zip, string dir)
        {
            string tmp = dir + ".unpacking";
            if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
            Directory.CreateDirectory(tmp);
            using (var a = ZipFile.OpenRead(zip))
                foreach (ZipArchiveEntry e in a.Entries)
                {
                    if (_stop) return;
                    string rel = SetupRules.EntryPath(e.FullName);
                    if (rel == null) continue;
                    string to = Path.Combine(tmp, rel);
                    if (e.FullName.EndsWith("/", StringComparison.Ordinal)) { Directory.CreateDirectory(to); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    using (var from = e.Open())
                    using (var file = File.Create(to)) from.CopyTo(file, 1 << 20);
                }
            if (Directory.Exists(Path.Combine(dir, ".git"))) throw new IOException(dir + " is a git clone at another commit; update it with git (git checkout " + Path.GetFileName(zip) + ") or move it away, then try again.");
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
            Directory.Move(tmp, dir);
        }
    }
}

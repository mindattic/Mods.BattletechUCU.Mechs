using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using BattleTech.UI;
using HarmonyLib;
using Mods.BattletechUCU.Mechs.Import;
using Mods.BattletechUCU.Shared;
using UnityEngine;

namespace Mods.BattletechUCU.Mechs
{
    /// <summary>
    /// BattleMechs' first-start setup (owner, 2026-12-10). When no Mechs are imported and data\sources.json pins where
    /// they come from, the main menu offers it (the game's own popup: DOWNLOAD / NOT NOW). Accepted, a panel at the top
    /// of the screen shows the download, unpacking and import (Setup, on its own thread) with STOP, and at the end
    /// RESTART NOW: the game quits and a small PowerShell command waits for it, removes ModTek's Mech database (open while
    /// the game runs) and starts the game again. Downloads go to "BattleMechs Downloads" beside the game, outside Mods,
    /// so ModTek never loads a pack. Every failure is logged and leaves the game as it was.
    /// Dev aid: env BATTLEMECHS_SETUP_TEST=&lt;source&gt; runs the setup for that one source into the scratch folder in
    /// BATTLEMECHS_SETUP_DIR at the main menu, as a dry run, without asking.
    /// </summary>
    internal sealed class SetupScreen : MonoBehaviour
    {
        static string _modDir;
        static bool _offered;
        static Setup _setup;
        static SetupScreen _screen;

        internal static void Install(string modDirectory)
        {
            try
            {
                _modDir = modDirectory;
                new Harmony("mindattic.Mods.BattletechUCU.BattleMechs.Setup").Patch(AccessTools.Method(typeof(MainMenu), "OnAddedToHierarchy"),
                    postfix: new HarmonyMethod(typeof(SetupScreen), nameof(MainMenuShown)));
            }
            catch (Exception e) { Log.Error("setup: could not hook the main menu", e); }
        }

        static string GameDir => Path.GetDirectoryName(Path.GetDirectoryName(_modDir.TrimEnd('\\', '/')));

        static List<SourcePin> Pins()
        {
            string f = Path.Combine(Path.Combine(_modDir, "data"), "sources.json");
            return File.Exists(f) ? SourcePins.FromJson(File.ReadAllText(f)) : new List<SourcePin>();
        }

        static int ImportedMechs()
        {
            string d = Path.Combine(Path.Combine(_modDir, "imported"), "mech");
            return Directory.Exists(d) ? Directory.GetFiles(d, "*.json").Length : 0;
        }

        static void MainMenuShown()
        {
            try
            {
                if (_offered) return;
                _offered = true;
                string test = Environment.GetEnvironmentVariable("BATTLEMECHS_SETUP_TEST");
                if (!string.IsNullOrEmpty(test))
                {
                    var only = Pins().Where(p => p.Name.Equals(test, StringComparison.OrdinalIgnoreCase)).ToList();
                    Log.Info("setup: TEST of " + test + " (" + only.Count + " source), dry run");
                    Begin(only, Environment.GetEnvironmentVariable("BATTLEMECHS_SETUP_DIR"), true);
                    return;
                }
                var pins = Pins();
                int mechs = ImportedMechs();
                if (!SetupRules.Offer(mechs, pins.Count)) { Log.Info("setup: not needed (" + mechs + " Mechs imported, " + pins.Count + " pinned sources)"); return; }
                var probe = NewSetup(pins, null, false);
                string text = SetupRules.OfferText(pins, probe.Done().Count);
                GenericPopupBuilder popup = GenericPopupBuilder.Create("BATTLEMECHS SETUP", "<align=left>" + text + "</align>");
                MethodInfo add = AccessTools.Method(typeof(GenericPopupBuilder), "AddButton");
                add?.Invoke(popup, new object[] { "NOT NOW", null, true, null });
                add?.Invoke(popup, new object[] { "DOWNLOAD", (Action)(() => Begin(pins, null, false)), true, null });
                popup.AddFader().Render();
                Log.Info("setup: offered (" + pins.Count + " sources, " + SetupRules.Size(pins.Sum(p => p.Bytes)) + ")");
            }
            catch (Exception e) { Log.Error("setup: could not offer the setup", e); }
        }

        static Setup NewSetup(List<SourcePin> pins, string dir, bool dryRun) => new Setup
        {
            ModDir = _modDir,
            GameDir = GameDir,
            DownloadsDir = string.IsNullOrEmpty(dir) ? Path.Combine(GameDir, "BattleMechs Downloads") : dir,
            Pins = pins,
            DryRun = dryRun,
            Log = Log.Info,
        };

        static void Begin(List<SourcePin> pins, string dir, bool dryRun)
        {
            try
            {
                _setup = NewSetup(pins, dir, dryRun);
                Directory.CreateDirectory(_setup.DownloadsDir);
                Log.Info("setup: started into " + _setup.DownloadsDir);
                _setup.Start();
                if (_screen == null)
                {
                    var go = new GameObject("BattleMechs setup");
                    DontDestroyOnLoad(go);
                    _screen = go.AddComponent<SetupScreen>();
                }
                _screen.enabled = true;
            }
            catch (Exception e) { Log.Error("setup: could not start", e); }
        }

        void OnGUI()
        {
            try
            {
                if (_setup == null) return;
                Setup.Snapshot st = _setup.State;
                GameLook.Begin();
                float s = GameLook.Scale, w = 760 * s, h = 196 * s;
                var r = new Rect((Screen.width - w) / 2, 24 * s, w, h);
                GameLook.PanelBox(r);
                float x = r.x + 24 * s, iw = w - 48 * s, y = r.y + 16 * s;
                GameLook.Fit(new Rect(x, y, iw, 30 * s), "BATTLEMECHS SETUP", GameLook.Style(24, GameLook.Text));
                y += 36 * s;
                GameLook.Fit(new Rect(x, y, iw, 26 * s), st.Failed ? st.Error : st.Step, GameLook.Style(18, st.Failed ? GameLook.Amber : GameLook.Text));
                y += 34 * s;
                var bar = new Rect(x, y, iw, 12 * s);
                GameLook.Box(bar, GameLook.Band);
                float f = st.Total > 0 ? Mathf.Clamp01(st.Done / (float)st.Total) : 0;
                GameLook.Box(new Rect(bar.x, bar.y, bar.width * (st.Finished ? 1 : f), bar.height), GameLook.Amber);
                GameLook.Outline(bar, GameLook.Line, 1);
                y += 20 * s;
                GameLook.Fit(new Rect(x, y, iw, 24 * s), SetupRules.ProgressText(st.Done, st.Total, st.Running ? st.Speed : 0), GameLook.Style(16, GameLook.Grey));
                y = r.yMax - 52 * s;
                float bw = 200 * s, bh = 36 * s;
                if (st.Running)
                {
                    if (GameLook.Btn(new Rect(r.xMax - 24 * s - bw, y, bw, bh), "STOP", true)) _setup.Stop();
                }
                else if (st.Finished)
                {
                    if (GameLook.Btn(new Rect(r.xMax - 24 * s - bw, y, bw, bh), "RESTART NOW", !_setup.DryRun, true)) Restart();
                    if (GameLook.Btn(new Rect(r.xMax - 36 * s - 2 * bw, y, bw, bh), "LATER", true)) enabled = false;
                }
                else
                {
                    if (GameLook.Btn(new Rect(r.xMax - 24 * s - bw, y, bw, bh), st.Failed ? "TRY AGAIN" : "CONTINUE", true, true)) _setup.Start();
                    if (GameLook.Btn(new Rect(r.xMax - 36 * s - 2 * bw, y, bw, bh), "CLOSE", true)) enabled = false;
                }
            }
            catch (Exception e) { Log.Error("setup: could not draw the setup", e); enabled = false; }
        }

        /// <summary>Quits, and has a small command start the game again once it has closed (after removing ModTek's Mech database).</summary>
        static void Restart()
        {
            try
            {
                Process me = Process.GetCurrentProcess();
                string db = Path.Combine(Path.Combine(Path.Combine(GameDir, "Mods"), ".modtek"), "Database");
                string cmd = SetupRules.RestartCommand(me.Id, me.MainModule.FileName, Environment.GetCommandLineArgs().Skip(1),
                    new[] { Path.Combine(db, "database_cache.json"), Path.Combine(db, "MetadataDatabase.db") });
                Process.Start(new ProcessStartInfo("powershell.exe", "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -Command \"" + cmd.Replace("\"", "\\\"") + "\"")
                { UseShellExecute = false, CreateNoWindow = true });
                Log.Info("setup: restarting the game");
            }
            catch (Exception e) { Log.Error("setup: could not arrange the restart; start the game again yourself", e); }
            Application.Quit();
        }
    }
}

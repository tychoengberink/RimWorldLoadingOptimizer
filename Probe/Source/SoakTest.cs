using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace MenuProbe
{
    public class SoakTest : MonoBehaviour
    {
        private static readonly int Cycles = Number("SOAK_CYCLES", 6), TicksPerCycle = Number("SOAK_TICKS", 15000), StopAfter = Number("SOAK_MINUTES", 25) * 60;
        private static readonly string First = Environment.GetEnvironmentVariable("SOAK_SAVE") ?? "soakbase";
        private int step, cycle, ticks, guiCalls, index, reported;
        private float since = -1;
        private double tickTime, slowest;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private readonly List<string> tested = new List<string>();
        private List<Func<Window>> windows;
        private Window open;
        private int openFrames;

        private static int Number(string name, int other) => int.TryParse(Environment.GetEnvironmentVariable(name), out var n) ? n : other;
        private static void Say(string text) => Log.Message("[Soak] " + text);
        private void OnGUI() => guiCalls++;
        private void Go(int next) { step = next; since = -1; }

        private void LateUpdate()
        {
            if (LongEventHandler.AnyEventNowOrWaiting) { since = -1; return; }
            if (since < 0) since = Time.realtimeSinceStartup;
            var here = Time.realtimeSinceStartup - since;
            try { Next(here); }
            catch (Exception e) { Log.Error("[Soak] step " + step + " " + e); Go(step == 4 ? 4 : step + 1); index++; open = null; }
        }

        private void Next(float here)
        {
            switch (step)
            {
                case 0 when Current.ProgramState == ProgramState.Entry && here > 12:
                    Memory("menu");
                    Go(1);
                    windows = MenuWindows();
                    index = 0;
                    break;
                case 1:
                    if (!Windows("menu windows")) return;
                    GameDataSaveLoader.LoadGame(First);
                    Go(2);
                    break;
                case 2 when Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && here > 3:
                    Log.ResetMessageCount();
                    cycle++;
                    Memory("cycle " + cycle + " loaded, " + Find.CurrentMap.listerThings.AllThings.Count + " things, " + Find.CurrentMap.mapPawns.AllPawnsSpawned.Count + " pawns, " + guiCalls + " gui calls");
                    ticks = 0; tickTime = slowest = 0;
                    Go(3);
                    break;
                case 3:
                    if (ticks == TicksPerCycle / 3) Incidents(cycle);
                    var frame = Stopwatch.StartNew();
                    while (frame.ElapsedMilliseconds < 200 && ticks < TicksPerCycle)
                    {
                        var before = clock.Elapsed.TotalMilliseconds;
                        Find.TickManager.DoSingleTick();
                        var took = clock.Elapsed.TotalMilliseconds - before;
                        tickTime += took; slowest = Math.Max(slowest, took); ticks++;
                        if (ticks == TicksPerCycle / 3) break;
                    }
                    Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                    Look();
                    if (ticks < TicksPerCycle) return;
                    Memory($"cycle {cycle} played {ticks} ticks, {tickTime / ticks:F2} ms a tick, slowest {slowest:F0} ms, day {GenDate.DaysPassed}");
                    windows = PlayWindows(); index = 0;
                    Go(4);
                    break;
                case 4:
                    if (!Windows("play windows")) return;
                    GameDataSaveLoader.SaveGame("soak");
                    Say("saved " + new FileInfo(GenFilePaths.FilePathForSavedGame("soak")).Length);
                    if (cycle >= Cycles || clock.Elapsed.TotalSeconds > StopAfter) { Go(5); return; }
                    if (cycle % 2 == 0) { GenScene.GoToMainMenu(); Go(6); }
                    else { GameDataSaveLoader.LoadGame("soak"); Go(2); }
                    break;
                case 5:
                    GenScene.GoToMainMenu();
                    Go(7);
                    break;
                case 6 when Current.ProgramState == ProgramState.Entry && here > 3:
                    Memory("menu between cycles");
                    GameDataSaveLoader.LoadGame("soak");
                    Go(2);
                    break;
                case 7 when Current.ProgramState == ProgramState.Entry && here > 8:
                    Memory("menu at the end");
                    Say("done after " + cycle + " cycles");
                    Go(8);
                    break;
                case 8 when here > 2:
                    Go(9);
                    Root.Shutdown();
                    break;
            }
        }

        private void Look()
        {
            var map = Find.CurrentMap;
            if (map == null) return;
            var rand = new System.Random(ticks + cycle * 100000);
            Find.CameraDriver.SetRootPosAndSize(new Vector3(rand.Next(map.Size.x), 0f, rand.Next(map.Size.z)), 11f + rand.Next(40));
        }

        private static void Incidents(int cycle)
        {
            var map = Find.CurrentMap;
            var done = new List<string>();
            foreach (var name in new[] { "RaidEnemy", "TraderCaravanArrival", "WandererJoin", "Eclipse", "ResourcePodCrash", "HerdMigration", "ManhunterPack", "Infestation" }.Skip(cycle % 2 * 4).Take(4))
            {
                var def = DefDatabase<IncidentDef>.GetNamedSilentFail(name);
                if (def == null) continue;
                try
                {
                    var parms = StorytellerUtility.DefaultParmsNow(def.category, map);
                    parms.forced = true;
                    if (parms.points < 200f) parms.points = 200f;
                    done.Add(name + "=" + def.Worker.TryExecute(parms));
                }
                catch (Exception e) { done.Add(name + " failed"); Log.Error("[Soak] incident " + name + ": " + e); }
            }
            var spot = 0;
            foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.category == ThingCategory.Item && !d.IsCorpse && d.graphicData != null && d.EverHaulable).Skip(cycle * 400 % 4000).Take(400))
            {
                try
                {
                    var cell = map.Center + GenRadial.RadialPattern[spot++ % 2000];
                    if (cell.InBounds(map) && cell.Standable(map)) GenPlace.TryPlaceThing(ThingMaker.MakeThing(def, def.MadeFromStuff ? GenStuff.DefaultStuffFor(def) : null), cell, map, ThingPlaceMode.Near);
                }
                catch (Exception e) { Log.Error("[Soak] item " + def.defName + ": " + e.GetType().Name + " " + e.Message); }
            }
            Say("incidents: " + string.Join(", ", done) + "; 400 kinds of items placed");
        }

        private static List<Func<Window>> MenuWindows()
        {
            var list = new List<Func<Window>> { () => new Dialog_Options(), () => new Page_ModsConfig(), () => new Dialog_SaveFileList_Load() };
            foreach (var mod in LoadedModManager.ModHandles.Where(m => !string.IsNullOrEmpty(Category(m))))
            {
                if (mod.GetType().Assembly.GetName().Name.StartsWith("RimWorldLoadingOptimizer")) { list.Insert(0, () => new Dialog_ModSettings(mod)); list.Add(() => new Dialog_ModSettings(mod)); }
                else if (list.Count < 60) list.Add(() => new Dialog_ModSettings(mod));
            }
            return list;
        }

        private static string Category(Mod mod) { try { return mod.SettingsCategory(); } catch { return null; } }

        private List<Func<Window>> PlayWindows() => DefDatabase<MainButtonDef>.AllDefsListForReading.Where(b => b.tabWindowClass != null && b.TabWindow != null)
            .Select(b => (Func<Window>)(() => b.TabWindow)).Concat(Find.CurrentMap.mapPawns.FreeColonists.Take(3).Select(p => (Func<Window>)(() => new Dialog_InfoCard(p)))).ToList();

        private bool Windows(string name)
        {
            if (open == null)
            {
                if (index >= windows.Count) { Say($"{name}: {index} opened and drawn, {guiCalls} gui calls"); return true; }
                try { open = windows[index](); Find.WindowStack.Add(open); }
                catch (Exception e) { Log.Error("[Soak] window " + open?.GetType().FullName + ": " + e); if (open != null) Find.WindowStack.TryRemove(open, false); open = null; index++; return false; }
                openFrames = 0;
                return false;
            }
            if (++openFrames < 4) return false;
            Find.WindowStack.TryRemove(open, false);
            open = null;
            index++;
            return false;
        }

        private static readonly Process self = Process.GetCurrentProcess();

        private void Memory(string where)
        {
            GC.Collect();
            self.Refresh();
            Say($"{clock.Elapsed.TotalMinutes:F1} min, {where}: managed {GC.GetTotalMemory(false) >> 20} MB, resident {self.WorkingSet64 >> 20} MB, threads {self.Threads.Count}");
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class EarlyContent
    {
        private const double FrameBudgetSeconds = 0.15;

        private static readonly object gate = new object();
        private static Action[] originals;
        private static int[] state;
        private static int next;
        private static volatile bool ready;
        private static volatile bool stopped;
        private static int ranEarly, ranLate;
        private static long earlyTicks;
        private static int heldFrames;

        public static void Install(Harmony harmony)
        {
            if (PlayDataLoader.Loaded)
            {
                return;
            }
            var loadModXml = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.LoadModXML));
            var update = AccessTools.Method(typeof(LongEventHandler), nameof(LongEventHandler.LongEventsUpdate));
            var clear = AccessTools.Method(typeof(PlayDataLoader), nameof(PlayDataLoader.ClearAllPlayData));
#if RW17
            if (loadModXml == null || update == null || clear == null)
            {
                VersionCheck.Skip("Early content loading", "a method it needs no longer exists");
                return;
            }
            var reloadInt = AccessTools.Method(typeof(ModContentPack), "ReloadContentInt");
            if (!VersionCheck.Pattern("Early content loading", reloadInt, code => VersionCheck.Called(code).All(OwnContentOnly), "only reloads the mod's own sounds, textures, strings and asset bundles"))
            {
                return;
            }
#endif
            var list = (List<Action>)AccessTools.Field(typeof(LongEventHandler), "toExecuteWhenFinished").GetValue(null);
            var reloads = new List<int>();
            for (var i = 0; i < list.Count; i++)
            {
                if (IsReload(list[i]))
                {
                    reloads.Add(i);
                }
            }
            if (reloads.Count == 0)
            {
                RLOLog.Detail("early content loading: no queued content reloads found; skipped");
                return;
            }
            var first = reloads[0];
            var last = reloads[reloads.Count - 1];
            if (last - first + 1 != reloads.Count || first < 1 || !IsLoadModContentStep(list[first - 1]) || last + 1 >= list.Count || !IsLoadModContentStep(list[last + 1]))
            {
                RLOLog.Detail("early content loading: the queued content reloads are not in the expected order; skipped");
                return;
            }
            for (var i = 0; i < first - 1; i++)
            {
                if (!IsLoadModContentStep(list[i]))
                {
                    RLOLog.Detail($"early content loading: {first - 1} other queued action(s) must run before the content reloads; skipped");
                    return;
                }
            }
#if RW17
            if (!VersionCheck.Pattern("Early content loading", list[first].Method, code => VersionCheck.Called(code).All(m => m == reloadInt), "only runs ModContentPack.ReloadContentInt"))
            {
                return;
            }
#endif
            originals = new Action[reloads.Count];
            state = new int[reloads.Count];
            for (var k = 0; k < reloads.Count; k++)
            {
                originals[k] = list[first + k];
                var index = k;
                list[first + k] = () => RunOne(index, false);
            }
#if RW17
            PrepareForConstructors(harmony);
            GuardTimers(harmony);
#endif
            harmony.InstallPatch(loadModXml, prefix: new HarmonyMethod(typeof(EarlyContent), nameof(Ready)));
            harmony.InstallPatch(update, postfix: new HarmonyMethod(typeof(EarlyContent), nameof(UpdatePostfix)));
            harmony.InstallPatch(clear, prefix: new HarmonyMethod(typeof(EarlyContent), nameof(Stop)));
            MainMenu.UnpatchAfterStartup(update);
            StartupPhaseFixes.Reports.Add(Stats);
            // Humanoid Alien Races counts each race's texture variants on the first rendered frame on which its own textures
            // exist. In the game that is after every mod's textures; here its textures exist while those of the race mods
            // that load after it do not, and it would count none for them. Its hook retries every frame, so hold it until then.
            var raceGraphics = AccessTools.Method(AccessTools.TypeByName("AlienRace.AlienPartGenerator"), "LoadGraphicsHook");
            if (raceGraphics != null)
            {
                RLOMod.Try("Humanoid Alien Races graphics after early content", true, () =>
                    harmony.InstallPatch(raceGraphics, prefix: new HarmonyMethod(typeof(EarlyContent), nameof(AllLoaded)) { priority = Priority.First }));
            }
        }

        public static bool AllLoaded()
        {
            if (originals == null || Loaded >= originals.Length)
            {
                return true;
            }
            heldFrames++;
            return false;
        }

        private static bool IsReload(Action action) =>
            action.Method.DeclaringType?.DeclaringType == typeof(ModContentPack) && action.Method.Name.Contains("<ReloadContent>");

#if RW17
        private static bool OwnContentOnly(MethodBase method) =>
            method?.DeclaringType == typeof(DeepProfiler)
            || method?.Name == nameof(ModContentHolder<string>.ReloadAll) && (method.DeclaringType == typeof(ModAssetBundlesHandler)
                || method.DeclaringType.IsGenericType && method.DeclaringType.GetGenericTypeDefinition() == typeof(ModContentHolder<>));
#endif

        private static bool IsLoadModContentStep(Action action)
        {
            var type = action.Method.DeclaringType;
            return (type == typeof(LoadedModManager) || type?.DeclaringType == typeof(LoadedModManager)) && action.Method.Name.Contains("<LoadModContent>");
        }

        public static void Ready()
        {
            if (originals != null)
            {
#if RW17
                ConstructorsDone();
#else
                ready = true;
#endif
            }
        }

        public static void UpdatePostfix()
        {
#if RW17
            if (!ready && startAfter == int.MaxValue || originals == null || !UnityData.IsInMainThread || PlayDataLoader.Loaded)
            {
                return;
            }
            lock (gate)
            {
                LoadAgain();
            }
#else
            if (!ready || originals == null || !UnityData.IsInMainThread || PlayDataLoader.Loaded)
            {
                return;
            }
#endif
            if (next >= originals.Length)
            {
                if (ready && !stopped)
                {
                    LoadAhead();
                }
                return;
            }
            lock (gate)
            {
                var start = Stopwatch.GetTimestamp();
                var budget = (long)(FrameBudgetSeconds * Stopwatch.Frequency);
#if RW17
                while (next < originals.Length && MayRun(next) && Stopwatch.GetTimestamp() - start < budget)
#else
                while (next < originals.Length && Stopwatch.GetTimestamp() - start < budget)
#endif
                {
                    RunOne(next++, true);
                }
                earlyTicks += Stopwatch.GetTimestamp() - start;
            }
        }

        private static void LoadAhead()
        {
#if NATIVE_ASSETS
            FastContent.LoadBundleTexturesAhead((long)(FrameBudgetSeconds * Stopwatch.Frequency));
#endif
        }

        public static void Stop()
        {
            lock (gate)
            {
                next = originals.Length;
                stopped = true;
            }
        }

        private static void RunOne(int index, bool early)
        {
#if RW17
            LoadAgain();
#endif
            if (Interlocked.Exchange(ref state[index], 1) != 0)
            {
                return;
            }
            if (early)
            {
                ranEarly++;
            }
            else
            {
                ranLate++;
            }
            try
            {
                originals[index]();
            }
#if RW17
            catch (Exception e) when (early)
            {
                ranEarly--;
                RetryLater(index, e);
            }
#else
            catch (Exception e)
            {
                RLOLog.Error("early content loading: " + e);
            }
#endif
        }

        public static int Total => originals?.Length ?? 0;

        public static int Loaded => ranEarly + ranLate;

        private static string Stats()
        {
            if (originals == null)
            {
                return "early content loading: off";
            }
            var constructors = "";
#if RW17
            constructors = ConstructorStats();
#endif
            int textures = 0, sounds = 0, strings = 0;
            foreach (var mod in LoadedModManager.RunningModsListForReading)
            {
                textures += mod.GetContentHolder<Texture2D>().contentList.Count;
                sounds += mod.GetContentHolder<AudioClip>().contentList.Count;
                strings += mod.GetContentHolder<string>().contentList.Count;
            }
            return $"early content loading: {ranEarly} of {originals.Length} mods loaded while the XML was loading ({earlyTicks * 1.0 / Stopwatch.Frequency:F1} s on the main thread), {ranLate} after{constructors}; content loaded: {textures} textures, {sounds} sounds, {strings} string files{(heldFrames > 0 ? $"; held the Humanoid Alien Races graphics lookup for {heldFrames} frames until all content was loaded" : "")}";
        }
    }
}

#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class XmlReadAhead
    {
        public const string Feature = "Mod XML read-ahead";

        private static readonly ConcurrentDictionary<(ModContentPack mod, string folder), Lazy<LoadableXmlAsset[]>> ahead = new ConcurrentDictionary<(ModContentPack mod, string folder), Lazy<LoadableXmlAsset[]>>();
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static MethodBase read, construct;
        private static readonly string[] folders = { "Defs/", "Patches/" };
        private static readonly int threads = Math.Clamp(Environment.ProcessorCount / 4, 1, 4);
        private static bool started;
        private const string NotReached = "not reached";
        private static string state = NotReached;
        private static int served, ready;
        private static long waitTicks;

        public static void Install(Harmony harmony)
        {
            var load = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.LoadModXML));
            read = AccessTools.Method(typeof(DirectXmlLoader), nameof(DirectXmlLoader.XmlAssetsInModFolder));
            construct = AccessTools.Constructor(typeof(LoadableXmlAsset), new[] { typeof(FileInfo), typeof(ModContentPack) });
            if (load == null || read == null || construct == null)
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            harmony.InstallPatch(load, prefix: new HarmonyMethod(typeof(XmlReadAhead), nameof(Start)) { priority = Priority.Last });
            harmony.InstallPatch(read, prefix: new HarmonyMethod(typeof(XmlReadAhead), nameof(Serve)) { priority = Priority.Last });
            MainMenu.Then(ahead.Clear);
            StartupPhaseFixes.Reports.Add(Stats);
            StartWithConstructors(harmony);
        }

        [Hook]
        public static void Start(bool __runOriginal)
        {
            if (started)
            {
                return;
            }
            started = true;
            if (!__runOriginal)
            {
                state = "not needed, the XML came from a cache";
            }
            else if (!Fingerprint.OnlyOurs(read) || !Fingerprint.OnlyOurs(construct))
            {
                state = "left to the game, another mod patches the XML file loader";
            }
            var wanted = state == NotReached;
            Remember(wanted);
            if (!wanted)
            {
                early = null;
                document = null;
                return;
            }
            var queue = new ConcurrentQueue<Lazy<LoadableXmlAsset[]>>();
            foreach (var folder in folders)
            {
                foreach (var mod in LoadedModManager.RunningModsListForReading)
                {
                    var files = new Lazy<LoadableXmlAsset[]>(() => Unchanged(mod, folder) ?? Read(mod, folder));
                    if (ahead.TryAdd((mod, folder), files))
                    {
                        queue.Enqueue(files);
                    }
                }
            }
            state = $"on {threads} threads";
            OnThreads(() => ReadAll(queue));
        }

        private static void OnThreads(ThreadStart work)
        {
            for (var i = 0; i < threads; i++)
            {
                new Thread(work) { IsBackground = true, Name = "RLO XML read-ahead" }.Start();
            }
        }

        private static void ReadAll(ConcurrentQueue<Lazy<LoadableXmlAsset[]>> queue)
        {
            while (queue.TryDequeue(out var files))
            {
                try
                {
                    _ = files.Value;
                }
                catch (Exception)
                {
                }
            }
        }

        private static LoadableXmlAsset[] Read(ModContentPack mod, string folder)
        {
            GagarinFast.bypass = true;
            try
            {
                return DirectXmlLoader.XmlAssetsInModFolder(mod, folder);
            }
            finally
            {
                GagarinFast.bypass = false;
            }
        }

        public static bool Serve(ModContentPack mod, string folderPath, List<string> foldersToLoadDebug, ref LoadableXmlAsset[] __result)
        {
            if (GagarinFast.bypass || foldersToLoadDebug != null || !ahead.TryRemove((mod, folderPath), out var files))
            {
                return true;
            }
            ready += files.IsValueCreated ? 1 : 0;
            var start = Stopwatch.GetTimestamp();
            try
            {
                __result = files.Value;
            }
            catch (Exception)
            {
                return true;
            }
            waitTicks += Stopwatch.GetTimestamp() - start;
            served++;
            if (DevSwitches.Verify)
            {
                var fresh = Read(mod, folderPath);
                if (!GagarinFast.Same(fresh, __result))
                {
                    mismatches.Report($"{folderPath} of {mod.PackageId}");
                    __result = fresh;
                }
            }
            return false;
        }

        public static string Stats() => $"mod XML read-ahead: {state}; {served} Defs and Patches folders served, {ready} of them ready when asked for, the loading thread waited {StartupPhaseFixes.Seconds(waitTicks):F2} s for the rest, {mismatches.Count} verify mismatches{ConstructorStats()}";
    }
}
#endif

#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using UnityEngine;
using Verse;
using Waylith.Audio;

namespace RimWorldLoadingOptimizer
{
    public static partial class EarlyContent
    {
        private static readonly string[] contentTypes =
        {
            "UnityEngine.Texture", "UnityEngine.AudioClip", "UnityEngine.AssetBundle", "UnityEngine.ImageConversion", "UnityEngine.Object", "UnityStubs.", "Waylith.", "System.IO.", "RimWorld.IO.",
            "Verse.ModContent", "Verse.LoadedContentItem", "Verse.ModAsset", "Verse.ModDds",
        };

        private static string modList;
        private static int startAfter = int.MaxValue;
        private static bool remembered;
        private static readonly object deciding = new object();
        private static string begun, foldersBefore;
        private static volatile bool again;
        private static int duringConstructors, repeated, retried, lastChange;
        private static readonly SortedSet<string> changes = new SortedSet<string>();

        private static string ConstructorFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "early-content.txt");

        private static void PrepareForConstructors(Harmony harmony)
        {
            if (!ModClassProgress.Known || DevSwitches.NoContentWithConstructors || originals.Length != LoadedModManager.RunningModsListForReading.Count)
            {
                return;
            }
            modList = ModClassProgress.ModList();
            var stored = File.Exists(ConstructorFile) ? File.ReadAllLines(ConstructorFile) : Array.Empty<string>();
            if (stored.Length == 2 && stored[0] == modList && int.TryParse(stored[1], out var known))
            {
                startAfter = known;
                remembered = true;
                return;
            }
            var update = AccessTools.Method(typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState"), "UpdatePatchInfo", new[] { typeof(MethodBase), typeof(MethodInfo), typeof(byte[]) });
            if (update == null)
            {
                VersionCheck.Skip("Early content loading, during the mod constructors", "a Harmony method it needs no longer exists");
                modList = null;
                return;
            }
            foldersBefore = Folders();
            harmony.InstallPatch(update, postfix: new HarmonyMethod(typeof(EarlyContent), nameof(PatchChanged)));
            MainMenu.UnpatchAfterStartup(update);
        }

        public static void PatchChanged(MethodBase original)
        {
            if (ready || !LoadsContent(original))
            {
                return;
            }
            var others = OthersPatches(original);
            if (others.Count == 0)
            {
                return;
            }
            lock (deciding)
            {
                lastChange = Math.Max(lastChange, ModClassProgress.Made + 1);
                changes.Add($"mod class {ModClassProgress.Made + 1,4}: {original.DeclaringType.Name}.{original.Name} ({string.Join(", ", others.Select(p => p.owner).Distinct())})");
            }
        }

        private static bool MayRun(int index)
        {
            if (ready)
            {
                return true;
            }
            if (ModClassProgress.Made < startAfter || !ModClassProgress.Passed(index))
            {
                return false;
            }
            lock (deciding)
            {
                if (!ready)
                {
                    begun ??= ContentState();
                    duringConstructors++;
                }
            }
            return true;
        }

        private static void ConstructorsDone()
        {
            lock (deciding)
            {
                if (!ready && modList != null)
                {
                    CompareAndRemember();
                }
                ready = true;
            }
        }

        private static void CompareAndRemember()
        {
            var changed = begun != null && begun != ContentState();
            again = changed || begun != null && DevSwitches.RepeatContent;
            if (!changed && remembered)
            {
                return;
            }
            var threshold = changed || foldersBefore != null && foldersBefore != Folders() ? int.MaxValue : lastChange;
            RLOLog.Detail(changed
                ? "early content loading: a mod changed how content is loaded after loading had started, so everything is loaded again; from the next start on it waits for all mod constructors"
                : threshold == int.MaxValue ? "early content loading: a mod changed its folders in its constructor, so loading waits for all mod constructors"
                : $"early content loading: from the next start on it can begin after mod class {threshold}, the last one that changes how content is loaded\n  {string.Join("\n  ", changes)}");
            var lines = new[] { modList, threshold.ToString() };
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(ConstructorFile));
                    File.WriteAllLines(ConstructorFile, lines);
                }
                catch (Exception e)
                {
                    RLOLog.Detail($"early content loading: could not remember when loading can start ({e.Message}); the next start waits for all mod constructors");
                }
            });
        }

        private static void LoadAgain()
        {
            if (!again)
            {
                return;
            }
            again = false;
            for (var i = 0; i < originals.Length; i++)
            {
                if (Interlocked.Exchange(ref state[i], 0) != 0)
                {
                    Forget(LoadedModManager.RunningModsListForReading[i]);
                    repeated++;
                }
            }
            ranEarly = 0;
            next = 0;
        }

        private static void RetryLater(int index, Exception e)
        {
            var mod = LoadedModManager.RunningModsListForReading[index];
            RLOLog.Detail($"early content loading: {mod.Name} could not be loaded early and loads at its usual moment instead: {e}");
            Forget(mod);
            retried++;
            Volatile.Write(ref state[index], 0);
        }

        private static void Forget(ModContentPack mod)
        {
            var sound = AccessTools.FieldRefAccess<AudioClip, IAudioSound>("sound");
            var textures = mod.GetContentHolder<Texture2D>();
            var old = textures.contentList.Values.ToList<UnityEngine.Object>();
            textures.contentList.Clear();
            textures.ClearDestroy();
            var sounds = mod.GetContentHolder<AudioClip>();
            foreach (var clip in sounds.contentList.Values)
            {
                sound(clip)?.Release();
            }
            old.AddRange(sounds.contentList.Values);
            sounds.contentList.Clear();
            sounds.ClearDestroy();
            mod.GetContentHolder<string>().ClearDestroy();
            foreach (var bundle in mod.assetBundles.loadedAssetBundles)
            {
                bundle.Unload(true);
            }
            mod.assetBundles.loadedAssetBundles.Clear();
            MainMenu.Then(() => old.Where(item => item != BaseContent.BadTex).ToList().ForEach(UnityEngine.Object.Destroy));
        }

        private static void GuardTimers(Harmony harmony)
        {
            var timers = AccessTools.Method("ilyvion.LoadingProgress.StartupImpact.ModInfoList:GetModInfoFor");
            if (timers != null)
            {
                RLOMod.Try("Loading Progress timers used by two threads", true, () => harmony.InstallPatch(timers,
                    prefix: new HarmonyMethod(typeof(EarlyContent), nameof(EnterTimers)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(EarlyContent), nameof(LeaveTimers)) { priority = Priority.Last }));
            }
        }

        [Hook]
        public static void EnterTimers(object __instance) => Monitor.Enter(__instance);

        [Hook]
        public static void LeaveTimers(object __instance) => Monitor.Exit(__instance);

        private static bool LoadsContent(MethodBase method) => LoadsContent(method.DeclaringType?.FullName) || method.DeclaringType == typeof(GenFilePaths) && method.Name == nameof(GenFilePaths.ContentPath);

        internal static bool LoadsContent(string type) => type != null && contentTypes.Any(t => type.StartsWith(t, StringComparison.Ordinal));

        private static List<Patch> OthersPatches(MethodBase method)
        {
            var info = Harmony.GetPatchInfo(method);
            return info == null ? new List<Patch>() : info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers).Where(p => p.owner != RLOMod.HarmonyId).ToList();
        }

        private static string ContentState()
        {
            var parts = Harmony.GetAllPatchedMethods().Where(LoadsContent).ToList()
                .SelectMany(m => OthersPatches(m).Select(p => $"{m.FullDescription()} {p.owner} {p.PatchMethod.FullDescription()}")).ToList();
            parts.Sort(StringComparer.Ordinal);
            parts.Add(Folders());
            return ModClassProgress.Hash(string.Join("\n", parts));
        }

        private static string Folders() => string.Join("\n", LoadedModManager.RunningModsListForReading.Select(m => string.Join("|", m.foldersToLoadDescendingOrder)));

        private static string ConstructorStats() => modList == null ? ""
            : startAfter == int.MaxValue ? ", none during the mod constructors (the mod list is new, or a mod changes how content is loaded too late)"
            : $", {duringConstructors} of the early ones during the mod constructors (from mod class {startAfter} on)" + (repeated > 0 ? $", {repeated} loaded again" : "") + (retried > 0 ? $", {retried} failed early and loaded at their usual moment" : "");
    }
}
#endif

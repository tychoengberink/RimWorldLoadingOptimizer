#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;
using Waylith.Rendering;
using Texture2D = UnityEngine.Texture2D;

namespace RimWorldLoadingOptimizer
{
    public static class AtlasesAtMenu
    {
        public const string Feature = "Atlas pages at the main menu";
        private const string Weathering = "jongsh.weathering";

        private const string FlushCalls = "StaticTextureAtlas..ctor,List`1.GetEnumerator,Enumerator.get_Current,Dictionary`2.TryGetValue,StaticTextureAtlas.Insert,Enumerator.MoveNext,IDisposable.Dispose,StaticTextureAtlas.Bake,List`1.Add,GlobalTextureAtlasManager.get_AtlasSourceEvictionEnabled,StaticTextureAtlas.EvictSourceTextures,GpuTextureService.RetireDeferredDisposalsAfterIdle,List`1.Clear";

        private static readonly Type[] Helpers = { typeof(AtlasStamps), typeof(AtlasPageBuffers), typeof(AtlasPagePrefetch) };
        private static readonly Queue<(StaticTextureAtlas atlas, string[] sources)> waiting = new Queue<(StaticTextureAtlas, string[])>();
        private static readonly List<(MethodBase method, MethodInfo patch)> temporary = new List<(MethodBase, MethodInfo)>();
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);

        private static Harmony harmony;
        private static MethodBase bake, page, stamp, open, weatheringPages;
        private static Action drainWrites;
        private static AccessTools.FieldRef<List<StaticTextureAtlas>> atlases;
        private static AccessTools.FieldRef<Dictionary<TextureAtlasGroupKey, (List<Texture2D>, HashSet<Texture2D>)>> queue;
        private static AccessTools.FieldRef<Dictionary<Texture2D, Texture2D>> queueMasks;
        private static List<Action> begin;
        private static List<Func<Exception, Exception>> end;
        private static IReadOnlyCollection<string> sweepRoots;
        private static string digest, reason = "atlas baking not reached";
        private static bool postponing, begun;
        private static int pages, cached, failed, atOnce, early;
        private static long ticks, longest;

        internal static bool Waiting => waiting.Count > 0;

        private static string WarmFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "atlas-pages-warm.txt");

        public static void Install(Harmony h)
        {
            harmony = h;
            var manager = typeof(GlobalTextureAtlasManager);
            bake = AccessTools.DeclaredMethod(manager, nameof(GlobalTextureAtlasManager.BakeStaticAtlases));
            page = AccessTools.DeclaredMethod(typeof(StaticTextureAtlas), nameof(StaticTextureAtlas.Bake), new[] { typeof(bool) });
            stamp = AccessTools.DeclaredMethod(typeof(StaticTextureAtlas), "TryWriteSourceStamp");
            open = AccessTools.DeclaredMethod(AccessTools.TypeByName("Waylith.Rendering.TextureCacheStore"), "TryOpenKeyed");
            var tile = AccessTools.DeclaredMethod(manager, nameof(GlobalTextureAtlasManager.TryGetStaticTile));
            var sweep = AccessTools.DeclaredMethod(typeof(GpuTextureService), nameof(GpuTextureService.BeginSweepCache));
            var language = AccessTools.DeclaredMethod(typeof(LanguageDatabase), nameof(LanguageDatabase.SelectLanguage));
            var play = AccessTools.DeclaredMethod(typeof(Root_Play), nameof(Root_Play.Start));
            var update = AccessTools.DeclaredMethod(typeof(Root_Entry), nameof(Root_Entry.Update));
            var writes = AccessTools.DeclaredMethod(manager, "DrainCacheWrites", Type.EmptyTypes);
            var list = AccessTools.DeclaredField(manager, "staticTextureAtlases");
            var build = AccessTools.DeclaredField(manager, "buildQueue");
            var masks = AccessTools.DeclaredField(manager, "buildQueueMasks");
            if (new object[] { bake, page, stamp, open, tile, sweep, language, play, update, writes, list, build, masks }.Any(m => m == null))
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            var flush = AccessTools.FirstMethod(manager, m => m.Name.Contains("g__FlushBatch|"));
            if (!VersionCheck.Pattern(Feature, flush, code => VersionCheck.CallsExactly(code, FlushCalls), "bakes a page without using it"))
            {
                return;
            }
            atlases = AccessTools.StaticFieldRefAccess<List<StaticTextureAtlas>>(list);
            queue = AccessTools.StaticFieldRefAccess<Dictionary<TextureAtlasGroupKey, (List<Texture2D>, HashSet<Texture2D>)>>(build);
            queueMasks = AccessTools.StaticFieldRefAccess<Dictionary<Texture2D, Texture2D>>(masks);
            drainWrites = (Action)Delegate.CreateDelegate(typeof(Action), writes);
            harmony.InstallPatch(bake, prefix: new HarmonyMethod(typeof(AtlasesAtMenu), nameof(BeforeBake)) { priority = Priority.LowerThanNormal }, finalizer: new HarmonyMethod(typeof(AtlasesAtMenu), nameof(AfterBake)));
            harmony.InstallPatch(play, prefix: new HarmonyMethod(typeof(AtlasesAtMenu), nameof(BakeAll)) { priority = Priority.First });
            Temporary(page, nameof(BeforePage));
            Temporary(tile, nameof(BeforeTile));
            Temporary(sweep, nameof(BeforeSweep));
            Temporary(language, nameof(BakeAll));
            if (RLOMod.Running(Weathering) != null && AccessTools.TypeByName("Weathering.Sources.PrintFacts") is Type prints)
            {
                weatheringPages = AccessTools.DeclaredMethod(prints, "ReadPages");
            }
            if (weatheringPages != null)
            {
                Temporary(weatheringPages, nameof(BeforeTile));
            }
            MainMenu.UnpatchAfterStartup(bake);
            MainMenu.Then(() =>
            {
                if (waiting.Count == 0)
                {
                    RemoveTemporary();
                    return;
                }
                temporary.Add((update, AccessTools.Method(typeof(AtlasesAtMenu), nameof(AfterUpdate))));
                harmony.InstallPatch(update, postfix: new HarmonyMethod(typeof(AtlasesAtMenu), nameof(AfterUpdate)));
            });
            StartupPhaseFixes.Reports.Add(() => pages > 0 ? $"{Feature}: {pages} pages wait for the main menu" : $"{Feature}: baked while loading, {reason}");
        }

        private static void Temporary(MethodBase method, string prefix)
        {
            var patch = new HarmonyMethod(typeof(AtlasesAtMenu), prefix) { priority = Priority.First };
            harmony.InstallPatch(method, prefix: patch);
            temporary.Add((method, patch.method));
        }

        private static void RemoveTemporary()
        {
            if (DevSwitches.KeepStartupPatches)
            {
                return;
            }
            foreach (var (method, patch) in temporary)
            {
                harmony.Unpatch(method, patch);
            }
            temporary.Clear();
        }

        public static void Stop() => BakeAll();

        public static void BeforeBake()
        {
            BakeAll();
            if (MainMenu.Reached)
            {
                return;
            }
            try
            {
                digest = Digest();
                reason = WhyNot();
                if (reason != null)
                {
                    return;
                }
                var info = Harmony.GetPatchInfo(bake);
                begin = Calls<Action>(info.Prefixes);
                end = Calls<Func<Exception, Exception>>(info.Finalizers);
                MainMenu.KeepPatched(stamp);
                MainMenu.KeepPatched(open);
                AtlasPagePrefetch.Postponed = postponing = true;
            }
            catch (Exception e)
            {
                reason = e.Message;
                RLOLog.Warning($"{Feature}: {e}");
            }
        }

        private static List<T> Calls<T>(IEnumerable<Patch> patches) where T : Delegate =>
            patches.Where(p => p.owner == harmony.Id && Helpers.Contains(p.PatchMethod.DeclaringType)).Select(p => p.PatchMethod.CreateDelegate<T>()).ToList();

        private static string WhyNot()
        {
            if (!TextureResidency.OnDemand)
            {
                return "textures are uploaded right after it";
            }
            if (RLOMod.Running(Weathering) != null && weatheringPages == null)
            {
                return "Weathering reads the pages itself in a way that is not known";
            }
            if (!Fingerprint.OnlyOurs(page) || Harmony.GetPatchInfo(bake).Transpilers.Count > 0)
            {
                return "another mod changes how pages are baked";
            }
            return File.Exists(WarmFile) && File.ReadAllText(WarmFile) == digest ? null : "the last start did not load these same pages from the cache";
        }

        private static string Digest()
        {
            long sum = 0;
            var count = 0;
            var masks = queueMasks();
            foreach (var group in queue())
            {
                foreach (var texture in group.Value.Item1)
                {
                    masks.TryGetValue(texture, out var mask);
                    sum += GenText.StableStringHash($"{group.Key}|{Source(texture)}|{Source(mask)}");
                    count++;
                }
            }
            return $"{typeof(StaticTextureAtlas).Module.ModuleVersionId:N} {count} {sum:x}";
        }

        private static string Source(Texture2D texture)
        {
            if (texture == null)
            {
                return "none";
            }
            var path = AtlasBundleKeys.TryGet(texture, out var origin) ? origin : texture.CoreTexture?.SourcePath;
            if (!AtlasStamps.TryGet(path, out _, out var length, out var written) && path != null && new FileInfo(path) is { Exists: true } file)
            {
                length = file.Length;
                written = file.LastWriteTimeUtc.Ticks;
            }
            return $"{path ?? texture.name}|{length}|{written}|{texture.width}x{texture.height}";
        }

        public static Exception AfterBake(Exception __exception)
        {
            if (postponing)
            {
                AtlasPagePrefetch.Postponed = postponing = false;
            }
            else if (digest != null && !MainMenu.Reached)
            {
                Remember(__exception == null && atlases().Count > 0 && atlases().All(a => a.AdoptedFromCache));
            }
            return __exception;
        }

        private static void Remember(bool warm)
        {
            try
            {
                if (!warm)
                {
                    File.Delete(WarmFile);
                    return;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(WarmFile));
                File.WriteAllText(WarmFile, digest);
            }
            catch (Exception e)
            {
                RLOLog.Warning($"{Feature}: could not save whether the pages are in the cache: {e.Message}");
            }
        }

        public static bool BeforePage(StaticTextureAtlas __instance)
        {
            if (!postponing)
            {
                return true;
            }
            pages++;
            waiting.Enqueue((__instance, DevSwitches.Verify ? Sources(__instance) : null));
            return false;
        }

        private static string[] Sources(StaticTextureAtlas atlas) =>
            atlas.Members.Select(t => $"{Source(t)}|{t?.filterMode}|{t?.anisoLevel}|{t?.mipMapBias}").ToArray();

        public static void BeforeTile()
        {
            if (waiting.Count == 0)
            {
                return;
            }
            early++;
            if (UnityData.IsInMainThread)
            {
                BakeAll();
            }
        }

        public static bool BeforeSweep(IReadOnlyCollection<string> contentRoots)
        {
            if (waiting.Count == 0)
            {
                return true;
            }
            sweepRoots = contentRoots;
            return false;
        }

        public static void AfterUpdate()
        {
            if (waiting.Count == 0 || LongEventHandler.AnyEventNowOrWaiting)
            {
                return;
            }
            if (begun)
            {
                BakeNext(untilDrawn: RLOMod.Settings.memoryRelease && !DevSwitches.NoMemoryRelease);
            }
            else
            {
                Begin();
            }
        }

        public static void BakeAll()
        {
            AtlasPagePrefetch.Postponed = postponing = false;
            if (waiting.Count > 0 && !begun)
            {
                Begin();
            }
            while (waiting.Count > 0)
            {
                atOnce++;
                BakeNext(untilDrawn: false);
            }
        }

        private static void Begin()
        {
            begun = true;
            foreach (var step in begin)
            {
                try
                {
                    step();
                }
                catch (Exception e)
                {
                    RLOLog.Warning($"{Feature}: {e}");
                }
            }
        }

        private static void BakeNext(bool untilDrawn)
        {
            var (atlas, sources) = waiting.Dequeue();
            var started = Stopwatch.GetTimestamp();
            try
            {
                if (sources != null)
                {
                    Compare(atlas, sources);
                }
                atlas.Bake();
                if (atlas.AdoptedFromCache)
                {
                    cached++;
                    if (untilDrawn)
                    {
                        atlas.ColorTexture.CoreTexture.Evict();
                        atlas.MaskTexture?.CoreTexture.Evict();
                    }
                }
                else
                {
                    GlobalTextureAtlasManager.EvictAtlasSourceTextures();
                }
                GpuTextureService.RetireDeferredDisposalsAfterIdle();
            }
            catch (Exception e)
            {
                failed++;
                atlases().Remove(atlas);
                RLOLog.Error($"{Feature}: {atlas.groupKey}: {e}");
            }
            var spent = Stopwatch.GetTimestamp() - started;
            ticks += spent;
            longest = Math.Max(longest, spent);
            if (waiting.Count == 0)
            {
                Finish();
            }
        }

        private static void Compare(StaticTextureAtlas atlas, string[] before)
        {
            var now = Sources(atlas);
            for (var i = 0; i < Math.Max(now.Length, before.Length); i++)
            {
                if (now.ElementAtOrDefault(i) != before.ElementAtOrDefault(i))
                {
                    mismatches.Report($"{atlas.groupKey}, source {i} was {before.ElementAtOrDefault(i)}, now {now.ElementAtOrDefault(i)}");
                }
            }
        }

        private static void Finish()
        {
            try
            {
                foreach (var step in end)
                {
                    step(null);
                }
                Remember(cached == pages);
                drainWrites();
                if (sweepRoots != null)
                {
                    GpuTextureService.BeginSweepCache(sweepRoots);
                }
                RemoveTemporary();
                if (!DevSwitches.KeepStartupPatches)
                {
                    MainMenu.Unpatch(stamp);
                    MainMenu.Unpatch(open);
                }
            }
            catch (Exception e)
            {
                RLOLog.Error($"{Feature}: {e}");
            }
            if (DevSwitches.Verify && cached < pages)
            {
                mismatches.Report($"{pages - cached} of {pages} pages were not in the cache, although the last start loaded them from it");
            }
            RLOLog.Detail($"{Feature}: {pages} pages in {StartupPhaseFixes.Seconds(ticks):F2} s (longest {StartupPhaseFixes.Seconds(longest) * 1000:F0} ms), {pages - atOnce} one per frame and {atOnce} at once, {cached} from the cache, {failed} failed, {early} tile lookups came before they were done"
                + (DevSwitches.Verify ? $", {mismatches}" : "") + (RLOMod.Settings.startupReport ? "\n" + AtlasMisses.Stats() : ""));
        }
    }
}
#endif

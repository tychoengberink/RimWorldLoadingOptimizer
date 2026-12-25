#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime;
using System.Threading;
using HarmonyLib;
using Verse;
using Waylith.Rendering;
using Waylith.Utils;

namespace RimWorldLoadingOptimizer
{
    public static class MemoryRelease
    {
        public const string Feature = "Free memory at the main menu";

        private static readonly List<(string name, Func<string> release)> first = new List<(string, Func<string>)>();
        private static readonly List<(string name, Func<string> release)> last = new List<(string, Func<string>)>();
        private static Lock registryGate;
        private static List<System.WeakReference<Texture>> registry;
        private static Func<GpuTextureAllocation, bool, bool> mayEvict;
        private static Func<Texture, bool> evict;
        private static Func<GpuTextureAllocation, bool> pinned, movable;

        public static void Install(Harmony harmony)
        {
            var residency = typeof(TextureResidency);
            registryGate = AccessTools.DeclaredField(residency, "Gate")?.GetValue(null) as Lock;
            registry = AccessTools.DeclaredField(residency, "Registry")?.GetValue(null) as List<System.WeakReference<Texture>>;
            mayEvict = AccessTools.DeclaredMethod(residency, "MayEvict", new[] { typeof(GpuTextureAllocation), typeof(bool) })?.CreateDelegate<Func<GpuTextureAllocation, bool, bool>>();
            evict = AccessTools.DeclaredMethod(typeof(Texture), "TryEvictForResidency")?.CreateDelegate<Func<Texture, bool>>();
            first.Add(("folder listings", () =>
            {
                ResourceFiles.ForgetListings();
                return null;
            }));
            first.Add(("own lookup tables", OwnTables));
            first.Add(("unused space in item filters", TrimFilters));
            if (BundleBlocks.Ready())
            {
                first.Add(("unpacked asset bundle blocks", BundleBlocks.Release));
            }
            if (TextureShelf.Ready(harmony))
            {
                first.Add(("copies of made textures", TextureShelf.Release));
                last.Add(("copies of textures made at the menu", TextureShelf.Release));
                pinned = AccessTools.DeclaredMethod(residency, "IsPinned")?.CreateDelegate<Func<GpuTextureAllocation, bool>>();
                movable = AccessTools.DeclaredPropertyGetter(typeof(GpuTextureAllocation), "Movable")?.CreateDelegate<Func<GpuTextureAllocation, bool>>();
                if (registryGate == null || registry == null || mayEvict == null || evict == null || pinned == null || movable == null)
                {
                    VersionCheck.Skip(Feature, "the engine's list of textures has a different form; textures nothing draws stay on the graphics card");
                }
                else
                {
                    last.Add(("textures not drawn now", NotDrawn));
                }
            }
            MainMenu.Then(() => MainMenu.Frame += AtMenu);
            MainMenu.GameStarting += () => LongEventHandler.ExecuteWhenFinished(BeforeGame);
        }

        private static void AtMenu()
        {
            MainMenu.Frame -= AtMenu;
            MainMenu.Frame += WhenIdle;
            Run(first);
        }

        private static void WhenIdle()
        {
            if (MainMenu.FrameTasks == 1 && !AtlasesAtMenu.Waiting && !HarmonyBatch.Compiling && !LongEventHandler.AnyEventNowOrWaiting)
            {
                MainMenu.Frame -= WhenIdle;
                Run(last);
            }
        }

        private static void BeforeGame()
        {
            MainMenu.Frame -= AtMenu;
            MainMenu.Frame -= WhenIdle;
            first.AddRange(last);
            last.Clear();
            if (first.Count > 0)
            {
                Run(first);
            }
        }

        private static void Run(List<(string name, Func<string> release)> steps)
        {
            var watch = Stopwatch.StartNew();
            var before = Used();
            var report = new List<string>();
            foreach (var (name, release) in steps)
            {
                try
                {
                    var result = release();
                    report.Add(result == null ? name : $"{name} ({result})");
                }
                catch (Exception e)
                {
                    RLOLog.Warning($"{Feature}: {name}: {e}");
                }
            }
            steps.Clear();
            var released = watch.ElapsedMilliseconds;
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);
            RLOLog.Detail($"{Feature}: managed memory {before >> 20} -> {Used() >> 20} MB, {released} ms to let go of {string.Join(", ", report)}, {watch.ElapsedMilliseconds - released} ms to collect");
        }

        private static long Used() => GC.GetGCMemoryInfo(GCKind.Any).TotalCommittedBytes;

        private static string OwnTables()
        {
            ModTypes.Release();
            TypeNameIndex.Release();
            IlScan.Release();
            ShadowedUploads.Release();
            LanguagePackages.Release();
            ThinkKeys.Trim();
            return null;
        }

        private static string TrimFilters()
        {
            var allowed = AccessTools.FieldRefAccess<ThingFilter, HashSet<ThingDef>>("allowedDefs");
            var buildings = DefDatabase<ThingDef>.AllDefsListForReading.Where(def => def.building != null).Select(def => def.building).ToList();
            var filters = DefDatabase<RecipeDef>.AllDefsListForReading.Select(recipe => recipe.defaultIngredientFilter)
                .Concat(buildings.Select(building => building.fixedStorageSettings?.filter))
                .Concat(buildings.Select(building => building.defaultStorageSettings?.filter));
            foreach (var filter in filters)
            {
                if (filter != null)
                {
                    allowed(filter)?.TrimExcess();
                }
            }
            return null;
        }

        private static string NotDrawn()
        {
            if (!TextureResidency.OnDemand)
            {
                return "kept, this computer does not load textures on demand";
            }
            var textures = new List<Texture>();
            using (registryGate.EnterScope())
            {
                foreach (var entry in registry)
                {
                    if (entry.TryGetTarget(out var texture) && texture is Texture2D { GpuResource: { IsDisposed: false } gpu } picture
                        && !pinned(gpu) && movable(gpu) && StoredTextures.CanComeBack(picture)
                        && mayEvict(gpu, false))
                    {
                        textures.Add(texture);
                    }
                }
            }
            var evicted = textures.Count(evict);
            GpuTextureService.RetireDeferredDisposalsAfterIdle();
            return $"{evicted} of {textures.Count}";
        }
    }
}
#endif

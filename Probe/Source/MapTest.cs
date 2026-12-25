using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using Waylith.Rendering;
using Texture2D = UnityEngine.Texture2D;
using RenderTexture = UnityEngine.RenderTexture;

namespace MenuProbe
{
    public class MapTest : MonoBehaviour
    {
        private static string Out => Path.Combine(GenFilePaths.SaveDataFolderPath, "maptest");
        private int step, ticks, wait;
        private float since = -1;
        private RenderTexture small, wide;
        private Texture2D smallRead, wideRead;

        private static void Say(string text) => Log.Message("[MapTest] " + text);

        private void LateUpdate()
        {
            if (LongEventHandler.AnyEventNowOrWaiting) { since = -1; return; }
            if (since < 0) since = Time.realtimeSinceStartup;
            var here = Time.realtimeSinceStartup - since;
            try
            {
                switch (step)
                {
                    case 0 when Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && here > 3:
                        Say("went straight into a map");
                        Prepare();
                        Step(2);
                        break;
                    case 0 when Current.ProgramState == ProgramState.Entry && here > Delay:
                        Prepare();
                        Step(1);
                        TextureTest.Run();
                        MenuPictures("menu-start");
                        if (Environment.GetEnvironmentVariable("MAPTEST_TEXTURES") != "0") Textures("textures");
                        Filters("filters-menu");
                        break;
                    case 1:
                        Step(2);
                        Say("starting a map, depth picture " + Engine("WaterDepthOutput"));
                        LongEventHandler.QueueLongEvent(() =>
                        {
                            Rand.PushState(20261225);
                            UnityEngine.Random.InitState(20261225);
                            Root_Play.SetupForQuickTestPlay();
                            Rand.PopState();
                            PageUtility.InitGameStart();
                        }, "GeneratingMap", true, GameAndMapInitExceptionHandlers.ErrorWhileGeneratingMap);
                        break;
                    case 2 when Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && here > 3:
                        Say($"map {Find.CurrentMap.Size} with {Find.CurrentMap.listerThings.AllThings.Count} things, {Find.CurrentMap.mapPawns.FreeColonistsCount} colonists");
                        Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                        foreach (var c in GenRadial.RadialCellsAround(Pool, 11f, true)) { foreach (var t in c.GetThingList(Find.CurrentMap).ToList()) if (!(t is Pawn) && !t.Destroyed && t.def.destroyable) t.Destroy(); Find.CurrentMap.terrainGrid.SetTerrain(c, TerrainDef.Named(c.DistanceTo(Pool) < 6f ? "WaterDeep" : "WaterShallow")); }
                        Shots("new");
                        Step(3);
                        break;
                    case 3:
                        Tick(3000, "played");
                        break;
                    case 4:
                        Bills();
                        Filters("filters-map");
                        Say("saving");
                        GameDataSaveLoader.SaveGame("maptest");
                        Say("saved " + new FileInfo(GenFilePaths.FilePathForSavedGame("maptest")).Length + " bytes");
                        GameDataSaveLoader.LoadGame(File.Exists(GenFilePaths.FilePathForSavedGame("fixed")) ? "fixed" : "maptest");
                        Step(5);
                        break;
                    case 5 when Current.ProgramState == ProgramState.Playing && Find.CurrentMap != null && here > 3 && ++wait > 30:
                        Say($"loaded again with {Find.CurrentMap.listerThings.AllThings.Count} things");
                        Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
                        Shots("loaded");
                        ticks = 0;
                        Step(6);
                        break;
                    case 6:
                        Tick(1500, "played-on");
                        break;
                    case 7:
                        GenScene.GoToMainMenu();
                        Step(8);
                        break;
                    case 8 when Current.ProgramState == ProgramState.Entry && here > 10:
                        Say("back at the main menu");
                        Filters("filters-end");
                        MenuPictures("menu-end");
                        if (Environment.GetEnvironmentVariable("MAPTEST_TEXTURES") != "0") Textures("textures-end");
                        Say("done");
                        Step(9);
                        break;
                    case 9:
                        Step(10);
                        Root.Shutdown();
                        break;
                }
            }
            catch (Exception e)
            {
                Log.Error("[MapTest] step " + step + ": " + e);
                Step(step + 1);
            }
        }

        private static readonly IntVec3 Pool = new IntVec3(60, 0, 60);
        private static float Delay => float.TryParse(Environment.GetEnvironmentVariable("MAPTEST_DELAY"), out var seconds) ? seconds : 25;

        private void Prepare()
        {
            Directory.CreateDirectory(Out);
            small = new RenderTexture(64, 64, 24); small.Create();
            smallRead = new Texture2D(64, 64, TextureFormat.RGBA32, false);
            wide = new RenderTexture(1600, 1000, 24); wide.Create();
            wideRead = new Texture2D(1600, 1000, TextureFormat.RGBA32, false);
        }

        private void Step(int next) { step = next; since = -1; }

        private void Tick(int total, string name)
        {
            for (var i = 0; i < 25 && ticks < total; i++, ticks++) Find.TickManager.DoSingleTick();
            Find.TickManager.CurTimeSpeed = TimeSpeed.Paused;
            if (ticks < total) return;
            Say($"{total} ticks done, {Find.CurrentMap.listerThings.AllThings.Count} things, {Find.CurrentMap.mapPawns.AllPawnsSpawned.Count} pawns, jobs: " + string.Join(", ", Find.CurrentMap.mapPawns.FreeColonists.Select(p => p.CurJobDef?.defName)));
            Shots(name);
            Step(step + 1);
        }

        private byte[] Read(RenderTexture from, Texture2D into)
        {
            var old = RenderTexture.active;
            RenderTexture.active = from;
            into.ReadPixels(new Rect(0, 0, from.width, from.height), 0, 0);
            RenderTexture.active = old;
            return into.GetRawTextureData();
        }

        private void Shots(string name)
        {
            var driver = Find.CameraDriver;
            var pawns = Find.CurrentMap.mapPawns.FreeColonists;
            var center = Find.CurrentMap.listerThings.AllThings.Where(t => t.def.defName == "WoodLog" && !t.Fogged()).Select(t => t.Position).OrderBy(c => c.x).ThenBy(c => c.z).FirstOrFallback(Find.CurrentMap.Center);
            var map = Find.CurrentMap;
            var water = Pool;
            Say($"water at {water}: {water.GetTerrain(map).defName}, {map.AllCells.Count(c => c.GetTerrain(map).IsWater)} water cells, depth picture {Engine("WaterDepthOutput")}");
            foreach (var (tag, size, at) in new[] { ("near", 14f, center), ("far", 40f, center), ("water", 14f, water) })
            {
                driver.SetRootPosAndSize(at.ToVector3Shifted(), size);
                driver.Update();
                AccessTools.Field(typeof(CameraDriver), "lastViewRectGetFrame").SetValue(null, -1);
                Find.CurrentMap.MapUpdate();
                var camera = Find.Camera;
                var target = camera.targetTexture;
                camera.targetTexture = wide;
                camera.Render();
                camera.targetTexture = target;
                Read(wide, wideRead);
                wideRead.Apply();
                File.WriteAllBytes(Path.Combine(Out, $"{name}-{tag}.png"), wideRead.EncodeToPNG());
            }
            var n = 0;
            foreach (var pawn in pawns.Take(3))
            {
                var portrait = PortraitsCache.Get(pawn, new Vector2(256, 256), Rot4.South);
                var read = new Texture2D(portrait.width, portrait.height, TextureFormat.RGBA32, false);
                Read(portrait, read);
                read.Apply();
                File.WriteAllBytes(Path.Combine(Out, $"{name}-pawn{++n}.png"), read.EncodeToPNG());
            }
            Say("pictures " + name);
        }

        private static string Engine(string name)
        {
            var residency = AccessTools.TypeByName("Waylith.Rendering.TextureResidency");
            var registry = (List<System.WeakReference<Waylith.Rendering.Texture>>)AccessTools.Field(residency, "Registry").GetValue(null);
            return string.Join(", ", registry.ToArray().Select(e => e.TryGetTarget(out var t) ? t : null).Where(t => t != null && t.Name == name)
                .Select(t => t.GpuResource == null ? "NOT ON THE GRAPHICS CARD" : t.GpuResource.IsDisposed ? "DISPOSED" : "alive").DefaultIfEmpty("not made yet"));
        }

        private static readonly MethodInfo evict = AccessTools.Method(typeof(Waylith.Rendering.Texture), "TryEvictForResidency");

        private static readonly string[] menuNames = { "GameTitle", "Highlight", "LudeonLogoSmall", "MenuBG", "Phoebe", "Randy", "Cassandra", "ExpansionIcon", "RimWorldLogo", "BGPlanet" };

        private void MenuPictures(string name)
        {
            Directory.CreateDirectory(Path.Combine(Out, name));
            var number = 0;
            foreach (var texture in Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t != null && t.CoreTexture != null && t.width > 0 && menuNames.Any(n => t.name.StartsWith(n))).ToList())
            {
                var full = new RenderTexture(texture.width, texture.height, 0); full.Create();
                var read = new Texture2D(texture.width, texture.height, TextureFormat.RGBA32, false);
                var old = RenderTexture.active;
                RenderTexture.active = full;
                GL.Clear(true, true, new Color(1f, 0f, 1f, 1f));
                UnityEngine.Graphics.Blit(texture, full);
                Read(full, read);
                RenderTexture.active = old;
                File.WriteAllBytes(Path.Combine(Out, name, $"{texture.name}-{texture.width}x{texture.height}-{number++}.png"), read.EncodeToPNG());
                UnityEngine.Object.Destroy(read); UnityEngine.Object.Destroy(full);
            }
            Say($"{name}: {number} pictures");
        }

        private void Textures(string name)
        {
            var start = Time.realtimeSinceStartup;
            var all = Resources.FindObjectsOfTypeAll<Texture2D>().Where(t => t != null && t.CoreTexture != null && t.width > 0 && t != smallRead && t != wideRead).ToList();
            using var pixels = new BinaryWriter(File.Create(Path.Combine(Out, name + ".bin")));
            using var index = new StreamWriter(Path.Combine(Out, name + ".txt"));
            int done = 0, failed = 0;
            foreach (var texture in all)
            {
                var core = texture.CoreTexture;
                var resident = core.GpuResource != null;
                byte[] read = null;
                try
                {
                    RenderTexture.active = small;
                    GL.Clear(true, true, new Color(1f, 0f, 1f, 1f));
                    UnityEngine.Graphics.Blit(texture, small);
                    read = Read(small, smallRead);
                }
                catch (Exception e) { if (failed++ < 5) Log.Warning("[MapTest] " + texture.name + ": " + e); }
                index.WriteLine($"{texture.name}\t{texture.width}x{texture.height}\t{texture.mipmapCount}\t{texture.format}\t{(texture.isReadable ? "r" : "-")}\t{texture.filterMode}/{texture.wrapMode}/{texture.anisoLevel}\t{(core.SourcePath != null ? "file" : core.CacheKey != null ? "key" : "made")}\t{(read == null ? "failed" : "ok")}");
                pixels.Write(read ?? new byte[64 * 64 * 4]);
                if (!resident) evict.Invoke(core, null);
                if (++done % 256 == 0) GpuTextureService.RetireDeferredDisposalsAfterIdle();
            }
            RenderTexture.active = null;
            Say($"{name}: {all.Count} textures, {failed} failed, {Time.realtimeSinceStartup - start:F0} s");
        }

        private static readonly AccessTools.FieldRef<ThingFilter, HashSet<ThingDef>> allowed = AccessTools.FieldRefAccess<ThingFilter, HashSet<ThingDef>>("allowedDefs");

        private static string Line(ThingFilter filter) => filter == null ? "none" : string.Join(",", (allowed(filter) ?? new HashSet<ThingDef>()).Select(d => d.defName).OrderBy(d => d, StringComparer.Ordinal)).GetHashCodeStable() + " " + allowed(filter)?.Count + " " + filter.Summary;

        private static void Filters(string name)
        {
            using var file = new StreamWriter(Path.Combine(Out, name + ".txt"));
            foreach (var r in DefDatabase<RecipeDef>.AllDefsListForReading.OrderBy(r => r.defName, StringComparer.Ordinal))
            {
                file.WriteLine($"{r.defName}\t{Line(r.defaultIngredientFilter)}\t{Line(r.fixedIngredientFilter)}\t{string.Join(";", r.ingredients?.Select(i => Line(i.filter)) ?? Array.Empty<string>())}");
            }
            foreach (var d in DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.building != null).OrderBy(d => d.defName, StringComparer.Ordinal))
            {
                file.WriteLine($"{d.defName}\t{Line(d.building.fixedStorageSettings?.filter)}\t{Line(d.building.defaultStorageSettings?.filter)}");
            }
        }

        private static void Bills()
        {
            var changed = 0;
            foreach (var recipe in DefDatabase<RecipeDef>.AllDefsListForReading.Where(r => r.defaultIngredientFilter != null))
            {
                try
                {
                    var bill = recipe.MakeNewBill();
                    if (bill.ingredientFilter == null) continue;
                    var before = allowed(recipe.defaultIngredientFilter).Count;
                    bill.ingredientFilter.SetDisallowAll();
                    bill.ingredientFilter.SetAllow(ThingDefOf.Steel, true);
                    if (allowed(recipe.defaultIngredientFilter).Count != before) Log.Error("[MapTest] a bill changed its recipe " + recipe.defName);
                    changed++;
                }
                catch (Exception e) { Log.Warning("[MapTest] bill " + recipe.defName + ": " + e.Message); }
            }
            var stores = 0;
            foreach (var def in DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.building?.defaultStorageSettings?.filter != null))
            {
                var settings = new StorageSettings();
                settings.CopyFrom(def.building.defaultStorageSettings);
                settings.filter.SetDisallowAll();
                stores++;
            }
            Say($"{changed} bills and {stores} storages changed");
        }
    }

    internal static class Stable
    {
        public static string GetHashCodeStable(this string text)
        {
            var hash = 14695981039346656037UL;
            foreach (var c in text) hash = (hash ^ c) * 1099511628211UL;
            return hash.ToString("x");
        }
    }
}

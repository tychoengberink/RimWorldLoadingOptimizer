using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class Compatibility
    {
        public sealed class Support
        {
            public string Id;
            public string Name;
            public string Type;
            public string Feature;
            public string Description;
            public Func<bool> Listed = () => true;
            // The separate optimizations of this mod, each with its own switch below the mod; empty when there is only one.
            public Fix[] Fixes = new Fix[0];
        }

        public sealed class Fix
        {
            public string Id;
            public string Name;
            public string Description;
        }

        public static readonly Support[] Supports =
        {
#if !RW17
            new Support { Id = "meleeanimation", Name = "Melee Animation", Description = "Index for Melee Animation's retexture scan.", Type = "AM.Retexture.RetextureUtility", Feature = "Melee Animation retexture scan index" },
#endif
            new Support { Id = "vehicles", Name = "Vehicle Framework", Description = "Routes Vehicle Framework's pattern texture lookups through RimWorld Loading Optimizer's texture index.", Type = "Vehicles.PatternDef", Feature = "Vehicle Framework pattern lookups", Fixes = new[]
            {
                new Fix { Id = "lookups", Name = "Pattern texture lookups", Description = "Routes Vehicle Framework's pattern texture lookups through RimWorld Loading Optimizer's texture index." },
#if RW17
                new Fix { Id = "decodes", Name = "Pattern textures", Description = "Vehicle Framework rotates the textures of every paint pattern while the game loads. With this, each pattern gets its textures at the main menu, one pattern per frame, or earlier if a vehicle already uses it. Same textures." },
#endif
            } },
            new Support { Id = "lunar", Name = "Lunar", Description = "Faster Lunar inlining fixer and patch conflict check.", Type = "LunarFramework.Patching.HarmonyInliningFixer", Feature = "Lunar inlining fixer", Fixes = new[]
            {
                new Fix { Id = "inlining", Name = "Inlining fixer", Description = "Faster Lunar inlining fixer." },
                new Fix { Id = "conflicts", Name = "Patch conflict check", Description = "Faster Lunar patch conflict check." },
            } },
            new Support { Id = "whatsthatmod", Name = "What's That Mod", Description = "Precomputed patch scan for What's That Mod.", Type = "WhatsThatMod.ModCore", Feature = "What's That Mod patch scan" },
            new Support { Id = "childrenwearanything", Name = "Children Wear Anything", Description = "Routes Children Wear Anything's texture lookups through RimWorld Loading Optimizer's texture index.", Type = "ChildClothingUnrestricted.TextureRouting.TexturePathResolver", Feature = "Texture lookup index" },
            new Support { Id = "steppingstones", Name = "Research Reinvented: Stepping Stones", Description = "Indexed recipe-user lookups for Stepping Stones.", Type = "PeteTimesSix.ResearchReinvented_SteppingStones.PreregRebuilders.PreregRebuilder", Feature = "Research Reinvented: Stepping Stones recipe users" },
            new Support { Id = "loadingprogress", Name = "Loading Progress", Description = "Installs the fixes above before Loading Progress runs the static constructors.", Type = "ilyvion.LoadingProgress.StaticConstructorOnStartupUtilityReplacement" },
            new Support { Id = "missilegirl", Name = "Missile Girl", Description = "Missile Girl's own cache loader reads its cache straight into the def document instead of copying every def, and writes a new cache on a background thread.", Type = "Gagarin.CachedDefHelper", Feature = "Faster Missile Girl cache load", Fixes = new[]
            {
                new Fix { Id = "load", Name = "Load the cache straight into the def document", Description = "Missile Girl's own cache loader reads its cache straight into the def document instead of copying every def, and skips an unused second read of the cache file. Needs \"Reuse parsed patch files\"." },
#if RW17
                new Fix { Id = "threads", Name = "Read the cache on several threads", Description = "Reads Missile Girl's cache file into the def document on several threads. Needs the cache load above." },
#endif
                new Fix { Id = "write", Name = "Write a new cache in the background", Description = "When Missile Girl writes a new cache, it is written on a background thread instead of on the loading thread. Needs \"Faster def loading\" and \"Reuse parsed patch files\"." },
                new Fix { Id = "readahead", Name = "Read the cache files ahead", Description = "Reads Missile Girl's cache files from disk on a background thread when the mod list is unchanged, so they are in the file cache when Missile Girl opens them. Needs \"Reuse parsed patch files\"." },
#if RW17
                new Fix { Id = "keep", Name = "Keep a rebuilt cache usable", Description = "When Missile Girl rebuilds its XML cache (for example after a mod or game update), it deletes its own mod list file and keeps hashes of files that are no longer loaded, so the next start is slow again. After a rebuild, write the mod list again and drop those hashes with Missile Girl's own functions. Missile Girl still checks every file on the next start. This works around a Missile Girl issue. Needs \"Reuse parsed patch files\"." },
#endif
            } },
            new Support { Id = "graphicssettings", Name = "Graphics Settings+", Description = "Hands Graphics Settings+'s own DDS loader file bytes that were read ahead in memory (otherwise only the file cache is warmed).", Type = "GraphicSetter.DDSLoader", Feature = "Graphics Settings+ texture buffers (falls back to read-ahead)" },
            new Support { Id = "combatai", Name = "CombatAI", Description = "Faster CombatAI label scan; also moves its label patches to the main thread.", Type = "CombatAI.Patches.LabelSuppressor_Patch", Feature = "CombatAI label scan" },
#if RW17
            new Support { Id = "giddyup", Name = "Giddy-Up 2", Description = "Remembers Giddy-Up's rider draw offsets between starts, keyed on the exact texture content, instead of reading every animal texture back from the graphics card on every start.", Type = "GiddyUp.TextureUtility", Feature = GiddyUpOffsets.Feature },
            new Support { Id = "miningoutpost", Name = "Worksites Expanded", Description = "Answers Worksites Expanded's tome-trader check directly while no game is loaded, where the original check can only fail with an error that is caught, tens of thousands of times per start.", Type = "MiningOutpost.Loot.LootRarity", Feature = WorksitesTraders.Feature },
            new Support { Id = "vanillatrading", Name = "Vanilla Trading Expanded", Description = "While Vanilla Trading Expanded sorts tradeable items at startup, its product check and RimWorld's market value recipe check loop over the one recipe that can match, from an index, instead of over every recipe for every item.", Type = "VanillaTradingExpanded.Utils", Feature = RecipeScans.TradingFeature },
            new Support { Id = "tdfindlib", Name = "TD Find Lib", Description = "While TD Find Lib's startup code runs, the recipe users it reads come from an index of the ThingDef recipe lists, in the same order, instead of a scan of every ThingDef per recipe.", Type = "TD_Find_Lib.ModStartup", Feature = RecipeScans.FindFeature },
            new Support { Id = "cherrypicker", Name = "Cherry Picker", Description = "Runs the last part of Cherry Picker's startup code, where it removes the picked defs, right after its class is initialized instead of while it is still being initialized, where every read of the class's own fields takes a slower path; same code, same order, nothing else runs in between.", Type = "CherryPicker.CherryPickerUtility", Feature = CherryPickerSetup.Feature },
            new Support { Id = "uirethemedloading", Name = "UI Rethemed - Loading Screen", Description = "This mod paints the pictures of its in-game loading screen and reads the icon of every active mod while the game starts, so the first map load does not have to. That now happens at the main menu, over several frames. Anything not made yet when a game is loaded is made by the mod itself when it draws it, as it always could.", Type = "UIRethemed.LoadingScreen.StartupWarmUp", Feature = LoadingScreenPictures.Feature },
            new Support { Id = "performanceoptimizer", Name = "Performance Optimizer", Description = "Performance Optimizer reads the code of every mod on a background thread while the game loads, which slows the rest of the start. That scan now starts at the main menu; Performance Optimizer already applied its result only after the menu.", Type = "PerformanceOptimizer.Optimization_FasterGetCompReplacement", Feature = PerformanceOptimizerScan.Feature },
            new Support { Id = "psycastsynergies", Name = "Psycast Synergies", Description = "Psycast Synergies writes its field manual and skill report as HTML files in the Config folder at every start. That now happens at the main menu, right after it appears.", Type = "PsycastSynergies.ManualReport", Feature = PsycastReports.Feature },
            new Support { Id = "unlimitedreborn", Name = "Un-Limited Reborn", Description = "Until its settings are saved once, Un-Limited Reborn reads every def file of every mod again at each start to find stat defs. A background thread now checks those files ahead and Un-Limited Reborn reads only the ones that contain a stat def.", Type = "UnlimitedReborn.RebornMod", Feature = UnlimitedReborn.Feature },
            new Support { Id = "alienworlds", Name = "Alien Worlds Framework", Description = "Reuses the Worldbuilder preset images Alien Worlds Framework wrote last start when their source textures are unchanged, instead of rendering and encoding them again.", Type = "AlienWorlds.WorldbuilderCompat", Feature = AlienWorldsPresets.Feature },
#endif
            new Support { Id = "avmechanoidskins", Name = "AV Mechanoid Skins", Description = "Faster texture checks for AV Mechanoid Skins.", Type = "AV_MechanoidSkins.MechSkinManager", Feature = "AV Mechanoid Skins texture checks" },
        };

        private static readonly string[] Optimizers = { "Faster Game Loading", "Performance Optimizer", "Yet another Optimizer", "WOWGAG's Performance Patch", "RocketMan", "Performance Fish", "Hyperdrive", "RimThreaded", "Performance Esmolas", "Image Opt" };

        public static bool LazyTextures;

        public static bool Prepatcher => RLOMod.Running("zetrith.prepatcher") != null
            || AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "RimWorldWaylith.PrepatcherCompat");

        private static List<Support> present;
        private static List<string> alongside;

        public static void Detect(RLOSettings settings)
        {
            present = Supports.Where(s => settings.Supports(s.Id) && s.Listed() && (ModTypes.Find(s.Type) != null || AccessTools.TypeByName(s.Type) != null)).ToList();
            MainMenu.Then(LogSupport);
        }

        private static void LogSupport()
        {
            var supported = ExtraSupport().ToList();
            RLOLog.Detail($"extra support for {supported.Count} mods: {(supported.Count == 0 ? "none" : string.Join(", ", supported))}");
            var others = Alongside().ToList();
            RLOLog.Detail($"running alongside {others.Count} other optimizers: {(others.Count == 0 ? "none" : string.Join(", ", others))}");
        }

        public static IEnumerable<string> ExtraSupport()
        {
            if (present == null)
            {
                return Enumerable.Empty<string>();
            }
            List<string> changed;
            lock (Fingerprint.Changed)
            {
                changed = Fingerprint.Changed.ToList();
            }
            return present.Where(s => s.Feature == null || !changed.Contains(s.Feature)).Select(s => s.Name);
        }

        public static IEnumerable<string> Alongside()
        {
            if (alongside == null)
            {
                alongside = LoadedModManager.RunningModsListForReading
                    .Where(m => m.Name != null && !m.PackageIdPlayerFacing.Equals(RLOMod.PackageId, StringComparison.OrdinalIgnoreCase)
                        && Optimizers.Any(w => m.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0))
                    .Select(m => m.Name)
                    .Distinct()
                    .ToList();
            }
            return alongside;
        }
    }
}

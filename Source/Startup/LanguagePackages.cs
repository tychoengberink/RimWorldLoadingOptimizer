#if RW17
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class LanguagePackages
    {
        private const string Feature = "translation package check";
        private static LoadedLanguage complete;

        public static void Release() => complete = null;
        private static int packages, skipped;
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);

        public static void Install(Harmony harmony)
        {
            var target = AccessTools.Method(typeof(LoadedLanguage), "EnsureAllDefTypesHaveDefInjectionPackage");
            if (!VersionCheck.Pattern(Feature, target, code => VersionCheck.Calls(code, AccessTools.Method(typeof(GenDefDatabase), nameof(GenDefDatabase.AllDefTypesWithDatabases))) == 1
                && VersionCheck.Calls(code, AccessTools.Method(typeof(List<DefInjectionPackage>), nameof(List<DefInjectionPackage>.Add))) == 1, "adds a package for each def type that has none"))
            {
                return;
            }
            harmony.InstallPatch(target, prefix: new HarmonyMethod(typeof(LanguagePackages), nameof(Prefix)) { priority = Priority.Last },
                postfix: new HarmonyMethod(typeof(LanguagePackages), nameof(Postfix)) { priority = Priority.First });
            MainMenu.UnpatchAfterStartup(target);
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {skipped} repeated checks skipped" + (DevSwitches.Verify ? $", {mismatches.Count} verify mismatches" : ""));
        }

        public static bool Prefix(LoadedLanguage __instance)
        {
            if (complete != __instance || __instance.defInjections.Count < packages)
            {
                return true;
            }
            if (DevSwitches.Verify && GenDefDatabase.AllDefTypesWithDatabases().Any(type => !__instance.defInjections.Any(p => p.defType == type)))
            {
                mismatches.Report(__instance.folderName);
                return true;
            }
            skipped++;
            return false;
        }

        public static void Postfix(LoadedLanguage __instance, bool __runOriginal)
        {
            if (__runOriginal)
            {
                complete = __instance;
                packages = __instance.defInjections.Count;
            }
        }
    }
}
#endif

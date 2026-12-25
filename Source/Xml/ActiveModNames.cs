#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class ActiveModNames
    {
        public const string Feature = "Active mod name checks while patching";
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static HashSet<string> names;
        private static Fingerprint.Guard guard;
        private static int answered;

        public static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(ModLister), nameof(ModLister.HasActiveModWithName));
            guard = new Fingerprint.Guard(method);
            harmony.InstallPatch(method, prefix: new HarmonyMethod(typeof(ActiveModNames), nameof(Prefix)), postfix: new HarmonyMethod(typeof(ActiveModNames), nameof(Postfix)));
            harmony.InstallPatch(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches)),
                prefix: new HarmonyMethod(typeof(ActiveModNames), nameof(Begin)), finalizer: new HarmonyMethod(typeof(ActiveModNames), nameof(End)));
            MainMenu.UnpatchAfterStartup(method);
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {answered:N0} answered from a set");
        }

        public static void Begin()
        {
            if (guard.Ours)
            {
                names = new HashSet<string>(ModLister.AllInstalledMods.Where(m => m.Active).Select(m => m.Name), StringComparer.Ordinal);
            }
        }

        public static void End() => names = null;

        public static bool Prefix(string name, ref bool __result, out bool __state)
        {
            var known = names;
            __state = known != null;
            if (known == null)
            {
                return true;
            }
            answered++;
            __result = known.Contains(name);
            return DevSwitches.Verify;
        }

        public static void Postfix(string name, bool __result, bool __state)
        {
            if (DevSwitches.Verify && __state && names != null && __result != names.Contains(name))
            {
                mismatches.Report(name);
            }
        }
    }
}
#endif

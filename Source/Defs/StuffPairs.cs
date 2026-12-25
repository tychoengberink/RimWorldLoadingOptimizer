#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class StuffPairs
    {
        public const string Feature = "Apparel and weapon materials";
        private static readonly MethodInfo allDefs = AccessTools.PropertyGetter(typeof(DefDatabase<ThingDef>), nameof(DefDatabase<ThingDef>.AllDefs));
        [ThreadStatic] private static List<ThingDef> stuffs;

        public static void Install(Harmony harmony)
        {
            var method = AccessTools.Method(typeof(ThingStuffPair), nameof(ThingStuffPair.AllWith));
            if (!VersionCheck.Pattern(Feature, method, code => VersionCheck.Calls(code, allDefs) == 1, "looks for materials among all things"))
            {
                return;
            }
            harmony.InstallPatch(method, prefix: new HarmonyMethod(typeof(StuffPairs), nameof(Forget)), transpiler: new HarmonyMethod(typeof(StuffPairs), nameof(Transpiler)), finalizer: new HarmonyMethod(typeof(StuffPairs), nameof(Forget)));
        }

        public static void Forget() => stuffs = null;

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            IlScan.Replace(instructions, allDefs, AccessTools.Method(typeof(StuffPairs), nameof(Stuffs)));

        public static IEnumerable<ThingDef> Stuffs() =>
            stuffs ??= DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.stuffProps != null).ToList();
    }
}
#endif

#if RW17
using System;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class PerformanceOptimizerScan
    {
        public const string Feature = "Performance Optimizer method scan at the main menu";
        private const int LongestWaitMs = 180000;
        private static readonly ManualResetEventSlim menu = new ManualResetEventSlim();
        private static int held;

        public static void Install(Harmony harmony)
        {
            var type = AccessTools.TypeByName("PerformanceOptimizer.Optimization_FasterGetCompReplacement");
            if (type == null)
            {
                return;
            }
            var parse = AccessTools.DeclaredMethod(type, "ParseEverything", Type.EmptyTypes);
            if (parse == null)
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            harmony.InstallPatch(parse, prefix: new HarmonyMethod(typeof(PerformanceOptimizerScan), nameof(Prefix)) { priority = Priority.First });
            MainMenu.Then(menu.Set);
            MainMenu.GameStarting += menu.Set;
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {(held == 0 ? "the scan did not start before the menu" : "held until the menu")}");
        }

        public static void Prefix()
        {
            if (UnityData.IsInMainThread || menu.IsSet)
            {
                return;
            }
            Interlocked.Increment(ref held);
            menu.Wait(LongestWaitMs);
        }
    }
}
#endif

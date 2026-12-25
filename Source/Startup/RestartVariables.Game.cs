#if RW17
using System;
using System.Diagnostics;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class RestartVariables
    {
        private static Func<bool> wanted;

        public static void Install(Harmony harmony, Func<bool> allowed)
        {
            wanted = allowed;
            var build = AccessTools.Method("Waylith.RestartManager:BuildRestartStartInfo");
            if (build == null || build.ReturnType != typeof(ProcessStartInfo))
            {
                VersionCheck.Skip("settings for a restarted game", "the game builds its restart in another way");
                return;
            }
            harmony.Patch(build, postfix: new HarmonyMethod(typeof(RestartVariables), nameof(Restarting)));
        }

        private static void Restarting(ProcessStartInfo __result)
        {
            if (wanted() && Lists(GenFilePaths.ModsConfigFilePath, RLOMod.PackageId))
            {
                if (!RLOMod.Settings.restartSettings || DevSwitches.NoRestartSettings)
                {
                    RestartSettings.Forget();
                }
                RestartSettings.DropMissingHook();
                if (!RLOMod.Settings.backgroundGc && Passed.TryGetValue("DOTNET_gcServer", out var server) && server == "1")
                {
                    Passed.Remove("DOTNET_gcServer");
                    Passed.Remove("DOTNET_GCHeapCount");
                }
                AddTo(__result);
            }
        }
    }
}
#endif

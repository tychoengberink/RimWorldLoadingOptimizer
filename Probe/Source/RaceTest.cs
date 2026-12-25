using System;
using System.Collections.Generic;
using System.Threading;
using HarmonyLib;
using Verse;

namespace MenuProbe
{
    public class RaceTest : Mod
    {
        private static readonly HashSet<string> thrown = new HashSet<string>();
        private static readonly AccessTools.FieldRef<ModAssetBundlesHandler, ModContentPack> owner = AccessTools.FieldRefAccess<ModAssetBundlesHandler, ModContentPack>("mod");

        public RaceTest(ModContentPack content) : base(content)
        {
            var harmony = new Harmony("test.menuprobe.race");
            if (Environment.GetEnvironmentVariable("MENUPROBE_RACE") == "1")
            {
                harmony.Patch(AccessTools.Constructor(AccessTools.TypeByName("ilyvion.LoadingProgress.StartupImpact.ModInfo"), new[] { typeof(ModContentPack) }), postfix: new HarmonyMethod(typeof(RaceTest), nameof(Slow)));
                Log.Message("[RaceTest] timers are slow now");
            }
            if (Environment.GetEnvironmentVariable("MENUPROBE_SPACE") == "1")
            {
                var startup = AccessTools.TypeByName("StartupModManager.Loading.Startup");
                ((ManualResetEventSlim)AccessTools.Field(startup, "ResumeEvent").GetValue(null)).Reset();
                AccessTools.Field(startup, "state").SetValue(null, 1);
                Log.Message("[RaceTest] space pressed");
                new Thread(() =>
                {
                    for (var i = 0; i < 10; i++)
                    {
                        Thread.Sleep(3000);
                        Log.Message($"[RaceTest] manager: paused {AccessTools.Property(startup, "IsPaused").GetValue(null)}, ready {AccessTools.Property(startup, "RootReady").GetValue(null)}, failure {AccessTools.Field(startup, "uiFailure").GetValue(null)}, windows {Find.WindowStack?.Count}");
                    }
                    Environment.Exit(0);
                }) { IsBackground = true }.Start();
            }
            if (Environment.GetEnvironmentVariable("MENUPROBE_THROW") == "1")
            {
                harmony.Patch(AccessTools.Method(typeof(ModAssetBundlesHandler), nameof(ModAssetBundlesHandler.ReloadAll)), prefix: new HarmonyMethod(typeof(RaceTest), nameof(Throw)));
                Log.Message("[RaceTest] every tenth mod fails once");
            }
        }

        public static void Slow() => Thread.Sleep(int.Parse(Environment.GetEnvironmentVariable("MENUPROBE_SLOW") ?? "1"));

        public static void Throw(ModAssetBundlesHandler __instance)
        {
            var mod = owner(__instance);
            if (mod.loadOrder % 10 == 3 && thrown.Add(mod.PackageId)) throw new InvalidOperationException("made-up error of the test mod for " + mod.PackageId);
        }
    }
}

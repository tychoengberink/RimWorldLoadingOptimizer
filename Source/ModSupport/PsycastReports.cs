#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class PsycastReports
    {
        public const string Feature = "Psycast Synergies field manual at the main menu";
        private static readonly Queue<Action> postponed = new Queue<Action>();
        private static bool writing;
        private static long ticks;
        private static int written;

        public static void Install(Harmony harmony)
        {
            var type = AccessTools.TypeByName("PsycastSynergies.ManualReport");
            if (type == null)
            {
                return;
            }
            var writer = AccessTools.DeclaredMethod(type, "Generate", Type.EmptyTypes);
            if (writer == null || !writer.IsStatic || writer.ReturnType != typeof(void))
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            harmony.InstallPatch(writer, prefix: new HarmonyMethod(typeof(PsycastReports), nameof(Prefix)) { priority = Priority.First });
            MainMenu.Then(() => MainMenu.Frame += WriteNext);
            MainMenu.GameStarting += AfterLoad;
        }

        public static bool Prefix(MethodBase __originalMethod)
        {
            if (writing || MainMenu.Reached)
            {
                return true;
            }
            var method = (MethodInfo)__originalMethod;
            postponed.Enqueue(() => method.Invoke(null, null));
            return false;
        }

        private static void AfterLoad() => LongEventHandler.ExecuteWhenFinished(WriteAll);

        private static void WriteAll()
        {
            while (postponed.Count > 0)
            {
                WriteNext();
            }
        }

        private static void WriteNext()
        {
            if (postponed.Count > 0)
            {
                var start = Stopwatch.GetTimestamp();
                writing = true;
                try
                {
                    postponed.Dequeue()();
                    written++;
                }
                catch (Exception e)
                {
                    RLOLog.Detail($"{Feature}: {(e.InnerException ?? e).Message}");
                }
                writing = false;
                ticks += Stopwatch.GetTimestamp() - start;
            }
            if (postponed.Count == 0)
            {
                MainMenu.Frame -= WriteNext;
                MainMenu.GameStarting -= AfterLoad;
                if (written > 0)
                {
                    RLOLog.Detail($"{Feature}: {written} written in {StartupPhaseFixes.Seconds(ticks):F2} s");
                }
            }
        }
    }
}
#endif

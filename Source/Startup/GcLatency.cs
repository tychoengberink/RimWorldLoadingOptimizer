#if RW17
using System;
using System.Runtime;

namespace RimWorldLoadingOptimizer
{
    public static class GcLatency
    {
        private static GCLatencyMode? saved;
        private static int gen2AtStart;
        private static double setAt;
        private static string outcome = "not changed";

        internal static int ServerHeaps(long availableBytes, int processors)
        {
            if (availableBytes < 15L << 30 || processors < 4)
            {
                return 0;
            }
            // Each server heap has its own allocation budget. Keep parallel collection
            // without multiplying that budget by eight on memory-constrained machines.
            int limit = availableBytes < (32L << 30) ? 4 : 8;
            return Math.Min(limit, processors / 2);
        }

        internal static void PassOnServerGc(bool server, long availableBytes, int processors)
        {
            if (server || RestartVariables.Get("DOTNET_gcServer") != null || RestartVariables.Get("COMPlus_gcServer") != null)
            {
                return;
            }
            var heaps = ServerHeaps(availableBytes, processors);
            if (heaps == 0)
            {
                return;
            }
            RestartVariables.Set("DOTNET_gcServer", "1");
            if (RestartVariables.Get("DOTNET_GCHeapCount") == null && RestartVariables.Get("COMPlus_GCHeapCount") == null)
            {
                RestartVariables.Set("DOTNET_GCHeapCount", heaps.ToString("X"));
            }
            RLOLog.Detail("GC mode: this process runs the workstation GC; if the game restarts itself (a mod list change, or a mod that restarts the game), the restarted game uses the server GC, which collects on several cores");
        }

        public static void Install()
        {
            PassOnServerGc(GCSettings.IsServerGC, GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount);
            var mode = GCSettings.LatencyMode;
            if (mode != GCLatencyMode.Interactive)
            {
                outcome = $"left at {mode} (only Interactive, the concurrent GC, is changed)";
                RLOLog.Detail($"GC latency: the runtime runs in {mode} mode, not Interactive; left alone");
                StartupPhaseFixes.Reports.Add(Stats);
                return;
            }
            GCSettings.LatencyMode = GCLatencyMode.SustainedLowLatency;
            if (GCSettings.LatencyMode != GCLatencyMode.SustainedLowLatency)
            {
                GCSettings.LatencyMode = mode;
                outcome = $"the runtime kept {GCSettings.LatencyMode}";
                RLOLog.Detail($"GC latency: the runtime did not accept SustainedLowLatency and stays at {GCSettings.LatencyMode}");
                StartupPhaseFixes.Reports.Add(Stats);
                return;
            }
            saved = mode;
            gen2AtStart = GC.CollectionCount(2);
            setAt = Now();
            outcome = $"SustainedLowLatency from {setAt:F1} s until the main menu (was {mode})";
            RLOLog.Detail($"GC latency: {mode} -> SustainedLowLatency until the main menu, so the runtime avoids blocking full collections while loading");
            MainMenu.Then(Restore);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        private static void Restore()
        {
            if (saved == null)
            {
                return;
            }
            var mode = saved.Value;
            saved = null;
            var current = GCSettings.LatencyMode;
            var counts = Counts();
            if (current != GCLatencyMode.SustainedLowLatency)
            {
                outcome += $"; someone else changed it to {current} before the main menu, left at that";
                RLOLog.Detail($"GC latency: changed to {current} by someone else before the main menu; left at that. {counts}");
                return;
            }
            GCSettings.LatencyMode = mode;
            outcome += $", restored at {Now():F1} s";
            RLOLog.Detail($"GC latency: back to {GCSettings.LatencyMode} at the main menu. {counts}");
        }

        private static string Counts()
        {
            var gen2 = GC.CollectionCount(2) - gen2AtStart;
            if (!GcFallback.Counting)
            {
                return $"Full collections while it was set: {gen2} (turn on the startup report to see how many were blocking)";
            }
            var (full, blocking) = GcFallback.FullCollections();
            return $"Full collections while it was set: {gen2}; since RLO started {full}, of which {blocking} blocking";
        }

        private static string Stats() => $"GC latency: {outcome}; {Counts()}";

        private static double Now() => (DateTime.Now - (Measurement.ProcessStart ?? DateTime.Now)).TotalSeconds;
    }
}
#endif

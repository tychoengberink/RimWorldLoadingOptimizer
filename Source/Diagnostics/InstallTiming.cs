#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime;

namespace RimWorldLoadingOptimizer
{
    internal static class InstallTiming
    {
        private struct Mark
        {
            public long Time, PatchTime;
            public double Jit;
            public int Patches;
        }

        private static readonly List<(string feature, int depth, Mark cost)> steps = new List<(string, int, Mark)>();
        private static bool active;
        private static int depth, patches;
        private static long patchTime;
        private static Mark began, total;
        private static double startedAt;

        private static Mark Now() => new Mark { Time = Stopwatch.GetTimestamp(), PatchTime = patchTime, Jit = JitInfo.GetCompilationTime(true).TotalSeconds, Patches = patches };

        private static Mark Since(Mark start)
        {
            var now = Now();
            return new Mark { Time = now.Time - start.Time, PatchTime = now.PatchTime - start.PatchTime, Jit = now.Jit - start.Jit, Patches = now.Patches - start.Patches };
        }

        internal static void Begin()
        {
            if (!DevSwitches.Profile)
            {
                return;
            }
            active = true;
            startedAt = (DateTime.Now - Process.GetCurrentProcess().StartTime).TotalSeconds;
            began = Now();
        }

        internal static void End()
        {
            if (!active)
            {
                return;
            }
            total = Since(began);
            active = false;
            Report();
        }

        internal static void Run(string feature, Action install)
        {
            if (!active)
            {
                PatchInstallation.Run(install);
                return;
            }
            var index = steps.Count;
            steps.Add((feature, depth, default));
            var start = Now();
            depth++;
            try
            {
                PatchInstallation.Run(install);
            }
            finally
            {
                depth--;
                steps[index] = (feature, depth, Since(start));
            }
        }

        internal static void Patch(Action patch)
        {
            if (!active)
            {
                patch();
                return;
            }
            var start = Stopwatch.GetTimestamp();
            try
            {
                patch();
            }
            finally
            {
                patchTime += Stopwatch.GetTimestamp() - start;
                patches++;
            }
        }

        private static double Seconds(long ticks) => ticks / (double)Stopwatch.Frequency;

        private static string Line(string name, Mark cost) => $"{Seconds(cost.Time),7:F3} {cost.Jit,7:F3} {Seconds(cost.PatchTime),7:F3} {cost.Patches,5}  {name}";

        private static void Report()
        {
            var listed = steps.Where(s => s.depth == 0).Sum(s => s.cost.Time);
            var lines = new List<string>
            {
                $"RimWorld Loading Optimizer's own constructor, from {startedAt:F1} s (seconds, JIT on this thread, Harmony, patches):",
                Line("total", total),
                $"{Seconds(total.Time - listed),7:F3} outside the listed steps",
            };
            lines.AddRange(steps.Select(s => Line(new string(' ', s.depth * 2) + s.feature, s.cost)));
            RLOLog.Detail(string.Join("\n[RLO] ", lines));
        }
    }
}
#endif

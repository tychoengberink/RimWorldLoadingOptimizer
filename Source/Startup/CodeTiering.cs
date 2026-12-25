#if RW17
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace RimWorldLoadingOptimizer
{
    public static class CodeTiering
    {
        public const string Feature = "Optimize busy code while loading";
        private const int TableEntries = 160;
        private const int CallsBeforeOptimizing = 30, WorkerTimeoutMs = 4000, DelayMs = 100, StubsBeforeCleanup = 4096, CallsBeforeSharedCounting = 13;

        public static string State { get; private set; } = "off";

        public static void Install()
        {
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {State}");
            if (!OperatingSystem.IsMacOS())
            {
                State = "left alone, only tested on macOS";
                return;
            }
            if (Environment.ProcessorCount < 4)
            {
                State = "left alone, this processor has too few cores to compile code beside the loading work";
                return;
            }
            if (RestartVariables.Get("DOTNET_TC_CallCountingDelayMs") != null || AppContext.GetData("System.Runtime.TieredCompilation.CallCountingDelayMs") != null)
            {
                State = "already chosen before the game started";
                return;
            }
            var found = Find();
            if (found.Count != 1)
            {
                State = $"left alone, the runtime's setting was found {found.Count} times instead of once";
                return;
            }
            Marshal.WriteInt32(found[0], 0);
            State = $"on, the runtime no longer waits {DelayMs} ms without new code before it optimizes busy code";
        }

        internal static List<nint> Find()
        {
            var found = new List<nint>();
            var table = RuntimeMemory.Table();
            if (table == 0)
            {
                return found;
            }
            var entry = new byte[nint.Size];
            var value = new byte[nint.Size];
            var settings = new byte[256];
            for (var i = 0; i < TableEntries && RuntimeMemory.TryRead(table + i * nint.Size, entry); i++)
            {
                var global = (nint)BitConverter.ToInt64(entry);
                if (global == 0 || global % nint.Size != 0 || !RuntimeMemory.TryRead(global, value))
                {
                    continue;
                }
                var target = (nint)BitConverter.ToInt64(value);
                if (target == 0 || target % nint.Size != 0 || !RuntimeMemory.TryRead(target, settings))
                {
                    continue;
                }
                var at = DelayAt(settings);
                if (at >= 0 && !found.Contains(target + at))
                {
                    found.Add(target + at);
                }
            }
            return found;
        }

        internal static int DelayAt(byte[] settings)
        {
            var found = -1;
            for (var at = 8; at + 16 <= settings.Length; at += 4)
            {
                if (BitConverter.ToUInt16(settings, at - 8) == CallsBeforeOptimizing && BitConverter.ToInt32(settings, at - 4) == WorkerTimeoutMs
                    && BitConverter.ToInt32(settings, at) == DelayMs && BitConverter.ToInt32(settings, at + 4) is 0 or StubsBeforeCleanup
                    && settings[at + 8] <= 1 && settings[at + 9] <= 1 && BitConverter.ToInt32(settings, at + 12) == CallsBeforeSharedCounting)
                {
                    if (found >= 0)
                    {
                        return -1;
                    }
                    found = at;
                }
            }
            return found;
        }
    }
}
#endif

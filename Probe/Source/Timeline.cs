using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics.Tracing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using Verse;

namespace MenuProbe
{
    public sealed class Ticks : EventListener
    {
        public readonly ConcurrentDictionary<(string type, long thread), long> Bytes = new ConcurrentDictionary<(string, long), long>();
        protected override void OnEventSourceCreated(EventSource source)
        {
            if (source.Name == "Microsoft-Windows-DotNETRuntime") EnableEvents(source, EventLevel.Verbose, (EventKeywords)1);
        }
        protected override void OnEventWritten(EventWrittenEventArgs e)
        {
            if (e.EventName == null || !e.EventName.StartsWith("GCAllocationTick")) return;
            var type = e.Payload[e.PayloadNames.IndexOf("TypeName")] as string ?? "?";
            var amount = Convert.ToInt64(e.Payload[e.PayloadNames.IndexOf("AllocationAmount64")]);
            Bytes.AddOrUpdate((type, e.OSThreadId), amount, (_, old) => old + amount);
        }
    }

    public static class Timeline
    {
        public static void Start()
        {
            if (Environment.GetEnvironmentVariable("MENUPROBE_MEM") != "3") return;
            new Thread(Run) { IsBackground = true, Name = "timeline" }.Start();
        }

        private static void Run()
        {
            var path = Path.Combine(GenFilePaths.SaveDataFolderPath, "timeline.txt");
            var text = new StringBuilder();
            var clock = System.Diagnostics.Stopwatch.StartNew();
            Ticks ticks = null;
            var last = GC.GetTotalAllocatedBytes(false);
            for (var i = 0; i < 160; i++)
            {
                Thread.Sleep(500);
                if (ticks == null && Current.ProgramState == ProgramState.Entry && !LongEventHandler.AnyEventNowOrWaiting && clock.Elapsed.TotalSeconds > 5) { ticks = new Ticks(); text.AppendLine("-- ticks on"); }
                var now = GC.GetTotalAllocatedBytes(false);
                var g = GC.GetGCMemoryInfo(GCKind.Any);
                text.AppendLine($"{DateTime.Now:HH:mm:ss.f} footprint {Memory.Footprint()} managed {GC.GetTotalMemory(false) >> 20} committed {g.TotalCommittedBytes >> 20} heap {g.HeapSizeBytes >> 20} allocated {(now - last) >> 20} GCs {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
                last = now;
                if (ticks != null && i % 10 == 9)
                {
                    foreach (var t in ticks.Bytes.OrderByDescending(t => t.Value).Take(14)) text.AppendLine($"      {t.Value >> 20} MB {t.Key.type} thread {t.Key.thread}");
                    ticks.Bytes.Clear();
                }
                File.WriteAllText(path, text.ToString());
            }
        }
    }
}

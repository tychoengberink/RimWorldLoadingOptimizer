using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text;
using Verse;

namespace MenuProbe
{
    public static class Memory
    {
        [DllImport("libSystem.dylib")] private static extern int proc_pid_rusage(int pid, int flavor, byte[] buffer);
        private const BindingFlags All = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly StringBuilder text = new StringBuilder();
        private static Type T(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).First(t => t != null);

        public static long Footprint()
        {
            var b = new byte[512];
            proc_pid_rusage(Environment.ProcessId, 0, b);
            return BitConverter.ToInt64(b, 72) >> 20;
        }

        private static void Line(string s) { text.AppendLine(s); Log.Message("[Memory] " + s); }

        public static void Run()
        {
            try { Steps(); } catch (Exception e) { Line("failed " + e); }
            File.WriteAllText(Path.Combine(GenFilePaths.SaveDataFolderPath, "memory.txt"), text.ToString());
        }

        private static void Heap(string when)
        {
            var g = GC.GetGCMemoryInfo(GCKind.Any);
            Line($"{when}: footprint {Footprint()} MB, managed {GC.GetTotalMemory(false) >> 20}, committed {g.TotalCommittedBytes >> 20}, heap {g.HeapSizeBytes >> 20}, free {g.FragmentedBytes >> 20}, gens {string.Join("/", g.GenerationInfo.ToArray().Select(x => (x.SizeAfterBytes >> 20) + "(" + (x.FragmentationAfterBytes >> 20) + ")"))}, GCs {GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)}");
        }

        private static void Steps()
        {
            Heap("menu");
            text.AppendLine((string)T("Waylith.Diagnostics.ProcessMemoryReport").GetMethod("BuildReport", All).Invoke(null, new object[] { null }));
            text.AppendLine((string)T("Waylith.Graphics.GpuMemoryReport").GetMethod("BuildCompactSummary", All).Invoke(null, null));
            Textures();
            var w = System.Diagnostics.Stopwatch.StartNew();
            GC.Collect(2, GCCollectionMode.Forced, true, false);
            Heap($"full collection without compacting, {w.Elapsed.TotalSeconds:F2} s");
            w.Restart();
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            Heap($"compacting collection, {w.Elapsed.TotalSeconds:F2} s");
            w.Restart();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            Heap($"aggressive collection, {w.Elapsed.TotalSeconds:F2} s");
            w.Restart();
            GC.WaitForPendingFinalizers();
            GC.Collect(2, GCCollectionMode.Aggressive, true, true);
            Heap($"after finalizers, {w.Elapsed.TotalSeconds:F2} s");
            w.Restart();
            var residency = T("Waylith.Rendering.TextureResidency");
            var freed = (long)residency.GetMethod("Offload", All).Invoke(null, new object[] { long.MaxValue, true, false });
            var retired = T("Waylith.Rendering.GpuTextureService").GetMethod("TryRetireDeferredDisposalsAfterIdle", All).Invoke(null, new object[] { 0L });
            Heap($"textures offloaded {freed >> 20} MB, retired {retired}, {w.Elapsed.TotalSeconds:F2} s");
            Textures();
            text.AppendLine((string)T("Waylith.Graphics.GpuMemoryReport").GetMethod("BuildCompactSummary", All).Invoke(null, null));
            Reload();
        }

        public static void Heap()
        {
            var dir = GenFilePaths.SaveDataFolderPath;
            try
            {
                Heap("menu");
                var native = T("Waylith.Runtime.NativeAllocationRuntime");
                var records = (System.Collections.IDictionary)native.GetField("Allocations", All).GetValue(null);
                var rows = new List<(string kind, long size)>();
                foreach (var r in records.Values) rows.Add((r.GetType().GetProperty("Allocator", All).GetValue(r).ToString(), (long)r.GetType().GetProperty("Size", All).GetValue(r)));
                foreach (var g in rows.Where(r => r.size > 200000).GroupBy(r => r).OrderByDescending(g => g.Key.size * g.Count()).Take(60)) Line($"native {g.Key.kind} {g.Count()} x {g.Key.size}");
                var fonts = (System.Collections.IEnumerable)T("RimWorldWaylith.Imgui.ImGuiHost").GetField("registeredFontList", All).GetValue(null);
                foreach (var f in fonts)
                {
                    var data = (byte[])f.GetType().GetField("Data", All).GetValue(f);
                    Line($"font {f.GetType().GetField("Key", All).GetValue(f)} size {f.GetType().GetField("ImportSize", All).GetValue(f)} users {f.GetType().GetField("Users", All).GetValue(f)} {(data == null ? "none" : Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(data)).Substring(0, 8))}");
                }
                Copies();
                GC.Collect();
                Heap("after collection");
                File.WriteAllText(Path.Combine(dir, "heap.txt.part"), text.ToString());
                text.AppendLine(HeapWalk.Run());
            }
            catch (Exception e) { Line("failed " + e); }
            File.WriteAllText(Path.Combine(dir, "heap.txt"), text.ToString());
        }

        private static void Copies()
        {
            var registry = (System.Collections.IEnumerable)T("Waylith.Rendering.TextureResidency").GetField("Registry", All).GetValue(null);
            var rows = new List<(string group, long bytes, string label)>();
            foreach (var weak in registry)
            {
                var args = new object[] { null };
                if (!(bool)weak.GetType().GetMethod("TryGetTarget").Invoke(weak, args) || args[0] == null) continue;
                var t = args[0];
                object P(object o, string n) => o?.GetType().GetProperty(n, All)?.GetValue(o);
                var data = P(t, "CpuData");
                if (data == null || !(bool)(P(data, "HasData") ?? false)) continue;
                var bytes = ((byte[][])P(data, "Levels")).Sum(l => (long)(l?.Length ?? 0));
                var name = P(t, "Name") as string ?? "";
                rows.Add(($"{P(data, "Format")} key={(P(t, "CacheKey") as string)?.Split('/')[0]} path={(P(t, "SourcePath") != null)} gpu={P(t, "GpuResource") != null}", bytes, $"{name} {P(t, "width")}x{P(t, "height")} mips {P(t, "MipCount")} {t.GetType().Name}"));
            }
            Line($"copies {rows.Count} = {rows.Sum(r => r.bytes) >> 20} MB");
            foreach (var g in rows.GroupBy(r => r.group).OrderByDescending(g => g.Sum(r => r.bytes))) Line($"  copy {g.Sum(r => r.bytes) >> 20,6} MB {g.Count(),6} {g.Key}");
            foreach (var r in rows.OrderByDescending(r => r.bytes).Take(200)) Line($"  copy {r.bytes >> 10,8} KB {r.label} | {r.group}");
        }

        private static void Reload()
        {
            var registry = (System.Collections.IEnumerable)T("Waylith.Rendering.TextureResidency").GetField("Registry", All).GetValue(null);
            var pages = new List<object>();
            foreach (var weak in registry)
            {
                var args = new object[] { null };
                if (!(bool)weak.GetType().GetMethod("TryGetTarget").Invoke(weak, args) || args[0] == null) continue;
                var t = args[0];
                if (t.GetType().GetProperty("CacheKey", All)?.GetValue(t) != null && t.GetType().GetProperty("GpuResource", All)?.GetValue(t) == null) pages.Add(t);
            }
            foreach (var t in pages)
            {
                var w = System.Diagnostics.Stopwatch.StartNew();
                var ok = t.GetType().GetMethod("EnsureResident").Invoke(t, null);
                Line($"  reload {w.Elapsed.TotalMilliseconds:F0} ms {ok} {t.GetType().GetProperty("AllocationLabel", All)?.GetValue(t)} {t.GetType().GetProperty("width", All)?.GetValue(t)}x{t.GetType().GetProperty("height", All)?.GetValue(t)}");
            }
        }

        private static void Textures()
        {
            var registry = (System.Collections.IEnumerable)T("Waylith.Rendering.TextureResidency").GetField("Registry", All).GetValue(null);
            var rows = new List<(string kind, string source, long bytes, string label)>();
            var cpu = 0L;
            var total = 0;
            var empty = 0;
            foreach (var weak in registry)
            {
                var args = new object[] { null };
                if (!(bool)weak.GetType().GetMethod("TryGetTarget").Invoke(weak, args) || args[0] == null) continue;
                total++;
                var t = args[0];
                var type = t.GetType();
                object P(object o, string n) => o?.GetType().GetProperty(n, All)?.GetValue(o);
                var g = P(t, "GpuResource");
                var path = P(t, "SourcePath") as string;
                var data = P(t, "CpuData");
                var readable = (bool)(P(t, "IsReadable") ?? false);
                var levels = P(data, "CpuBytes") ?? 0;
                if (g == null) { empty++; continue; }
                var bytes = (long)(P(g, "AllocatedBytes") ?? 0L);
                var used = (long)(P(g, "LastUseOrder") ?? 0L) != 0;
                var kind = $"{P(g, "Category")} {(used ? "drawn" : "never drawn")} {(readable ? "readable" : "")} {(path != null ? "file" : P(t, "CacheKey") != null ? "keyed" : "made")} {((bool)(P(t, "CanRehydrate") ?? false) ? "reloadable" : "fixed")} evictable={type.GetMethod("HasCacheForEviction", All)?.Invoke(t, null)}";
                rows.Add((kind, path == null ? "-" : string.Join("/", path.Split('/').SkipWhile(x => x != "Mods" && x != "Data").Take(2)), bytes, $"{P(t, "AllocationLabel")} {P(t, "width")}x{P(t, "height")} {P(data, "Format")}"));
            }
            Line($"textures {total}, without GPU memory {empty}, with {rows.Count} = {rows.Sum(r => r.bytes) >> 20} MB");
            foreach (var k in rows.GroupBy(r => r.kind).OrderByDescending(k => k.Sum(r => r.bytes))) Line($"  {k.Sum(r => r.bytes) >> 20,6} MB {k.Count(),6} {k.Key}");
            foreach (var k in rows.GroupBy(r => r.source).OrderByDescending(k => k.Sum(r => r.bytes)).Take(40)) Line($"  {k.Sum(r => r.bytes) >> 20,6} MB {k.Count(),6} {k.Key}");
            foreach (var r in rows.OrderByDescending(r => r.bytes).Take(70)) Line($"  {r.bytes >> 20,6} MB {r.label} | {r.kind} | {r.source}");
        }
    }
}

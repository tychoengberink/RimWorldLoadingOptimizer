using System;
using System.Collections;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Verse;

namespace MenuProbe
{
    public static class CyanTest
    {
        private static long started;
        public static void Before() => started = Stopwatch.GetTimestamp();
        public static void After() => Log.Message($"[CyanTest] release took {Stopwatch.GetElapsedTime(started).TotalMilliseconds:F1} ms");

        public static void Prepare()
        {
            var method = AccessTools.Method("RimWorldLoadingOptimizer.XmlRelease:ReleaseSettingPatches");
            if (method != null) new Harmony("probe.cyan").Patch(method, new HarmonyMethod(typeof(CyanTest), nameof(Before)), new HarmonyMethod(typeof(CyanTest), nameof(After)));
        }

        public static void Run()
        {
            var mod = AccessTools.TypeByName("CyanobotsGenes.CG_Mod");
            var workers = (IDictionary)AccessTools.Field(mod, "patchDict").GetValue(null);
            foreach (var pass in new[] { "patchOff", "patchOn", "patchOff", "patchOn" })
            {
                foreach (DictionaryEntry e in workers)
                {
                    var i = 0;
                    foreach (var w in (IEnumerable)e.Value)
                    {
                        var xml = (XmlDocument)AccessTools.Field(w.GetType(), "xml").GetValue(w);
                        var op = (PatchOperation)AccessTools.Field(w.GetType(), pass).GetValue(w);
                        Log.Message($"[CyanTest] {pass} {e.Key} {i++} {op.GetType().Name} {op.Apply(xml)}");
                    }
                }
            }
            var first = workers.Values.Cast<IEnumerable>().SelectMany(l => l.Cast<object>()).First();
            Log.Message($"[CyanTest] size defs {((XmlDocument)AccessTools.Field(first.GetType(), "xml").GetValue(first)).DocumentElement.ChildNodes.Count}");
            AccessTools.Method("CyanobotsGenes.CG_Init:ApplySettingsToDefs").Invoke(null, null);
            Log.Message("[CyanTest] done");
        }
    }
}

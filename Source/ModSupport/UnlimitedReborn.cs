#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Xml.Linq;
using HarmonyLib;
using Verse;
using Waylith.Utils;

namespace RimWorldLoadingOptimizer
{
    internal static class UnlimitedReborn
    {
        internal const string Feature = "Un-Limited Reborn template scan";
        private static readonly MethodInfo load = AccessTools.Method(typeof(XDocument), nameof(XDocument.Load), new[] { typeof(string) });
        private static readonly StatTemplateReader reader = new StatTemplateReader();
        private static int files, skipped;
        private static long ticks, scanTicks;

        internal static void Install(Harmony harmony)
        {
            var type = AccessTools.TypeByName("UnlimitedReborn.DefaultConfiguration");
            var method = type?.GetMethod("ResolveTemplateChildren", BindingFlags.Static | BindingFlags.NonPublic);
            if (method == null || method.Module.ModuleVersionId != new Guid("da2dc137-ce46-4ec8-bc22-47be0cee53ac") ||
                !Fingerprint.OnlyOurs(method) || !Fingerprint.OnlyOurs(load))
            {
                VersionCheck.Skip(Feature, "unknown or patched template loader");
                return;
            }
            harmony.InstallPatch(method, transpiler: new HarmonyMethod(typeof(UnlimitedReborn), nameof(ReplaceLoad)) { priority = Priority.Last });
            MainMenu.UnpatchAfterStartup(method);
            var catalog = AccessTools.FirstMethod(AccessTools.TypeByName("UnlimitedReborn.VanillaCurveCatalog")?.GetNestedType("<>c", BindingFlags.NonPublic), LoadsOneFile);
            if (catalog != null && Fingerprint.OnlyOurs(catalog))
            {
                harmony.InstallPatch(catalog, transpiler: new HarmonyMethod(typeof(UnlimitedReborn), nameof(ReplaceLoad)) { priority = Priority.Last });
                MainMenu.UnpatchAfterStartup(catalog);
            }
            LongEventHandler.ExecuteWhenFinished(StartScan);
            MainMenu.Then(() =>
            {
                RLOLog.Detail($"{Feature}: {skipped} of {files} files checked ahead in {StartupPhaseFixes.Seconds(scanTicks):F2} s on a worker, {StartupPhaseFixes.Seconds(ticks):F2} s reading files on the main thread");
                reader.Clear();
            });
        }

        private static bool LoadsOneFile(MethodInfo method) =>
            method.ReturnType == typeof(XDocument) && method.GetParameters().Length == 1 && method.GetParameters()[0].ParameterType == typeof(FileInfo)
            && PatchProcessor.GetOriginalInstructions(method).Count(i => i.Calls(load)) == 1;

        private static void StartScan()
        {
            var mod = LoadedModManager.ModHandles.FirstOrDefault(m => m.GetType().FullName == "UnlimitedReborn.RebornMod");
            if (mod == null || !(AccessTools.Field(mod.GetType(), "hasSavedSettings")?.GetValue(mod) is false)) return;
            var folders = LoadedModManager.RunningModsListForReading.SelectMany(m => m.foldersToLoadDescendingOrder).Select(f => Path.Combine(f, "Defs")).ToList();
            new Thread(() =>
            {
                var start = Stopwatch.GetTimestamp();
                try
                {
                    foreach (var folder in folders)
                    {
                        _ = ResourceFiles.EnumerateFiles(folder, true).Count();
                    }
                    reader.Scan(folders);
                }
                catch (Exception e)
                {
                    RLOLog.Warning($"{Feature}: stopped after {reader.Scanned} files, the rest is read as usual ({e.Message})");
                }
                scanTicks = Stopwatch.GetTimestamp() - start;
            }) { IsBackground = true, Name = "RLO stat template scan", Priority = System.Threading.ThreadPriority.BelowNormal }.Start();
        }

        public static IEnumerable<CodeInstruction> ReplaceLoad(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var calls = code.Where(i => i.Calls(load)).ToList();
            if (calls.Count == 1)
                calls[0].operand = AccessTools.Method(typeof(UnlimitedReborn), nameof(Read));
            return code;
        }

        public static XDocument Read(string path)
        {
            var start = Stopwatch.GetTimestamp();
            var doc = reader.Load(path);
            files++;
            if (doc.Root == null)
            {
                skipped++;
                if (DevSwitches.Verify && XDocument.Load(path).Root?.Element("StatDef") != null)
                {
                    RLOLog.Error($"{Feature}: {path} does contain a StatDef");
                    doc = XDocument.Load(path);
                }
            }
            ticks += Stopwatch.GetTimestamp() - start;
            return doc;
        }
    }
}
#endif

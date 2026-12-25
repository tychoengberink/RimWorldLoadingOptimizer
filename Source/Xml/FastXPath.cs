using System;
using System.Collections.Generic;
using System.Diagnostics;
#if RW17
using System.IO;
#endif
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class FastXPath
    {
        private static readonly Regex RootPath = new Regex(@"^/?(?:Defs|\*)$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex DefPath = new Regex(
            @"^/?(?:Defs|\*)/(?<tag>\*|[A-Za-z_][\w.\-]*)\[\s*(?<k>defName|@Name|@ParentName)\s*=\s*(?<v>""[^""]*""|'[^']*')(?:\s+or\s+(?<k>defName|@Name|@ParentName)\s*=\s*(?<v>""[^""]*""|'[^']*'))*\s*\](?<preds>(?:\[[^\[\]]*\])*)(?:/(?<rest>.+))?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        private static readonly Regex UnsafeRest = new Regex(@"^/|\.\.|::|\bDefs\b|\|", RegexOptions.Compiled);

        private static readonly Regex UnsafePredicate = new Regex(@"\[\s*[\d(\-]|position\s*\(|last\s*\(|count\s*\(|sum\s*\(|number\s*\(|string-length\s*\(|floor\s*\(|ceiling\s*\(|round\s*\(|\.\.|::|/|\|", RegexOptions.Compiled);

        private static readonly Regex Positional = new Regex(@"\b(?:position|last)\s*\(", RegexOptions.Compiled);

        private static readonly Regex BooleanCall = new Regex(@"^(?:not|boolean|contains|starts-with|true|false)\s*\(", RegexOptions.Compiled);

        private static readonly Regex SimplePath = new Regex(@"^@?(?:[A-Za-z_][\w.\-]*|\*)(?:/@?(?:[A-Za-z_][\w.\-]*|\*))*$", RegexOptions.Compiled);

        private static readonly Regex Name = new Regex(@"^[A-Za-z_][\w.\-]*", RegexOptions.Compiled);

        private static readonly Regex PositionOnly = new Regex(@"^\[\s*(?:position\s*\(\s*\)\s*=\s*)?(?<n>\d+)\s*\]$", RegexOptions.Compiled);

        private static bool patching;
        private static int patchingThread;

        private static ConditionalWeakTable<XmlDocument, DefIndex> Indexes = new ConditionalWeakTable<XmlDocument, DefIndex>();

        private static readonly List<DefIndex> Attached = new List<DefIndex>();

        private static readonly Dictionary<string, int> FallbackShapes = new Dictionary<string, int>();
        private static readonly Regex Literal = new Regex(@"(""[^""]*""|'[^']*')", RegexOptions.Compiled);

        public static int Hits;
        public static int Fallbacks;
        public static readonly MismatchLog Mismatches = new MismatchLog("fast XPath");
        public static int PatchedMethods;
        public static readonly Stopwatch PatchTime = new Stopwatch();

        private static readonly MethodInfo XmlSelectNodes = AccessTools.Method(typeof(XmlNode), nameof(XmlNode.SelectNodes), new[] { typeof(string) });
        private static readonly MethodInfo XmlSelectSingleNode = AccessTools.Method(typeof(XmlNode), nameof(XmlNode.SelectSingleNode), new[] { typeof(string) });

#if RW17
        public static void Install(Harmony harmony, bool useJournal)
#else
        public static void Install(Harmony harmony)
#endif
        {
            var transpiler = new HarmonyMethod(typeof(FastXPath), nameof(Transpiler)) { priority = Priority.Last };
            foreach (var type in CandidateTypes())
            {
                foreach (var method in type.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                {
                    if (method.IsAbstract || method.ContainsGenericParameters || type.ContainsGenericParameters)
                    {
                        continue;
                    }
#if RW17
                    if (!DevSwitches.Verify && !MayUseXPath(method))
                    {
                        continue;
                    }
#endif
                    if (!IlScan.CallsAny(method, XmlSelectNodes, XmlSelectSingleNode))
                    {
                        continue;
                    }
                    try
                    {
#if RW17
                        if (DevSwitches.Verify && !MayUseXPath(method))
                        {
                            Mismatches.Report($"{type.FullName}.{method.Name}");
                        }
#endif
                        harmony.InstallPatch(method, transpiler: transpiler);
                        PatchedMethods++;
                    }
                    catch (Exception e)
                    {
                        RLOLog.Warning($"could not accelerate {type.FullName}.{method.Name}: {e.Message}");
                    }
                }
            }
            harmony.InstallPatch(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches)),
                prefix: new HarmonyMethod(typeof(FastXPath), nameof(StartTimer)) { priority = Priority.First },
                finalizer: new HarmonyMethod(typeof(FastXPath), nameof(StopTimer)) { priority = Priority.Last });
#if RW17
            if (useJournal)
            {
                PatchJournal.Prepare(Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "patch-journal.bin"),
                    $"1 {RimWorld.VersionControl.CurrentVersionStringWithRev} {typeof(FastXPath).Assembly.ManifestModule.ModuleVersionId:N}");
                harmony.InstallPatch(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches)),
                    prefix: new HarmonyMethod(typeof(FastXPath), nameof(StartJournal)) { priority = Priority.First });
                StartupPhaseFixes.Reports.Add(PatchJournal.Stats);
            }
#endif
            var postInheritance = AccessTools.Method(AccessTools.TypeByName("PostInheritanceOperation.PatchQueue"), "ApplyPatches");
            if (postInheritance != null)
            {
                harmony.InstallPatch(postInheritance,
                    prefix: new HarmonyMethod(typeof(FastXPath), nameof(StartTimer)) { priority = Priority.First },
                    finalizer: new HarmonyMethod(typeof(FastXPath), nameof(StopWindow)) { priority = Priority.Last });
            }
        }

#if RW17
        private static readonly Dictionary<Assembly, List<int>> xpathTokens = new Dictionary<Assembly, List<int>>();

        private static List<int> XPathTokens(Assembly assembly)
        {
            if (!xpathTokens.TryGetValue(assembly, out var tokens))
            {
                xpathTokens[assembly] = tokens = MemberReferences.Tokens(assembly, nameof(XmlNode.SelectNodes), nameof(XmlNode.SelectSingleNode));
            }
            return tokens;
        }

        private static bool MayUseXPath(MethodInfo method)
        {
            var tokens = XPathTokens(method.Module.Assembly);
            var il = tokens == null ? null : OriginalBody.Of(method)?.GetILAsByteArray();
            return il == null || MemberReferences.Contains(il, tokens);
        }

#endif
        private static IEnumerable<Type> CandidateTypes()
        {
            var patchOperations = GenTypes.AllSubclasses(typeof(PatchOperation)).Concat(new[] { typeof(PatchOperation) }).ToList();
            var gameAssembly = typeof(PatchOperation).Assembly;
            var modAssemblies = patchOperations.Select(t => t.Assembly).Where(a => a != gameAssembly && a != typeof(FastXPath).Assembly).Distinct().Where(AssemblySafety.CanScan);
            var types = new HashSet<Type>(patchOperations.Where(t => t.Assembly == gameAssembly));
            foreach (var assembly in modAssemblies)
            {
#if RW17
                if (!DevSwitches.Verify && XPathTokens(assembly)?.Count == 0)
                {
                    continue;
                }
#endif
                foreach (var type in AccessTools.GetTypesFromAssembly(assembly))
                {
                    types.Add(type);
                }
            }
            return types;
        }


        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(XmlSelectNodes))
                {
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FastXPath), nameof(SelectNodes))).WithLabels(instruction.labels).WithBlocks(instruction.blocks);
                }
                else if (instruction.Calls(XmlSelectSingleNode))
                {
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(FastXPath), nameof(SelectSingleNode))).WithLabels(instruction.labels).WithBlocks(instruction.blocks);
                }
                else
                {
                    yield return instruction;
                }
            }
        }

        [Hook]
        public static void StartTimer()
        {
            patchingThread = Thread.CurrentThread.ManagedThreadId;
            patching = true;
            PatchTime.Start();
        }

#if RW17
        [Hook]
        public static void StartJournal(XmlDocument xmlDoc) => PatchJournal.Start(xmlDoc);

#endif
        public static bool HasIndex(XmlDocument doc) => patching && Indexes.TryGetValue(doc, out _);

        public static Exception StopWindow(Exception __exception)
        {
            PatchTime.Stop();
            patching = false;
            foreach (var attached in Attached)
            {
                attached.Detach();
            }
            Attached.Clear();
#if RW17
            StartupSelectors.Clear();
#endif
            Indexes = new ConditionalWeakTable<XmlDocument, DefIndex>();
            return __exception;
        }

        [Hook]
        public static Exception StopTimer(Exception __exception)
        {
            StopWindow(null);
#if RW17
            PatchJournal.Stop(__exception != null);
            RLOLog.Detail($"XPath candidate selection: {IndexedConjunctions} indexed conjunctions, {DocumentScans} whole-document queries, {StartupSelectors.Skipped} missing-child evaluations avoided, {StartupSelectors.Direct} answered without the XPath engine, {StartupSelectors.Engine} with it, {Repeated} repeated on an unchanged document");
#endif
            RLOLog.Detail($"XML patching took {PatchTime.Elapsed.TotalSeconds:F1} s; fast XPath hits {Hits}, fallbacks {Fallbacks}, accelerated methods {PatchedMethods}, index rebuilds {DefIndex.Rebuilds}, defs re-indexed {DefIndex.Reindexed}" +
                        (DevSwitches.Verify ? $", verify mismatches {Mismatches.Count}" : "") +
                        "\n  top fallback shapes:" + string.Concat(FallbackShapes.OrderByDescending(p => p.Value).Take(12).Select(p => $"\n    {p.Value,5}  {p.Key}")));
            return __exception;
        }

        public static XmlNodeList SelectNodes(XmlNode context, string xpath)
        {
#if RW17
            if (PatchJournal.TryReplay(context, xpath, false, out var known))
            {
                if (DevSwitches.Verify && !known.SequenceEqual(context.SelectNodes(xpath).Cast<XmlNode>()))
                {
                    PatchJournal.Mismatches.Report(xpath);
                }
                return new NodeList(known);
            }
#endif
            if (TryFast(context, xpath, out var fast))
            {
#if RW17
                PatchJournal.Record(context, xpath, false, fast.Cast<XmlNode>());
#endif
                if (DevSwitches.Verify)
                {
                    Check(xpath, fast, context.SelectNodes(xpath));
                }
                return fast;
            }
            return context.SelectNodes(xpath);
        }

        public static XmlNode SelectSingleNode(XmlNode context, string xpath)
        {
#if RW17
            if (PatchJournal.TryReplay(context, xpath, true, out var known))
            {
                var first = known.Count > 0 ? known[0] : null;
                if (DevSwitches.Verify && first != context.SelectSingleNode(xpath))
                {
                    PatchJournal.Mismatches.Report(xpath);
                }
                return first;
            }
            var found = SearchSingleNode(context, xpath);
            PatchJournal.Record(context, xpath, true, found == null ? Array.Empty<XmlNode>() : new[] { found });
            return found;
        }

        private static XmlNode SearchSingleNode(XmlNode context, string xpath)
        {
#endif
            if (TryFast(context, xpath, out var fast))
            {
                var node = fast.Count > 0 ? fast[0] : null;
                if (DevSwitches.Verify && node != context.SelectSingleNode(xpath))
                {
                    Mismatches.Report(xpath);
                }
                return node;
            }
            return context.SelectSingleNode(xpath);
        }
    }
}

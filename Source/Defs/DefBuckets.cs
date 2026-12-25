#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class DefBuckets
    {
        public const string Feature = "Defs to databases in one pass";

        private const string Original = nameof(DefDatabase<Def>.AddAllInMods);
        private const string PerMod = nameof(GenDefDatabase.DefsToGoInDatabase);
        private static readonly string[] KnownCode =
        {
            "449B1C57C0E53539", "E85107B1869B4E00", "D2F465FF31D589EF", "F9CC8CD47D06C86B",
            "D76C240FD49F2265", "3DCEA3A1C52BAAE8", "D7802386182BCAF4", "D92E55C0E81A49A3",
        };
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static Lazy<Index> index = new Lazy<Index>(Build);
        private static MethodInfo target;
        private static string addDef;
        private static int defs, filled, empty, verified;
        private static long ticks;
        private static string leftAlone;

        private sealed class Index
        {
            public readonly List<string> Mods = new List<string>();
            public readonly Dictionary<Type, List<(int mod, Def def)>> Buckets = new Dictionary<Type, List<(int mod, Def def)>>();
        }

        public static void Install(Harmony harmony)
        {
            var invoke = AccessTools.Method(typeof(GenGeneric), nameof(GenGeneric.InvokeStaticMethodOnGenericType), new[] { typeof(Type), typeof(Type), typeof(string) });
            var clear = AccessTools.Method(typeof(PlayDataLoader), nameof(PlayDataLoader.ClearAllPlayData));
            var perType = typeof(PlayDataLoader).GetNestedTypes(AccessTools.all)
                .SelectMany(type => AccessTools.GetDeclaredMethods(type))
                .Where(m => IlScan.CallsAny(m, invoke) && PatchProcessor.GetOriginalInstructions(m).Any(i => i.operand is string name && name == Original))
                .ToList();
            var code = new[] { typeof(DefDatabase<>) }.Concat(typeof(DefDatabase<>).GetNestedTypes(AccessTools.all))
                .SelectMany(type => AccessTools.GetDeclaredMethods(type))
                .Where(m => m.Name.Contains(Original))
                .ToList();
            var add = code.Where(m => m.IsStatic && m.GetParameters().Length == 2).ToList();
            var perMod = AccessTools.Method(typeof(GenDefDatabase), PerMod);
            if (invoke == null || clear == null || perMod == null || perType.Count != 1 || add.Count != 1 || code.Count != 4)
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, perType[0], c => VersionCheck.CallsExactly(c, "GenGeneric.InvokeStaticMethodOnGenericType,Type.GetTypeFromHandle"), "only fills the database of one def type")
                || !Fingerprint.Matches(Feature, code.Except(add).Append(perMod).Select(m => Fingerprint.Known(m, KnownCode)).ToArray()))
            {
                return;
            }
            target = perType[0];
            addDef = add[0].Name;
            harmony.InstallPatch(clear, prefix: new HarmonyMethod(typeof(DefBuckets), nameof(Reset)));
            harmony.InstallPatch(target, prefix: new HarmonyMethod(typeof(DefBuckets), nameof(Prefix)) { priority = Priority.Last });
            MainMenu.Then(Reset);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        [Hook]
        public static void Reset() => index = new Lazy<Index>(Build);

        private static Index Build()
        {
            var start = Stopwatch.GetTimestamp();
            try
            {
                var other = Harmony.GetPatchInfo(target)?.Transpilers.Count > 0 ? target
                    : Harmony.GetAllPatchedMethods().FirstOrDefault(m => m.Name == PerMod || m.Name.Contains(Original));
                if (other != null)
                {
                    leftAlone = $"another mod patches {VersionCheck.Where(other)}";
                    return null;
                }
                leftAlone = null;
                defs = filled = empty = 0;
                var result = new Index();
                var chains = new Dictionary<Type, List<(int mod, Def def)>[]>();
                foreach (var mod in ModsInOrder())
                {
                    result.Mods.Add(mod.ToString());
                    foreach (var def in mod.AllDefs)
                    {
                        Add(result, chains, result.Mods.Count - 1, def);
                    }
                }
                result.Mods.Add("Patches");
                foreach (var def in LoadedModManager.PatchedDefsForReading)
                {
                    Add(result, chains, result.Mods.Count - 1, def);
                }
                return result;
            }
            catch (Exception e)
            {
                leftAlone = $"{e.GetType().Name}: {e.Message}";
                RLOLog.Warning($"{Feature}: the defs could not be sorted ahead, the original code runs: {e}");
                return null;
            }
            finally
            {
                ticks = Stopwatch.GetTimestamp() - start;
            }
        }

        private static IEnumerable<ModContentPack> ModsInOrder() =>
            LoadedModManager.RunningMods.OrderBy(m => m.OverwritePriority).ThenBy(m => LoadedModManager.RunningModsListForReading.IndexOf(m));

        private static void Add(Index result, Dictionary<Type, List<(int mod, Def def)>[]> chains, int mod, Def def)
        {
            if (def == null)
            {
                return;
            }
            var type = def.GetType();
            if (!chains.TryGetValue(type, out var chain))
            {
                var buckets = new List<List<(int mod, Def def)>>();
                for (var t = type; t != typeof(Def); t = t.BaseType)
                {
                    if (!result.Buckets.TryGetValue(t, out var bucket))
                    {
                        result.Buckets[t] = bucket = new List<(int mod, Def def)>();
                    }
                    buckets.Add(bucket);
                }
                chains[type] = chain = buckets.ToArray();
            }
            foreach (var bucket in chain)
            {
                bucket.Add((mod, def));
            }
            defs++;
        }

        public static bool Prefix(Type __0)
        {
            var ready = index.Value;
            if (ready == null || __0 == typeof(Def) || __0.ContainsGenericParameters)
            {
                return true;
            }
            ready.Buckets.TryGetValue(__0, out var bucket);
            if (DevSwitches.Verify && !(bool)GenGeneric.InvokeStaticGenericMethod(typeof(DefBuckets), __0, nameof(SameAsOriginal), ready, bucket))
            {
                return true;
            }
            if (bucket == null)
            {
                Interlocked.Increment(ref empty);
                return false;
            }
            Interlocked.Increment(ref filled);
            GenGeneric.InvokeStaticGenericMethod(typeof(DefBuckets), __0, nameof(Fill), ready, bucket);
            return false;
        }

        private static void Fill<T>(Index ready, List<(int mod, Def def)> bucket) where T : Def
        {
            var add = AccessTools.MethodDelegate<Action<T, string>>(GenGeneric.MethodOnGenericType(typeof(DefDatabase<>), typeof(T), addDef));
            var names = new HashSet<string>();
            var patches = ready.Mods.Count - 1;
            var current = -1;
            foreach (var (mod, def) in bucket)
            {
                if (mod != current)
                {
                    current = mod;
                    names.Clear();
                }
                if (mod != patches && !names.Add(def.defName))
                {
                    Log.Error("Mod " + ready.Mods[mod] + " has multiple " + typeof(T) + "s named " + def.defName + ". Skipping.");
                    continue;
                }
                add((T)def, ready.Mods[mod]);
            }
        }

        private static bool SameAsOriginal<T>(Index ready, List<(int mod, Def def)> bucket) where T : Def
        {
            Interlocked.Increment(ref verified);
            var expected = ModsInOrder().SelectMany((mod, i) => GenDefDatabase.DefsToGoInDatabase<T>(mod).Select(def => (i, (Def)def)))
                .Concat(LoadedModManager.PatchedDefsForReading.OfType<T>().Select(def => (ready.Mods.Count - 1, (Def)def)));
            if (expected.SequenceEqual(bucket ?? new List<(int mod, Def def)>(), EqualityComparer<(int mod, Def def)>.Create((a, b) => a.mod == b.mod && ReferenceEquals(a.def, b.def))))
            {
                return true;
            }
            mismatches.Report($"{typeof(T).FullName} would get other defs or another order; the original code fills it");
            return false;
        }

        private static string Stats() => leftAlone != null
            ? $"{Feature}: left to the original code ({leftAlone})"
            : $"{Feature}: {defs:N0} defs sorted in {StartupPhaseFixes.Seconds(ticks) * 1000:F0} ms, {filled} databases filled, {empty} def types without defs skipped"
                + (DevSwitches.Verify ? $", verify {verified} checked, {mismatches.Count} mismatches" : "");
    }
}
#endif

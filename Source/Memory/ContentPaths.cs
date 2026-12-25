#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using HarmonyLib;
using KTrie;

namespace RimWorldLoadingOptimizer
{
    public static class ContentPaths
    {
        public const string Feature = "Compact content path lists";

        private sealed class Paths
        {
            public readonly List<string> Added = new List<string>();
            public int[] Order;

            public List<string> Under(string prefix)
            {
                var order = Order;
                if (order == null)
                {
                    order = Enumerable.Range(0, Added.Count).ToArray();
                    Array.Sort(order, (a, b) => string.CompareOrdinal(Added[a], Added[b]));
                    Order = order;
                }
                int from = 0, to = order.Length;
                while (from < to)
                {
                    var middle = (from + to) / 2;
                    if (string.CompareOrdinal(Added[order[middle]], prefix) < 0)
                    {
                        from = middle + 1;
                    }
                    else
                    {
                        to = middle;
                    }
                }
                while (to < order.Length && Added[order[to]].StartsWith(prefix, StringComparison.Ordinal))
                {
                    to++;
                }
                var found = new List<string>(to - from);
                if (to > from)
                {
                    var matches = order[from..to];
                    Array.Sort(matches);
                    Walk(matches.Select(i => Added[i]).Distinct().ToList(), prefix.Length, found);
                }
                return found;
            }
        }

        private static readonly ConditionalWeakTable<StringTrieSet, Paths> sets = new ConditionalWeakTable<StringTrieSet, Paths>();
        public static readonly MismatchLog Mismatches = new MismatchLog("content paths");
        private static AccessTools.FieldRef<StringTrieSet, TrieSet<char>> inner;
        private static AccessTools.FieldRef<TrieSet<char>, IEqualityComparer<char>> comparer;
        private static SelfCheck check;
        private static int names, lists, searches, restored;

        public static void Install(Harmony harmony)
        {
            var add = AccessTools.Method(typeof(StringTrieSet), nameof(StringTrieSet.Add));
            var find = AccessTools.Method(typeof(StringTrieSet), nameof(StringTrieSet.GetByPrefix));
            inner = AccessTools.FieldRefAccess<StringTrieSet, TrieSet<char>>("_trie");
            comparer = AccessTools.FieldRefAccess<TrieSet<char>, IEqualityComparer<char>>("_comparer");
            check = new SelfCheck(Feature, VersionCheck.Code(add, find,
                AccessTools.Method(typeof(TrieSet<char>), "Add"),
                AccessTools.Method(typeof(TrieSet<char>), "GetByPrefix", new[] { typeof(IEnumerable<char>) })), 50);
            if (check.IsOff)
            {
                return;
            }
            foreach (var name in new[] { "get_Count", "GetEnumerator", "AddRange", "Contains", "CopyTo", "Remove" })
            {
                harmony.InstallPatch(AccessTools.Method(typeof(StringTrieSet), name), prefix: new HarmonyMethod(typeof(ContentPaths), nameof(Restore)));
            }
            harmony.InstallPatch(AccessTools.Method(typeof(StringTrieSet), nameof(StringTrieSet.Clear)), prefix: new HarmonyMethod(typeof(ContentPaths), nameof(Forget)));
            harmony.InstallPatch(find, prefix: new HarmonyMethod(typeof(ContentPaths), nameof(Find)));
            harmony.InstallPatch(add, prefix: new HarmonyMethod(typeof(ContentPaths), nameof(Add)));
            StartupPhaseFixes.Reports.Add(() => $"content paths: {names} names in {lists} lists without a search tree, {searches} searches, {restored} trees rebuilt, {Mismatches.Count} mismatches");
        }

        public static bool Add(StringTrieSet __instance, string item)
        {
            if (item == null)
            {
                return true;
            }
            if (!sets.TryGetValue(__instance, out var paths))
            {
                var trie = inner(__instance);
                if (check.IsOff || trie.Count > 0 || !ReferenceEquals(comparer(trie), EqualityComparer<char>.Default))
                {
                    return true;
                }
                sets.Add(__instance, paths = new Paths());
                lists++;
            }
            paths.Added.Add(item);
            paths.Order = null;
            Interlocked.Increment(ref names);
            return false;
        }

        public static bool Find(StringTrieSet __instance, string prefix, ref IEnumerable<string> __result)
        {
            if (prefix == null || !sets.TryGetValue(__instance, out var paths))
            {
                return true;
            }
            if (check.IsOff)
            {
                Restore(__instance);
                return true;
            }
            searches++;
            var found = paths.Under(prefix);
            if (DevSwitches.Verify || check.IsChecking && found.Count > 1)
            {
                var original = new TrieSet<char>();
                original.AddRange(paths.Added.Distinct());
                var expected = original.GetByPrefix(prefix).Select(p => new string(p.ToArray())).ToList();
                var same = found.SequenceEqual(expected);
                if (!same)
                {
                    Mismatches.Report(prefix);
                }
                check.Report(same, $"paths under {prefix}");
                found = expected;
            }
            __result = found;
            return false;
        }

        public static void Forget(StringTrieSet __instance) => sets.Remove(__instance);

        public static void Restore(StringTrieSet __instance)
        {
            if (sets.TryGetValue(__instance, out var paths))
            {
                sets.Remove(__instance);
                inner(__instance).AddRange(paths.Added.Distinct());
                restored++;
            }
        }

        private static void Walk(List<string> paths, int depth, List<string> into)
        {
            while (paths.Count > 1 && paths.All(p => p.Length > depth && p[depth] == paths[0][depth]))
            {
                depth++;
            }
            if (paths.Count == 1)
            {
                into.Add(paths[0]);
                return;
            }
            into.AddRange(paths.Where(p => p.Length == depth));
            var children = paths.Where(p => p.Length > depth).GroupBy(p => p[depth]).Select(g => g.ToList()).ToList();
            for (var i = 0; i < children.Count; i++)
            {
                Walk(children[i == 0 ? 0 : children.Count - i], depth + 1, into);
            }
        }
    }
}
#endif

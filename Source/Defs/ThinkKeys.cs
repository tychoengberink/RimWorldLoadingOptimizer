using System;
using System.Collections.Generic;
using HarmonyLib;
using Verse;
using Verse.AI;

namespace RimWorldLoadingOptimizer
{
    public static class ThinkKeys
    {
        private static HashSet<int> assignedKeys;
        private static Action<ThinkNode, int> setKey;
        private static readonly Dictionary<long, (int key, uint step)> resume = new Dictionary<long, (int, uint)>();
        private static bool installed;
        private static SelfCheck check;
        private static Fingerprint.Guard guard;
        private static long calls, resumed, steps, savedSteps;
        private static readonly MismatchLog mismatches = new MismatchLog("think key");

#if RW17
        public static void Trim() => assignedKeys?.TrimExcess();

#endif
        public static void Install(Harmony harmony)
        {
            var assign = AccessTools.Method(typeof(ThinkTreeKeyAssigner), nameof(ThinkTreeKeyAssigner.AssignSingleKey));
            var next = AccessTools.Method(typeof(ThinkTreeKeyAssigner), "NextUnusedKeyFor");
            check = new SelfCheck("Think tree keys", VersionCheck.Code(
                assign,
                next,
                AccessTools.PropertyGetter(typeof(Rand), nameof(Rand.Int)),
                AccessTools.Method(typeof(Rand), nameof(Rand.PushState), new[] { typeof(int) }),
                AccessTools.Method(typeof(Gen), nameof(Gen.HashCombineInt), new[] { typeof(int), typeof(int) }),
                AccessTools.Method(typeof(GenText), nameof(GenText.StableStringHash))));
            assignedKeys = (HashSet<int>)AccessTools.Field(typeof(ThinkTreeKeyAssigner), "assignedKeys").GetValue(null);
            setKey = AccessTools.MethodDelegate<Action<ThinkNode, int>>(AccessTools.Method(typeof(ThinkNode), "SetUniqueSaveKey"));
            guard = new Fingerprint.Guard(assign, next);
            harmony.InstallPatch(assign, prefix: new HarmonyMethod(typeof(ThinkKeys), nameof(AssignSingleKeyPrefix)),
                postfix: new HarmonyMethod(typeof(ThinkKeys), nameof(AssignSingleKeyPostfix)));
            harmony.InstallPatch(AccessTools.Method(typeof(ThinkTreeKeyAssigner), nameof(ThinkTreeKeyAssigner.Reset)), postfix: new HarmonyMethod(typeof(ThinkKeys), nameof(ResetPostfix)));
            installed = true;
        }

        public static void ResetPostfix()
        {
            resume.Clear();
        }

        public static bool AssignSingleKeyPrefix(ThinkNode node, int startHash, out (bool checking, long id, int key, uint step) __state)
        {
            __state = default;
            if (check.IsOff || !guard.Ours)
            {
                return true;
            }
            var pathHash = 0;
            for (var ancestor = node; ancestor != null; ancestor = ancestor.parent)
            {
                pathHash = Gen.HashCombineInt(pathHash, GenText.StableStringHash(ancestor.GetType().Name));
            }
            var seed = (uint)startHash;
            var id = ((long)startHash << 32) | (uint)pathHash;
            var key = pathHash;
            var step = 0u;
            if (resume.TryGetValue(id, out var state))
            {
                key = state.key;
                step = state.step;
                resumed++;
                savedSteps += step;
            }
            while (assignedKeys.Contains(key))
            {
                key ^= MurmurHash.GetInt(seed, step++);
                steps++;
            }
            if (DevSwitches.Verify || check.IsChecking)
            {
                __state = (true, id, key, step);
                return true;
            }
            assignedKeys.Add(key);
            resume[id] = (key, step);
            setKey(node, key);
            calls++;
            return false;
        }

        public static void AssignSingleKeyPostfix(ThinkNode node, (bool checking, long id, int key, uint step) __state)
        {
            if (!__state.checking)
            {
                return;
            }
            calls++;
            var same = node.UniqueSaveKey == __state.key;
            check.Report(same, $"think key of {node.GetType().Name}");
            if (same)
            {
                resume[__state.id] = (__state.key, __state.step);
                return;
            }
            resume.Remove(__state.id);
            mismatches.Report($"{node.GetType().FullName}: fast {__state.key}, original {node.UniqueSaveKey}");
        }

        public static string Stats()
        {
            return installed
                ? $"think keys: {calls} single assigns, {resumed} resumed, {steps} probes, {savedSteps} probes skipped, {mismatches.Count} verify mismatches" + (guard.Blocked ? " (left to vanilla: other patches present)" : "")
                : "think keys: off";
        }
    }
}

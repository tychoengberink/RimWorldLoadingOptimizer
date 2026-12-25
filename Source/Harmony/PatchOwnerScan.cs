#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Text;
using HarmonyLib;

namespace RimWorldLoadingOptimizer
{
    public static class PatchOwnerScan
    {
        private const string Feature = "Harmony patch owner lookups";
        private static Dictionary<MethodBase, byte[]> state;
        private static long passed, read;
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);

        public static void Install(Harmony harmony)
        {
            var shared = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState");
            state = shared == null ? null : AccessTools.Field(shared, "state")?.GetValue(null) as Dictionary<MethodBase, byte[]>;
            var targets = new[]
            {
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.HasAnyPatches), new[] { typeof(string) }),
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.GetPatchedMethods), Type.EmptyTypes),
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.UnpatchAll), new[] { typeof(string) }),
            };
            var all = AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.GetAllPatchedMethods), Type.EmptyTypes);
            var info = AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.GetPatchInfo), new[] { typeof(MethodBase) });
            if (state == null || all == null || info == null || targets.Any(t => t == null))
            {
                VersionCheck.Skip(Feature, "a Harmony member it needs no longer exists");
                return;
            }
            foreach (var target in targets)
            {
                var each = target.Name == nameof(Harmony.UnpatchAll);
                if (VersionCheck.Pattern($"{Feature} ({target.Name})", target, code => VersionCheck.Calls(code, each ? info : all) == 1, "reads the patch state of every patched method once"))
                {
                    harmony.InstallPatch(target, transpiler: new HarmonyMethod(typeof(PatchOwnerScan), each ? nameof(EachTranspiler) : nameof(Transpiler)));
                }
            }
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {read} patch states read, {passed} skipped because the owner is not in them"
                + (DevSwitches.Verify ? $", {mismatches.Count} verify mismatches" : ""));
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var all = AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.GetAllPatchedMethods), Type.EmptyTypes);
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (!instruction.Calls(all))
                {
                    continue;
                }
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                if (!original.IsStatic)
                {
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.PropertyGetter(typeof(Harmony), nameof(Harmony.Id)));
                }
                yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PatchOwnerScan), nameof(OwnedBy)));
            }
        }

        public static IEnumerable<CodeInstruction> EachTranspiler(IEnumerable<CodeInstruction> instructions)
        {
            var info = AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.GetPatchInfo), new[] { typeof(MethodBase) });
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(info))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PatchOwnerScan), nameof(InfoIfOwned)));
                    continue;
                }
                yield return instruction;
            }
        }

        public static IEnumerable<MethodBase> OwnedBy(IEnumerable<MethodBase> methods, string owner)
        {
            var bytes = Bytes(owner);
            return bytes == null ? methods : methods.Where(m => MayOwn(m, owner, bytes));
        }

        public static Patches InfoIfOwned(MethodBase method, string owner)
        {
            var bytes = Bytes(owner);
            return bytes == null || MayOwn(method, owner, bytes) ? Harmony.GetPatchInfo(method) : null;
        }

        private static byte[] Bytes(string owner) => string.IsNullOrEmpty(owner) || !owner.All(WrittenAsIs) ? null : Encoding.UTF8.GetBytes(owner);

        private static bool WrittenAsIs(char c) => c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9' || c == '.' || c == '_' || c == '-' || c == ' ';

        private static bool MayOwn(MethodBase method, string owner, byte[] bytes)
        {
            byte[] saved;
            lock (state)
            {
                state.TryGetValue(method, out saved);
            }
            if (saved == null || saved.AsSpan().IndexOf(bytes) >= 0)
            {
                read++;
                return true;
            }
            passed++;
            if (DevSwitches.Verify && Harmony.GetPatchInfo(method)?.Owners.Contains(owner) == true)
            {
                mismatches.Report($"{owner} on {method.DeclaringType?.FullName}.{method.Name}");
                return true;
            }
            return false;
        }
    }
}
#endif

using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class ThingFilterDisallow
    {
        public const string Feature = "Thing filter removal loops";

        private static readonly int[] RemovalLoops = { 1, 3, 4, 5, 6, 7, 8, 10 };
        private static MethodInfo allDefs;
        private static AccessTools.FieldRef<ThingFilter, HashSet<ThingDef>> allowed;
        private static MethodBase[] guarded;
        private static Fingerprint.Guard guard;
        private static bool reported;
        private static long narrowed, full, scanned;

        public static void Install(Harmony harmony)
        {
            if (DevSwitches.FilterDigest)
            {
                MainMenu.Then(() => RLOLog.Detail("thing filter digest: " + Digest()));
            }
            if (DevSwitches.NoFilterLoops)
            {
                return;
            }
            var resolve = AccessTools.Method(typeof(ThingFilter), nameof(ThingFilter.ResolveReferences));
            allDefs = AccessTools.PropertyGetter(typeof(DefDatabase<ThingDef>), nameof(DefDatabase<ThingDef>.AllDefsListForReading));
            var field = AccessTools.Field(typeof(ThingFilter), "allowedDefs");
            var setAllow = AccessTools.Method(typeof(ThingFilter), nameof(ThingFilter.SetAllow), new[] { typeof(ThingDef), typeof(bool) });
            if (resolve == null || allDefs == null || setAllow == null || field == null || field.FieldType != typeof(HashSet<ThingDef>))
            {
                VersionCheck.Skip(Feature, "a method or field it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, resolve, code => DisallowsWhereExpected(code, setAllow), "walks every ThingDef in exactly eleven places, eight of them only to disallow"))
            {
                return;
            }
            allowed = AccessTools.FieldRefAccess<ThingFilter, HashSet<ThingDef>>(field);
#if RW17
            var changed = DevSwitches.HospitalityFilters ? AccessTools.Field(typeof(ThingFilter), "settingsChangedCallback") : null;
            if (changed?.FieldType == typeof(System.Action))
                callback = AccessTools.FieldRefAccess<ThingFilter, System.Action>(changed);
#endif
            guarded = new MethodBase[]
            {
                resolve,
                AccessTools.Method(typeof(ThingFilter), nameof(ThingFilter.Allows), new[] { typeof(ThingDef) }),
                setAllow,
            };
            harmony.InstallPatch(resolve, transpiler: new HarmonyMethod(typeof(ThingFilterDisallow), nameof(Transpiler)));
            StartupPhaseFixes.Reports.Add(Stats);
        }

        private static bool DisallowsWhereExpected(List<CodeInstruction> code, MethodInfo setAllow)
        {
            var seen = 0;
            for (var i = 0; i < code.Count; i++)
            {
                if (!code[i].Calls(allDefs))
                {
                    continue;
                }
                var set = code.FindIndex(i, c => c.Calls(setAllow));
                if (set < 0 || code[set - 1].opcode != (RemovalLoops.Contains(seen++) ? OpCodes.Ldc_I4_0 : OpCodes.Ldc_I4_1))
                {
                    return false;
                }
            }
            return seen == 11;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var seen = 0;
            var narrow = AccessTools.Method(typeof(ThingFilterDisallow), nameof(Candidates));
            foreach (var instruction in instructions)
            {
                if (instruction.Calls(allDefs) && RemovalLoops.Contains(seen++))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).WithLabels(instruction.labels).WithBlocks(instruction.blocks);
                    yield return new CodeInstruction(OpCodes.Call, narrow);
                    continue;
                }
                yield return instruction;
            }
        }

#if RW17
        private static AccessTools.FieldRef<ThingFilter, System.Action> callback;
        private static long guestLoops;

        private static System.Type GuestExtension()
        {
            if (MainMenu.Reached || callback == null) return null;
            var patches = Harmony.GetPatchInfo(guarded[1]);
            if (patches == null || patches.Prefixes.Count != 1 || patches.Postfixes.Count != 0 ||
                patches.Transpilers.Count != 0 || patches.Finalizers.Count != 0 ||
                patches.InnerPrefixes.Count != 0 || patches.InnerPostfixes.Count != 0 ||
                !Fingerprint.OnlyOurs(guarded[0]) || !Fingerprint.OnlyOurs(guarded[2])) return null;
            var prefix = patches.Prefixes[0];
            var method = prefix.PatchMethod;
            if (prefix.owner != "Orion.Hospitality" || method?.Name != "Prefix" ||
                method.DeclaringType?.FullName != "Hospitality.Patches.ThingFilter_Patch+ThingFilter_Allows_Patch" ||
                method.Module.ModuleVersionId != new System.Guid("0351e47e-2f51-4c83-b8cf-cd6a3692647c")) return null;
            return method.Module.Assembly.GetType("Hospitality.GuestBedExtension");
        }
#endif

        private static bool Usable(out System.Type extension)
        {
            extension = null;
            if ((guard ??= new Fingerprint.Guard(guarded)).Ours)
            {
                return true;
            }
#if RW17
            if (DevSwitches.HospitalityFilters) extension = GuestExtension();
            if (extension != null) return true;
#endif
            if (!reported)
            {
                reported = true;
                var owners = guarded.SelectMany(m => Harmony.GetPatchInfo(m)?.Owners ?? Enumerable.Empty<string>()).Where(o => o != RLOMod.HarmonyId).Distinct();
                RLOLog.Detail(Feature + ": another mod patches ThingFilter (" + string.Join(", ", owners) + "), the original loops run");
            }
            return false;
        }

        public static List<ThingDef> Candidates(ThingFilter filter)
        {
            var all = DefDatabase<ThingDef>.AllDefsListForReading;
            if (!Usable(out var extension))
            {
                return all;
            }
            var set = allowed(filter);
#if RW17
            if (extension != null)
            {
                var candidates = HospitalityCandidates.Select(all, set, extension, callback(filter) != null);
                if (candidates == all) Interlocked.Increment(ref full);
                else
                {
                    Interlocked.Increment(ref guestLoops);
                    Interlocked.Add(ref scanned, all.Count - candidates.Count);
                }
                return candidates;
            }
#endif
            var result = new List<ThingDef>(set.Count);
            foreach (var def in set)
            {
                if (def == null || def.index >= all.Count || all[def.index] != def)
                {
                    Interlocked.Increment(ref full);
                    return all;
                }
                result.Add(def);
            }
            result.Sort((a, b) => a.index.CompareTo(b.index));
            Interlocked.Increment(ref narrowed);
            Interlocked.Add(ref scanned, all.Count - result.Count);
            return result;
        }

        private static string Digest()
        {
            var filters = new List<(string, ThingFilter)>();
            foreach (var recipe in DefDatabase<RecipeDef>.AllDefsListForReading)
            {
                filters.Add(("fixed " + recipe.defName, recipe.fixedIngredientFilter));
                filters.Add(("default " + recipe.defName, recipe.defaultIngredientFilter));
            }
            foreach (var thing in DefDatabase<ThingDef>.AllDefsListForReading)
            {
                filters.Add(("fixedStorage " + thing.defName, thing.building?.fixedStorageSettings?.filter));
                filters.Add(("defaultStorage " + thing.defName, thing.building?.defaultStorageSettings?.filter));
            }
            var hash = 17L;
            var count = 0;
            foreach (var (name, filter) in filters)
            {
                if (filter == null)
                {
                    continue;
                }
                count++;
                var text = name + ":" + string.Join(",", filter.AllowedThingDefs.Select(d => d.defName).OrderBy(n => n, System.StringComparer.Ordinal));
                foreach (var c in text)
                {
                    hash = hash * 31 + c;
                }
            }
            return $"{count} filters, hash {hash:X16}";
        }

        public static string Stats() =>
#if RW17
            guestLoops > 0 ? $"thing filter removal loops: {guestLoops:N0} Hospitality loops narrowed, {scanned:N0} checks skipped, {full:N0} full scans" :
#endif
            guard?.Blocked == true ? Feature + ": off, another mod patches ThingFilter" : $"thing filter removal loops: {narrowed:N0} loops walked only the allowed defs ({scanned:N0} ThingDef checks skipped), {full:N0} walked every ThingDef";
    }
}

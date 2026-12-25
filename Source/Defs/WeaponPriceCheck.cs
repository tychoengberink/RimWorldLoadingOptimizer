#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class WeaponPriceCheck
    {
        public const string Feature = "Weapon price check of pawn kinds";
        private const float NoPrice = 9999999f;
        private static readonly object gate = new object();
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static readonly MethodInfo allDefs = AccessTools.PropertyGetter(typeof(DefDatabase<ThingDef>), nameof(DefDatabase<ThingDef>.AllDefs));
        private static Fingerprint.Guard guard;
        private static List<ThingDef> armed;
        private static int armedOf;
        private static List<ThingStuffPair> pairs;
        private static int pairCount;
        private static Dictionary<ThingDef, float> cheapest;

        public static void Install(Harmony harmony)
        {
            if (!Prefs.DevMode)
            {
                return;
            }
            var errors = AccessTools.EnumeratorMoveNext(AccessTools.DeclaredMethod(typeof(PawnKindDef), nameof(PawnKindDef.ConfigErrors)));
            var price = AccessTools.Method(typeof(PawnWeaponGenerator), nameof(PawnWeaponGenerator.CheapestNonDerpPriceFor));
            var derp = AccessTools.Method(typeof(PawnWeaponGenerator), nameof(PawnWeaponGenerator.IsDerpWeapon));
            if (!VersionCheck.Pattern(Feature, errors, code => VersionCheck.Calls(code, allDefs) == 1, "looks for the weapons of a pawn kind among all things"))
            {
                return;
            }
            guard = new Fingerprint.Guard(price, derp);
            harmony.InstallPatch(errors, transpiler: new HarmonyMethod(typeof(WeaponPriceCheck), nameof(Transpiler)));
            harmony.InstallPatch(price, prefix: new HarmonyMethod(typeof(WeaponPriceCheck), nameof(Prefix)), postfix: new HarmonyMethod(typeof(WeaponPriceCheck), nameof(Postfix)));
            MainMenu.UnpatchAfterStartup(errors);
            MainMenu.UnpatchAfterStartup(price);
            MainMenu.Then(Release);
        }

        private static void Release()
        {
            lock (gate)
            {
                armed = null;
                pairs = null;
                cheapest = null;
            }
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            IlScan.Replace(instructions, allDefs, AccessTools.Method(typeof(WeaponPriceCheck), nameof(Armed)));

        public static IEnumerable<ThingDef> Armed()
        {
            if (MainMenu.Reached)
            {
                return DefDatabase<ThingDef>.AllDefs;
            }
            lock (gate)
            {
                if (armed == null || armedOf != DefDatabase<ThingDef>.DefCount)
                {
                    armedOf = DefDatabase<ThingDef>.DefCount;
                    armed = DefDatabase<ThingDef>.AllDefsListForReading.Where(d => d.weaponTags != null).ToList();
                }
                return armed;
            }
        }

        public static bool Prefix(ThingDef weaponDef, ref float __result, out float? __state)
        {
            __state = null;
            if (MainMenu.Reached || weaponDef == null || !guard.Ours)
            {
                return true;
            }
            lock (gate)
            {
                var all = PawnWeaponGenerator.AllWeaponPairs;
                if (all == null)
                {
                    return true;
                }
                if (cheapest == null || !ReferenceEquals(all, pairs) || all.Count != pairCount)
                {
                    var prices = new Dictionary<ThingDef, float>();
                    foreach (var pair in all)
                    {
                        if (!prices.TryGetValue(pair.thing, out var lowest))
                        {
                            lowest = NoPrice;
                        }
                        prices[pair.thing] = pair.Price < lowest && !PawnWeaponGenerator.IsDerpWeapon(pair.thing, pair.stuff) ? pair.Price : lowest;
                    }
                    pairs = all;
                    pairCount = all.Count;
                    cheapest = prices;
                }
                __result = cheapest.TryGetValue(weaponDef, out var found) ? found : NoPrice;
            }
            __state = __result;
            return DevSwitches.Verify;
        }

        public static void Postfix(ThingDef weaponDef, float __result, float? __state)
        {
            if (DevSwitches.Verify && __state is float answered && answered != __result)
            {
                mismatches.Report($"{weaponDef.defName}: {answered} instead of {__result}");
            }
        }
    }
}
#endif

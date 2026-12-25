#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class LoadingScreenPictures
    {
        public const string Feature = "UI Rethemed loading screen pictures at the main menu";
        private const double IconMsPerFrame = 5;
        private static readonly Queue<ModMetaData> icons = new Queue<ModMetaData>();
        private static readonly Queue<Action> pictures = new Queue<Action>();
        private static readonly MethodInfo icon = AccessTools.PropertyGetter(typeof(ModMetaData), nameof(ModMetaData.Icon));
        private static Action[] steps;
        private static Action<long> report;
        private static Action<Exception> warn;
        private static long pictureTicks, iconTicks, longest;
        private static int iconCount;

        public static void Install(Harmony harmony)
        {
            var type = AccessTools.TypeByName("UIRethemed.LoadingScreen.StartupWarmUp");
            if (type == null)
            {
                return;
            }
            var make = AccessTools.DeclaredMethod(type, "MakePictures", Type.EmptyTypes);
            var reportMethod = AccessTools.DeclaredMethod(type, "Report", new[] { typeof(long) });
            var warnMethod = AccessTools.DeclaredMethod(type, "Warn", new[] { typeof(Exception) });
            if (make == null || reportMethod == null || warnMethod == null)
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            var own = new List<MethodInfo>();
            if (!VersionCheck.Pattern(Feature, make, code => FindSteps(code, type.Assembly, own, reportMethod, warnMethod), "only makes pictures")
                || !VersionCheck.Pattern(Feature, type.TypeInitializer, OnlyWarmsIcons, "only reads the icon of every active mod"))
            {
                return;
            }
            steps = own.Select(m => (Action)Delegate.CreateDelegate(typeof(Action), m)).ToArray();
            report = (Action<long>)Delegate.CreateDelegate(typeof(Action<long>), reportMethod);
            warn = (Action<Exception>)Delegate.CreateDelegate(typeof(Action<Exception>), warnMethod);
            harmony.InstallPatch(type.TypeInitializer, transpiler: new HarmonyMethod(typeof(LoadingScreenPictures), nameof(Transpiler)));
            harmony.InstallPatch(make, prefix: new HarmonyMethod(typeof(LoadingScreenPictures), nameof(Prefix)));
            MainMenu.Frame += MakeNext;
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {pictures.Count} pictures and {icons.Count} mod icons are made at the main menu, over several frames");
        }

        internal static bool FindSteps(List<CodeInstruction> code, Assembly mod, List<MethodInfo> found, MethodInfo report, MethodInfo warn)
        {
            foreach (var called in VersionCheck.Called(code).Where(m => m.DeclaringType.Assembly == mod && m != report && m != warn))
            {
                if (!(called is MethodInfo step) || !step.IsStatic || step.ReturnType != typeof(void) || step.GetParameters().Length > 0)
                {
                    return false;
                }
                found.Add(step);
            }
            return found.Count > 0;
        }

        private static bool OnlyWarmsIcons(List<CodeInstruction> code)
        {
            var read = code.FindIndex(i => i.operand is MethodInfo m && m == icon);
            return VersionCheck.Calls(code, icon) == 1 && code[read + 1].opcode == OpCodes.Pop;
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            IlScan.Replace(instructions, icon, AccessTools.Method(typeof(LoadingScreenPictures), nameof(Postpone)));

        public static Texture2D Postpone(ModMetaData mod)
        {
            icons.Enqueue(mod);
            return null;
        }

        [Hook]
        public static bool Prefix()
        {
            if (MainMenu.Reached)
            {
                return true;
            }
            foreach (var step in steps)
            {
                pictures.Enqueue(step);
            }
            return false;
        }

        private static void MakeNext()
        {
            var start = Stopwatch.GetTimestamp();
            var picture = pictures.Count > 0;
            try
            {
                if (picture)
                {
                    pictures.Dequeue()();
                }
                while (!picture && icons.Count > 0 && StartupPhaseFixes.Seconds(Stopwatch.GetTimestamp() - start) * 1000 < IconMsPerFrame)
                {
                    _ = icons.Dequeue().Icon;
                    iconCount++;
                }
            }
            catch (Exception e)
            {
                warn(e);
            }
            var spent = Stopwatch.GetTimestamp() - start;
            if (picture)
            {
                pictureTicks += spent;
                longest = Math.Max(longest, spent);
                if (pictures.Count == 0)
                {
                    report((long)(StartupPhaseFixes.Seconds(pictureTicks) * 1000));
                }
                return;
            }
            iconTicks += spent;
            if (icons.Count == 0)
            {
                MainMenu.Frame -= MakeNext;
                RLOLog.Detail($"{Feature}: {steps.Length} pictures in {StartupPhaseFixes.Seconds(pictureTicks):F2} s (longest {StartupPhaseFixes.Seconds(longest) * 1000:F0} ms) and {iconCount} mod icons in {StartupPhaseFixes.Seconds(iconTicks):F2} s");
            }
        }
    }
}
#endif

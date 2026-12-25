#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class VehiclePatternTextures
    {
        public const string Feature = "Vehicle Framework pattern textures";
        private static readonly Queue<object> waiting = new Queue<object>();
        private static MethodInfo make;
        private static AccessTools.FieldRef<object, object> made;
        private static FieldInfo path, wrap;
        private static int postponed;
        private static readonly string[] Directions = { "", "_north", "_east", "_south", "_west", "_northEast", "_southEast", "_southWest", "_northWest" };

        public static void Install(Harmony harmony)
        {
            var pattern = ModTypes.Find("Vehicles.PatternDef");
            if (pattern == null)
            {
                return;
            }
            var generate = AccessTools.DeclaredMethod(pattern, "GenerateMaterials");
            var recache = AccessTools.DeclaredMethod(pattern, "RecacheTextures", Type.EmptyTypes);
            var read = AccessTools.FirstMethod(pattern, m => m.Name == "get_Item");
            var textures = AccessTools.DeclaredField(pattern, "patterns");
            path = AccessTools.DeclaredField(pattern, "path");
            wrap = AccessTools.DeclaredField(pattern, "wrapMode");
            var play = AccessTools.DeclaredMethod(typeof(Root_Play), nameof(Root_Play.Start));
            var load = AccessTools.DeclaredMethod(typeof(GameDataSaveLoader), nameof(GameDataSaveLoader.LoadGame), new[] { typeof(string) });
            if (new object[] { generate, recache, read, textures, path, wrap, play, load }.Any(m => m == null))
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, read, code => VersionCheck.Calls(code, recache) == 1, "makes the textures of a pattern when they are first asked for")
                || !VersionCheck.Pattern(Feature, generate, code => VersionCheck.Calls(code, recache) == 2, "makes the textures of every pattern"))
            {
                return;
            }
            made = AccessTools.FieldRefAccess<object, object>(textures);
            make = recache;
            harmony.InstallPatch(generate, transpiler: new HarmonyMethod(typeof(VehiclePatternTextures), nameof(Transpiler)));
            foreach (var start in new[] { play, load })
            {
                harmony.InstallPatch(start, prefix: new HarmonyMethod(typeof(VehiclePatternTextures), nameof(MakeAll)) { priority = Priority.First });
            }
            MainMenu.UnpatchAfterStartup(generate);
            MainMenu.Frame += MakeNext;
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {postponed} patterns get theirs at the main menu, one per frame, or when they are first drawn");
        }

        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
            IlScan.Replace(instructions, make, AccessTools.Method(typeof(VehiclePatternTextures), nameof(Postpone)));

        public static void Postpone(object pattern)
        {
            if (made(pattern) != null || SharesTextures(pattern))
            {
                make.Invoke(pattern, null);
                return;
            }
            postponed++;
            waiting.Enqueue(pattern);
        }

        private static bool SharesTextures(object pattern)
        {
            var name = (string)path.GetValue(pattern);
            var mode = (TextureWrapMode)wrap.GetValue(pattern);
            var found = Directions.Select(d => ContentFinder<Texture2D>.Get(name + d, false)).ToArray();
            return found.Any(t => t != null && t.wrapMode != mode) && (found[0] == null || found[0].isReadable || found.Skip(1).Any(t => t != null));
        }

        [Hook]
        public static void MakeAll()
        {
            while (waiting.Count > 0)
            {
                MakeNext();
            }
        }

        private static void MakeNext()
        {
            if (waiting.Count == 0)
            {
                MainMenu.Frame -= MakeNext;
                return;
            }
            var pattern = waiting.Dequeue();
            if (made(pattern) != null)
            {
                return;
            }
            try
            {
                make.Invoke(pattern, null);
            }
            catch (Exception e)
            {
                RLOLog.Error($"{Feature}: {pattern}: {e}");
            }
        }
    }
}
#endif

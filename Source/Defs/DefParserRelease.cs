#if RW17
using System.Collections;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class DefParserRelease
    {
        public const string Feature = "def parsers released once the defs are read";
        private static IDictionary[] parsers;
        private static int released;

        public static void Install(Harmony harmony)
        {
            parsers = new[] { "parseMethods", "parseListItemMethods", "parseDefMethods" }
                .Select(name => AccessTools.DeclaredField(typeof(DirectXmlToObjectNew), name)?.GetValue(null) as IDictionary).ToArray();
            if (parsers.Contains(null))
            {
                VersionCheck.Skip(Feature, "the game no longer keeps its def parsers there");
                return;
            }
            harmony.InstallPatch(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ClearCachedPatches)), prefix: new HarmonyMethod(typeof(DefParserRelease), nameof(Release)));
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {released} generated methods, so the runtime no longer walks them for every Harmony patch");
        }

        [Hook]
        public static void Release()
        {
            released += parsers.Sum(p => p.Count);
            foreach (var parser in parsers)
            {
                parser.Clear();
            }
        }
    }
}
#endif

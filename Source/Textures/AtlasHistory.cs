#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    // Change only the deletion set. Waylith still computes and validates every page key.
    internal static class AtlasHistory
    {
        internal const string Feature = "Keep previous atlas pages";
        private const int Limit = 32;

        internal static void Install(Harmony harmony)
        {
            var store = AccessTools.TypeByName("Waylith.Rendering.TextureCacheStore");
            var strings = typeof(IReadOnlyCollection<string>);
            var sweep = store?.GetMethod("Sweep", new[] { strings, strings });
            if (sweep == null || !sweep.IsStatic || sweep.ReturnType != typeof(void) ||
                sweep.GetParameters()[1].Name != "usedKeys")
            {
                VersionCheck.Skip(Feature, "unrecognized texture cache cleanup");
                return;
            }
            harmony.InstallPatch(sweep, prefix: new HarmonyMethod(typeof(AtlasHistory), nameof(BeforeSweep)));
        }

        public static void BeforeSweep(ref IReadOnlyCollection<string> usedKeys)
        {
            try
            {
                var path = Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "previous-atlas-keys.txt");
                usedKeys = Rotate(path, usedKeys);
            }
            catch (Exception e)
            {
                RLOLog.Warning($"{Feature}: using normal cleanup ({e.Message})");
            }
        }

        private static bool Valid(string key) => key?.Length == 64 && key.All(Uri.IsHexDigit);

        internal static IReadOnlyCollection<string> Rotate(string path, IReadOnlyCollection<string> current)
        {
            // Save only this boot's keys. Persisting the union would pin every past atlas.
            var snapshot = current.Where(Valid).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal)
                .Take(Limit).ToArray();
            var file = new FileInfo(path);
            var prior = file.Exists && file.Length <= Limit * 66
                ? File.ReadAllLines(path) : Array.Empty<string>();
            if (prior.SequenceEqual(snapshot)) return current;

            Directory.CreateDirectory(file.DirectoryName);
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllLines(temp, snapshot);
                File.Move(temp, path, true);
            }
            finally
            {
                File.Delete(temp);
            }
            return prior.Length == 0 || prior.Length > Limit || !prior.All(Valid)
                ? current : current.Union(prior, StringComparer.Ordinal).ToArray();
        }
    }
}
#endif

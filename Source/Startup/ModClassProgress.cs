#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class ModClassProgress
    {
        private static Dictionary<Type, Mod> made;
        private static int[] needed;
        private static Type[] expected;
        private static volatile Tuple<int, int> counted = Tuple.Create(0, 0);
        private static volatile bool all;
        private static string modList;

        public static void Install(Harmony harmony)
        {
            var load = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.LoadModXML));
            var classes = AccessTools.Field(typeof(LoadedModManager), "runningModClasses")?.GetValue(null) as Dictionary<Type, Mod>;
            if (load == null || classes == null)
            {
                VersionCheck.Skip("Work alongside the mod constructors", "a method it needs no longer exists");
                return;
            }
            var mods = LoadedModManager.RunningModsListForReading;
            var owners = new Dictionary<Assembly, int>();
            for (var i = 0; i < mods.Count; i++)
            {
                foreach (var assembly in mods[i].assemblies.loadedAssemblies)
                {
                    owners.TryAdd(assembly, i);
                }
            }
            expected = typeof(Mod).InstantiableDescendantsAndSelf().ToArray();
            needed = Needed(mods.Count, expected.Select(t => owners.GetValueOrDefault(t.Assembly, -1)));
            harmony.InstallPatch(load, prefix: new HarmonyMethod(typeof(ModClassProgress), nameof(AllMade)) { priority = Priority.First });
            made = classes;
        }

        public static bool Known => made != null;

        public static int Made
        {
            get
            {
                if (all || made == null)
                {
                    return all ? int.MaxValue : 0;
                }
                var added = made.Count;
                var last = counted;
                if (added != last.Item1)
                {
                    counted = last = Tuple.Create(added, expected.Count(made.ContainsKey));
                }
                return last.Item2;
            }
        }

        public static bool Passed(int mod) => all || made != null && Made >= needed[mod];

        public static void WaitFor(int mod)
        {
            while (!Passed(mod))
            {
                Thread.Sleep(2);
            }
        }

        [Hook]
        public static void AllMade() => all = true;

        public static string ModList() => modList ??= HashOfMods();

        private static string HashOfMods()
        {
            var text = new StringBuilder(RimWorld.VersionControl.CurrentVersionStringWithRev);
            foreach (var mod in LoadedModManager.RunningModsListForReading)
            {
                text.Append('\n').Append(mod.PackageId);
                foreach (var assembly in mod.assemblies.loadedAssemblies)
                {
                    text.Append(' ').Append(assembly.ManifestModule.ModuleVersionId);
                }
            }
            return Hash(text.ToString());
        }

        public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }
}
#endif

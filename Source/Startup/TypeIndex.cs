using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimWorldLoadingOptimizer
{
    public static class TypeIndex
    {
        private static readonly object gate = new object();
        private static readonly Dictionary<string, Type> byFullName = new Dictionary<string, Type>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Type> byName = new Dictionary<string, Type>(StringComparer.Ordinal);
        private static readonly Dictionary<string, Type> found = new Dictionary<string, Type>(StringComparer.Ordinal);
        private static readonly HashSet<Assembly> indexed = new HashSet<Assembly>();

        public static int Lookups;
        public static int CachedHits;
        public static readonly MismatchLog Mismatches = new MismatchLog("type index");
        private static SelfCheck check;
        [ThreadStatic] private static bool bypass;

        public static void Install(Harmony harmony)
        {
            check = new SelfCheck("TypeByName index", VersionCheck.Code(
                AccessTools.Method(typeof(AccessTools), nameof(AccessTools.TypeByName)),
                AccessTools.Method(typeof(AccessTools), nameof(AccessTools.AllTypes)),
                AccessTools.Method(typeof(AccessTools), nameof(AccessTools.AllAssemblies))), 25);
            harmony.InstallPatch(AccessTools.Method(typeof(AccessTools), nameof(AccessTools.TypeByName)), prefix: new HarmonyMethod(typeof(TypeIndex), nameof(Prefix)) { priority = Priority.Last });
#if RW17
            System.Threading.Tasks.Task.Run(IndexAhead);
#endif
        }

#if RW17
        private static void IndexAhead()
        {
            try
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    lock (gate)
                    {
                        Add(assembly);
                    }
                }
            }
            catch (Exception e)
            {
                RLOLog.Detail($"type index: not built ahead ({e.Message}); the first lookup that needs it builds the rest");
            }
        }
#endif

        private static void Add(Assembly assembly)
        {
            if (indexed.Contains(assembly) || assembly.FullName.StartsWith("Microsoft.VisualStudio", StringComparison.Ordinal))
            {
                return;
            }
            var types = AccessTools.GetTypesFromAssembly(assembly);
            indexed.Add(assembly);
            foreach (var type in types)
            {
                var fullName = type.FullName;
                if (fullName != null && !byFullName.ContainsKey(fullName))
                {
                    byFullName[fullName] = type;
                }
                if (!byName.ContainsKey(type.Name))
                {
                    byName[type.Name] = type;
                }
            }
        }

        private static bool TryIndexed(string name, out Type type)
        {
            type = null;
            lock (gate)
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (!indexed.Contains(assembly))
                    {
                        try
                        {
                            Add(assembly);
                        }
                        catch
                        {
                            return false;
                        }
                    }
                }
                Lookups++;
                if (!byFullName.TryGetValue(name, out type))
                {
                    byName.TryGetValue(name, out type);
                }
                return true;
            }
        }

        public static bool Prefix(string name, ref Type __result)
        {
            if (bypass || check.IsOff || string.IsNullOrEmpty(name) || name.IndexOf('[') >= 0 || name.IndexOf(',') >= 0)
            {
                return true;
            }
            lock (gate)
            {
                if (found.TryGetValue(name, out var cached))
                {
                    CachedHits++;
                    __result = Checked(name, cached);
                    return false;
                }
            }
            var type = typeof(AccessTools).Assembly.GetType(name, false) ?? typeof(object).Assembly.GetType(name, false);
            if (type == null)
            {
                foreach (var assembly in AccessTools.AllAssemblies())
                {
                    type = assembly.GetType(name, false);
                    if (type != null)
                    {
                        break;
                    }
                }
            }
            if (type == null)
            {
                if (!TryIndexed(name, out type))
                {
                    return true;
                }
            }
            type = Checked(name, type);
            if (type != null && type.FullName == name)
            {
                lock (gate)
                {
                    found[name] = type;
                }
            }
            __result = type;
            return false;
        }

        private static Type Checked(string name, Type type)
        {
            if (!DevSwitches.Verify && !check.IsChecking)
            {
                return type;
            }
            Type original;
            bypass = true;
            try
            {
                original = AccessTools.TypeByName(name);
            }
            finally
            {
                bypass = false;
            }
            check.Report(original == type, $"type {name}");
            if (original != type)
            {
                Mismatches.Report($"{name}: {type} vs {original}");
            }
            return original;
        }

        public static string Stats() => $"type index: {Lookups} slow-path lookups, {CachedHits} cached hits, {byFullName.Count} types, {Mismatches.Count} verify mismatches";
    }
}

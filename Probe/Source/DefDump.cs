using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Verse;

namespace MenuProbe
{
    public static class DefDump
    {
        private const ulong Seed = 14695981039346656037UL, Prime = 1099511628211UL;
        private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new ConcurrentDictionary<Type, FieldInfo[]>();
        private static readonly bool Detail = Environment.GetEnvironmentVariable("MENUPROBE_DEFS_DETAIL") != null;

        public static void Run(string path)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var lines = new List<string>();
            foreach (var type in GenDefDatabase.AllDefTypesWithDatabases().OrderBy(t => t.FullName, StringComparer.Ordinal))
            {
                var defs = GenDefDatabase.GetAllDefsInDatabaseForDef(type).ToList();
                lines.Add($"{type.FullName}\t#order\t{Hash(string.Join("|", defs.Select(d => d.defName))):x}\t{defs.Count}");
                var made = new string[defs.Count];
                System.Threading.Tasks.Parallel.For(0, defs.Count, i => made[i] = Line(type, defs[i]));
                lines.AddRange(made);
            }
            File.WriteAllLines(path, lines);
            Log.Message($"[DefDump] {lines.Count} lines in {clock.Elapsed.TotalSeconds:F1} s");
        }

        private static string Line(Type type, Def def)
        {
            var text = new StringBuilder(type.FullName).Append('\t').Append(def.defName);
            foreach (var field in Of(def.GetType()))
            {
                ulong hash;
                try { hash = Value(field.GetValue(def), new HashSet<object>(ReferenceEqualityComparer.Instance) { def }, 0); }
                catch (Exception e) { hash = Hash(e.GetType().Name); }
                text.Append('\t').Append(field.Name).Append('=').Append((hash & 0xffffff).ToString("x"));
            }
            return text.ToString();
        }

        private static FieldInfo[] Of(Type type) => Fields.GetOrAdd(type, t =>
        {
            var all = new List<FieldInfo>();
            for (var at = t; at != null && at != typeof(object); at = at.BaseType)
                all.AddRange(at.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly));
            return all.OrderBy(f => f.DeclaringType.FullName + f.Name, StringComparer.Ordinal).ToArray();
        });

        private static ulong Hash(string text) { var h = Seed; foreach (var c in text) h = (h ^ c) * Prime; return h; }

        private static ulong Value(object value, HashSet<object> path, int depth)
        {
            switch (value)
            {
                case null: return 1;
                case string s: return Hash(s);
                case Def d: return depth == 0 && path.Contains(d) ? 2 : Hash(d.GetType().FullName + d.defName);
                case Type t: return Hash(t.FullName ?? t.Name);
                case Enum e: return Hash(e.ToString());
                case UnityEngine.Object o: return Hash(o.GetType().Name);
                case Delegate _: case MemberInfo _: case WeakReference _: case System.Threading.Thread _: case System.Xml.XmlNode _: case ModContentPack _: case Mod _: case Pawn _: case Map _: return 3;
                case IFormattable f when value.GetType().IsPrimitive || value is decimal: return Hash(f.ToString(null, CultureInfo.InvariantCulture));
                case bool b: return b ? 5UL : 6UL;
            }
            var type = value.GetType();
            if (depth > 9) return Hash(type.FullName);
            if (!type.IsValueType && !path.Add(value)) return 7;
            try
            {
                if (value is IDictionary map)
                {
                    ulong sum = Hash("map");
                    foreach (DictionaryEntry entry in map) sum += Value(entry.Key, path, depth + 1) * 31 ^ Value(entry.Value, path, depth + 1) * Prime;
                    return sum;
                }
                if (value is IList list)
                {
                    var h = Hash("list");
                    foreach (var item in list) h = (h ^ Value(item, path, depth + 1)) * Prime;
                    return h;
                }
                if (value is IEnumerable set && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(HashSet<>))
                {
                    var sum = Hash("set");
                    foreach (var item in set) sum += Value(item, path, depth + 1) * Prime;
                    return sum;
                }
                if (type.Namespace != null && (type.Namespace.StartsWith("System") || type.Namespace.StartsWith("Waylith") || type.Namespace.StartsWith("HarmonyLib"))) return Hash(type.Name);
                var all = Hash(type.FullName);
                foreach (var field in Of(type)) all = (all ^ Value(field.GetValue(value), path, depth + 1)) * Prime;
                return all;
            }
            finally { if (!type.IsValueType) path.Remove(value); }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text;

namespace MenuProbe
{
    public static unsafe class HeapWalk
    {
        private struct Item { public nint Obj; public nint Owner; public int Root; }
        private sealed class Sum { public long Count, Bytes, Large; }

        private static nint* pages;
        private static Item* stack;
        private static long top, capacity;
        private static readonly Dictionary<nint, Sum> types = new Dictionary<nint, Sum>();
        private static readonly Dictionary<nint, Sum> owners = new Dictionary<nint, Sum>();
        private static readonly Dictionary<nint, bool> system = new Dictionary<nint, bool>();
        private static readonly List<string> rootNames = new List<string>();
        private static readonly List<Sum> roots = new List<Sum>();
        private static readonly List<(nint mt, long size, nint owner, int root)> large = new List<(nint, long, nint, int)>();

        private static bool Seen(nint o)
        {
            var i = (ulong)o >> 20;
            if (i >= 1UL << 27) return true;
            if (pages[i] == 0) pages[i] = (nint)NativeMemory.AllocZeroed(16384);
            var bit = ((ulong)o & 0xFFFFF) >> 3;
            var cell = (byte*)pages[i] + (bit >> 3);
            var mask = (byte)(1 << (int)(bit & 7));
            if ((*cell & mask) != 0) return true;
            *cell |= mask;
            return false;
        }

        private static void Push(nint o, nint owner, int root)
        {
            if (o == 0 || Seen(o)) return;
            if (top == capacity) { capacity *= 2; stack = (Item*)NativeMemory.Realloc(stack, (nuint)(capacity * sizeof(Item))); }
            stack[top++] = new Item { Obj = o, Owner = owner, Root = root };
        }

        private static Type TypeOf(nint mt) => Type.GetTypeFromHandle(RuntimeTypeHandle.FromIntPtr(mt));

        private static bool IsSystem(nint mt)
        {
            if (!system.TryGetValue(mt, out var r))
            {
                var t = TypeOf(mt);
                while (t != null && t.HasElementType) t = t.GetElementType();
                system[mt] = r = t == null || t.Assembly == typeof(object).Assembly || (t.Namespace ?? "").StartsWith("System");
            }
            return r;
        }

        private static Sum Get(Dictionary<nint, Sum> d, nint k) { if (!d.TryGetValue(k, out var s)) d[k] = s = new Sum(); return s; }

        private static void Drain()
        {
            while (top > 0)
            {
                var it = stack[--top];
                var o = it.Obj;
                var mt = *(nint*)o & ~(nint)7;
                var flags = *(uint*)mt;
                long size = *(uint*)(mt + 4);
                if ((flags & 0x80000000) != 0) size += (flags & 0xFFFF) * (long)*(uint*)(o + 8);
                size = (size + 7) & ~7L;
                if (mt == typeof(string).TypeHandle.Value) { var held = o; strings.Add(((string)(*(object*)&held), it.Owner)); }
                var t = Get(types, mt); t.Count++; t.Bytes += size;
                var r = roots[it.Root]; r.Count++; r.Bytes += size;
                var owner = IsSystem(mt) ? it.Owner : mt;
                var w = Get(owners, owner); w.Count++; w.Bytes += size;
                if (size >= 85000) { large.Add((mt, size, owner, it.Root)); w.Large += size; r.Large += size; t.Large += size; }
                if ((flags & 0x01000000) == 0) continue;
                var n = *(nint*)(mt - 8);
                if (n > 0)
                {
                    for (nint i = 0; i < n; i++)
                    {
                        var s = (nint*)(mt - 8 - 16 * (i + 1));
                        var p = (nint*)(o + s[1]);
                        var stop = (nint*)((byte*)p + s[0] + size);
                        for (; p < stop; p++) Push(*p, owner, it.Root);
                    }
                }
                else
                {
                    var s = (nint*)(mt - 24);
                    var p = (byte*)(o + s[1]);
                    var end = (byte*)(o + size - 8);
                    while (p < end)
                    {
                        for (nint i = 0; i > n; i--)
                        {
                            var v = (uint*)(s + i);
                            for (uint k = 0; k < v[0]; k++) { Push(*(nint*)p, owner, it.Root); p += 8; }
                            p += v[1];
                        }
                    }
                }
            }
        }

        private static bool IsFree(nint mt) => (*(uint*)mt & 0xFFFF) == 1 && *(uint*)(mt + 4) == 24 && (*(uint*)mt & 0x000C0000) == 0;

        private static bool Marked(nint* map, nint o)
        {
            var i = (ulong)o >> 20;
            if (i >= 1UL << 27 || map[i] == 0) return false;
            var bit = ((ulong)o & 0xFFFFF) >> 3;
            return (*((byte*)map[i] + (bit >> 3)) & (1 << (int)(bit & 7))) != 0;
        }

        private static long SizeOf(nint o, nint mt)
        {
            var flags = *(uint*)mt;
            long size = *(uint*)(mt + 4);
            if ((flags & 0x80000000) != 0) size += (flags & 0xFFFF) * (long)*(uint*)(o + 8);
            return (size + 7) & ~7L;
        }

        private static void Children(nint o, nint mt, long size, Action<nint> visit)
        {
            if ((*(uint*)mt & 0x01000000) == 0) return;
            var n = *(nint*)(mt - 8);
            if (n > 0)
            {
                for (nint i = 0; i < n; i++)
                {
                    var s = (nint*)(mt - 8 - 16 * (i + 1));
                    var p = (nint*)(o + s[1]);
                    var stop = (nint*)((byte*)p + s[0] + size);
                    for (; p < stop; p++) if (*p != 0) visit(*p);
                }
                return;
            }
            var t = (nint*)(mt - 24);
            var q = (byte*)(o + t[1]);
            var end = (byte*)(o + size - 8);
            while (q < end)
                for (nint i = 0; i > n; i--)
                {
                    var v = (uint*)(t + i);
                    for (uint k = 0; k < v[0]; k++) { if (*(nint*)q != 0) visit(*(nint*)q); q += 8; }
                    q += v[1];
                }
        }

        private static long walked;
        private static readonly List<(long at, long size)> gaps = new List<(long, long)>();
        private static readonly List<string> runs = new List<string>();
        private static int stops;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void Straight(Dictionary<nint, bool> freeMt, List<nint> rest, ref long live, ref long free, ref long restBytes)
        {
            while (true)
            {
                var at = walked;
                var mt = *(nint*)at & ~(nint)7;
                if (mt == 0)
                {
                    var limit = (at | 0xFFFFF) + 1;
                    while (at < limit && !Marked(pages, (nint)at)) at += 8;
                    if (at >= limit) return;
                    walked = at;
                    continue;
                }
                if (!freeMt.TryGetValue(mt, out var isFree)) freeMt[mt] = isFree = IsFree(mt);
                var size = SizeOf((nint)at, mt);
                if (isFree) { free += size; if (size > 1 << 20) gaps.Add((at, size)); }
                else
                {
                    live += size;
                    if (!Marked(pages, (nint)at)) { rest.Add((nint)at); restBytes += size; }
                }
                walked = at + size;
            }
        }

        private static string Doubles()
        {
            var text = new StringBuilder();
            var seen = new HashSet<string>(4000000);
            var byHolder = new Dictionary<string, (long count, long bytes, string sample)>();
            var string_ = typeof(string).TypeHandle.Value;
            long total = 0, doubled = 0, doubledBytes = 0;
            foreach (var (s, holder) in strings)
            {
                total++;
                if (seen.Add(s)) continue;
                var size = (22 + s.Length * 2 + 7) & ~7;
                doubled++; doubledBytes += size;
                var name = Name(holder);
                byHolder.TryGetValue(name, out var h);
                byHolder[name] = (h.count + 1, h.bytes + size, h.sample ?? (s.Length > 60 ? s.Substring(0, 60) : s).Replace('\n', ' '));
            }
            text.AppendLine($"== strings {total}, of which {doubled} double, {doubledBytes >> 20} MB");
            foreach (var h in byHolder.OrderByDescending(h => h.Value.bytes).Take(45)) text.AppendLine($"{h.Value.bytes >> 20,6} MB {h.Value.count,10}  {h.Key} | {h.Value.sample}");
            return text.ToString();
        }
        private static readonly List<(string s, nint holder)> strings = new List<(string, nint)>(6000000);

        private static string Rest()
        {
            var text = new StringBuilder();
            var rest = new List<nint>();
            long live = 0, free = 0, restBytes = 0, next = 0; var blocks = 0;
            var freeMt = new Dictionary<nint, bool>();
            for (var i = 0L; i < 1L << 27; i++)
            {
                if (pages[i] == 0) continue;
                var from = i << 20;
                if (next >= from + (1 << 20)) continue;
                long at = 0;
                if (next >= from) at = next;
                else for (var b = 0; b < 1 << 17; b++) { if (Marked(pages, (nint)(from + b * 8L))) { at = from + b * 8L; break; } }
                if (at == 0) continue;
                blocks++;
                walked = at; long live0 = live, free0 = free;
                try { Straight(freeMt, rest, ref live, ref free, ref restBytes); } catch (Exception) { stops++; }
                at = walked; runs.Add($"run {from:x}: {(walked - from) >> 20} MB long, {(live - live0) >> 20} MB objects, {(free - free0) >> 20} MB free");
                next = at;
            }
            text.AppendLine($"== whole heap: {live >> 20} MB objects, {free >> 20} MB free, {blocks} runs, {stops} ended by an error; not reached from statics {rest.Count} objects, {restBytes >> 20} MB");
            foreach (var r in runs) text.AppendLine(r);
            text.AppendLine($"{gaps.Count} gaps over 1 MB, {gaps.Sum(g => g.size) >> 20} MB: " + string.Join(", ", gaps.OrderByDescending(g => g.size).Take(40).Select(g => $"{g.at:x} {g.size >> 20}")));
            text.AppendLine($"server {System.Runtime.GCSettings.IsServerGC}, settings " + string.Join(", ", GC.GetConfigurationVariables().Select(v => v.Key + "=" + v.Value)));
            var byType = new Dictionary<nint, Sum>();
            var inner = (nint*)NativeMemory.AllocZeroed((nuint)(1UL << 27), 8);
            var saved = pages;
            foreach (var o in rest)
            {
                var mt = *(nint*)o & ~(nint)7; var size = SizeOf(o, mt);
                var t = Get(byType, mt); t.Count++; t.Bytes += size;
                pages = inner;
                Children(o, mt, size, c => { if (c != o) Seen(c); });
                pages = saved;
            }
            foreach (var t in byType.OrderByDescending(t => t.Value.Bytes).Take(50)) text.AppendLine($"{t.Value.Bytes >> 20,6} MB {t.Value.Count,10}  {Name(t.Key)}");
            var tops = rest.Where(o => !Marked(inner, o)).ToList();
            text.AppendLine($"== {tops.Count} of them that nothing else points to, with what only they hold");
            var held = new Dictionary<nint, Sum>();
            var done = (nint*)NativeMemory.AllocZeroed((nuint)(1UL << 27), 8);
            var todo = new Stack<nint>();
            var share = new Dictionary<nint, Dictionary<nint, Sum>>();
            void Hold(nint topMt, nint first)
            {
                var h = Get(held, topMt); h.Count++;
                if (!share.TryGetValue(topMt, out var kinds)) share[topMt] = kinds = new Dictionary<nint, Sum>();
                todo.Push(first);
                while (todo.Count > 0)
                {
                    var o = todo.Pop();
                    if (Marked(saved, o)) continue;
                    pages = done; var was = Seen(o); pages = saved;
                    if (was) continue;
                    var mt = *(nint*)o & ~(nint)7; var size = SizeOf(o, mt);
                    h.Bytes += size; var k = Get(kinds, mt); k.Count++; k.Bytes += size;
                    Children(o, mt, size, c => todo.Push(c));
                }
            }
            foreach (var o in tops) Hold(*(nint*)o & ~(nint)7, o);
            var loops = 0L;
            foreach (var o in rest) if (!Marked(done, o)) { loops++; Hold(-1, o); }
            foreach (var t in held.OrderByDescending(t => t.Value.Bytes).Take(40))
            {
                text.AppendLine($"{t.Value.Bytes >> 20,6} MB {t.Value.Count,10}  {(t.Key == -1 ? "(in a loop)" : Name(t.Key))}");
                if (t.Value.Bytes > 8 << 20) foreach (var k in share[t.Key].OrderByDescending(k => k.Value.Bytes).Take(10)) text.AppendLine($"              {k.Value.Bytes >> 20,6} MB {k.Value.Count,10}  {Name(k.Key)}");
            }
            return text.ToString();
        }

        private static string Name(nint mt) { try { return mt == 0 ? "(root)" : TypeOf(mt)?.ToString() + " [" + TypeOf(mt)?.Assembly.GetName().Name + "]"; } catch { return "?"; } }

        private struct Link { public nint Obj, Parent; }
        private static Link* links;
        private const ulong Mask = (1UL << 27) - 1;

        private static bool Join(nint o, nint parent)
        {
            var i = ((ulong)o >> 3) * 0x9E3779B97F4A7C15UL >> 37 & Mask;
            while (links[i].Obj != 0) { if (links[i].Obj == o) return false; i = (i + 1) & Mask; }
            links[i].Obj = o; links[i].Parent = parent;
            return true;
        }

        private static nint ParentOf(nint o)
        {
            var i = ((ulong)o >> 3) * 0x9E3779B97F4A7C15UL >> 37 & Mask;
            while (links[i].Obj != 0) { if (links[i].Obj == o) return links[i].Parent; i = (i + 1) & Mask; }
            return 0;
        }

        private static string Paths(List<(string name, object value)> fields, Func<Type, bool> wanted, int most)
        {
            links = (Link*)NativeMemory.AllocZeroed((nuint)(1UL << 27), (nuint)sizeof(Link));
            var queue = (nint*)NativeMemory.Alloc((nuint)(80L << 20) * 8);
            long head = 0, tail = 0;
            for (var f = 0; f < fields.Count; f++)
            {
                var local = fields[f].value;
                var o = *(nint*)Unsafe.AsPointer(ref local);
                if (Join(o, -(f + 1))) queue[tail++] = o;
            }
            var hit = new Dictionary<nint, List<nint>>();
            var isWanted = new Dictionary<nint, bool>();
            var xml = new Dictionary<nint, bool>();
            var holders = new List<(nint holder, nint node)>();
            bool Xml(nint mt) { if (!xml.TryGetValue(mt, out var x)) xml[mt] = x = typeof(System.Xml.XmlNode).IsAssignableFrom(TypeOf(mt)); return x; }
            while (head < tail)
            {
                var o = queue[head++];
                var mt = *(nint*)o & ~(nint)7;
                if (!isWanted.TryGetValue(mt, out var w)) { var t = TypeOf(mt); isWanted[mt] = w = t != null && wanted(t); }
                if (w) { if (!hit.TryGetValue(mt, out var l)) hit[mt] = l = new List<nint>(); l.Add(o); }
                var flags = *(uint*)mt;
                if ((flags & 0x01000000) == 0) continue;
                long size = *(uint*)(mt + 4);
                if ((flags & 0x80000000) != 0) size += (flags & 0xFFFF) * (long)*(uint*)(o + 8);
                size = (size + 7) & ~7L;
                var n = *(nint*)(mt - 8);
                var outside = !Xml(mt) && !(TypeOf(mt)?.Assembly == typeof(System.Xml.XmlNode).Assembly);
                void Add(nint c) { if (c == 0) return; if (outside && Xml(*(nint*)c & ~(nint)7)) holders.Add((o, c)); if (Join(c, o)) queue[tail++] = c; }
                if (n > 0)
                {
                    for (nint i = 0; i < n; i++)
                    {
                        var s = (nint*)(mt - 8 - 16 * (i + 1));
                        var p = (nint*)(o + s[1]);
                        var stop = (nint*)((byte*)p + s[0] + size);
                        for (; p < stop; p++) Add(*p);
                    }
                }
                else
                {
                    var s = (nint*)(mt - 24);
                    var p = (byte*)(o + s[1]);
                    var end = (byte*)(o + size - 8);
                    while (p < end)
                    {
                        for (nint i = 0; i > n; i--)
                        {
                            var v = (uint*)(s + i);
                            for (uint k = 0; k < v[0]; k++) { Add(*(nint*)p); p += 8; }
                            p += v[1];
                        }
                    }
                }
            }
            var text = new StringBuilder($"== paths, {tail} objects\n");
            foreach (var h in hit)
            {
                text.AppendLine($"-- {h.Value.Count} x {Name(h.Key)}");
                foreach (var g in h.Value.Select(o => Path(o, fields)).GroupBy(p => p).OrderByDescending(g => g.Count()).Take(most)) text.AppendLine($"   {g.Count()} x {g.Key}");
            }
            foreach (var h in hit.Where(h => TypeOf(h.Key).ToString() == "System.Xml.XmlDocument"))
            {
                foreach (var (o, doc) in h.Value.Select(o => { var c = o; return (o, (System.Xml.XmlDocument)(*(object*)&c)); }).OrderByDescending(d => Nodes(d.Item2)).Take(12))
                    text.AppendLine($"   {Nodes(doc)} elements, root {doc.DocumentElement?.Name}, handlers {string.Join("/", typeof(System.Xml.XmlDocument).GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Where(f => typeof(Delegate).IsAssignableFrom(f.FieldType)).Select(f => string.Join(",", ((Delegate)f.GetValue(doc))?.GetInvocationList().Select(d => d.Method.DeclaringType + "." + d.Method.Name) ?? new string[0])))}: {Path(o, fields)}");
            }
            System.Xml.XmlDocument Doc(nint o) { var c = o; var n = (System.Xml.XmlNode)(*(object*)&c); return n as System.Xml.XmlDocument ?? n.OwnerDocument; }
            bool Inside(nint o) { for (var i = 0; i < 4000 && o > 0; i++) { if (Xml(*(nint*)o & ~(nint)7)) return true; o = ParentOf(o); } return false; }
            foreach (var g in holders.Where(h => !Inside(h.holder)).GroupBy(h => Doc(h.node)).Where(g => g.Key != null && g.Key.DocumentElement?.Name != "Patch").OrderByDescending(g => Nodes(g.Key)).Take(8))
            {
                text.AppendLine($"== holders of {Nodes(g.Key)} elements, root {g.Key.DocumentElement?.Name}: {g.Count()}");
                foreach (var p in g.Select(h => FieldIn(h.holder, h.node) + " " + Path(h.holder, fields)).GroupBy(p => p).OrderByDescending(p => p.Count()).Take(40)) text.AppendLine($"   {p.Count()} x {p.Key}");
            }
            NativeMemory.Free(links); NativeMemory.Free(queue);
            return text.ToString();
        }

        private static long Nodes(System.Xml.XmlNode n)
        {
            long c = 1;
            for (var k = n.FirstChild; k != null; k = k.NextSibling) if (k is System.Xml.XmlElement) c += Nodes(k);
            return c;
        }

        private static string Path(nint o, List<(string name, object value)> fields)
        {
            var parts = new List<string>();
            for (var i = 0; i < 40; i++)
            {
                var t = TypeOf(*(nint*)o & ~(nint)7);
                var p = ParentOf(o);
                if (p < 0) { parts.Add(t?.Name + " <= " + fields[(int)(-p - 1)].name); break; }
                var step = t?.Name + FieldIn(p, o);
                if (parts.Count == 0 || parts[parts.Count - 1] != step) parts.Add(step);
                o = p;
            }
            return string.Join(" < ", parts);
        }

        private static string FieldIn(nint parent, nint child)
        {
            var t = TypeOf(*(nint*)parent & ~(nint)7);
            if (t == null || t.IsArray) return "";
            var boxed = *(object*)&parent;
            for (; t != null && t != typeof(object); t = t.BaseType)
                foreach (var f in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    if (!f.FieldType.IsValueType && !f.FieldType.IsPointer) { var v = f.GetValue(boxed); if (*(nint*)Unsafe.AsPointer(ref v) == child) return " ." + f.Name; }
            return "";
        }

        public static string Sets()
        {
            long used = 0, room = 0; var rows = new List<(int count, int capacity)>();
            foreach (var d in Verse.DefDatabase<Verse.RecipeDef>.AllDefsListForReading)
                foreach (var f in new[] { d.fixedIngredientFilter, d.defaultIngredientFilter }.Concat(d.ingredients.Select(i => i.filter)))
                {
                    if (f == null) continue;
                    var set = (HashSet<Verse.ThingDef>)typeof(Verse.ThingFilter).GetField("allowedDefs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(f);
                    if (set == null) continue;
                    rows.Add((set.Count, set.Capacity)); used += set.Count; room += set.Capacity;
                }
            return $"recipe filters {rows.Count}: {used} defs in room for {room}; largest " + string.Join(" ", rows.OrderByDescending(r => r.capacity).Take(12)) + $"; over 5000 room: {rows.Count(r => r.capacity > 5000)}, their use {rows.Where(r => r.capacity > 5000).Sum(r => (long)r.count)} of {rows.Where(r => r.capacity > 5000).Sum(r => (long)r.capacity)}";
        }

        public static string Run()
        {
            var text = new StringBuilder();
            pages = (nint*)NativeMemory.AllocZeroed((nuint)(1UL << 27), 8);
            capacity = 1 << 24;
            stack = (Item*)NativeMemory.Alloc((nuint)(capacity * sizeof(Item)));
            var order = AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic).OrderBy(a => a.GetName().Name == "RimWorldLoadingOptimizer" ? 0 : a.GetName().Name == "Assembly-CSharp" ? 2 : a.GetName().Name.StartsWith("System") ? 3 : 1).ToList();
            var fields = new List<(string name, object value)>();
            foreach (var a in order)
            {
                Type[] all;
                try { all = a.GetTypes(); } catch (ReflectionTypeLoadException e) { all = e.Types; } catch { continue; }
                foreach (var t in all)
                {
                    if (t == null || t.ContainsGenericParameters) continue;
                    try
                    {
                        foreach (var f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                        {
                            if (f.IsLiteral || f.FieldType.IsPrimitive || f.FieldType.IsPointer || f.FieldType.IsByRefLike) continue;
                            try { var v = f.GetValue(null); if (v != null) fields.Add(($"{t.FullName}.{f.Name} [{a.GetName().Name}]", v)); } catch { }
                        }
                    }
                    catch { }
                }
            }
            var generic = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "Assembly-CSharp").GetType("Verse.DefDatabase`1");
            foreach (var d in Verse.GenDefDatabase.AllDefTypesWithDatabases())
            {
                foreach (var f in generic.MakeGenericType(d).GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)) { try { var v = f.GetValue(null); if (v != null) fields.Add(($"DefDatabase<{d.Name}>.{f.Name}", v)); } catch { } }
            }
            GC.Collect();
            GC.TryStartNoGCRegion(200L << 20);
            var clock = System.Diagnostics.Stopwatch.StartNew();
            foreach (var (name, value) in fields)
            {
                rootNames.Add(name);
                roots.Add(new Sum());
                var local = value;
                Push(*(nint*)Unsafe.AsPointer(ref local), 0, roots.Count - 1);
                Drain();
            }
            text.AppendLine($"walked {roots.Sum(r => r.Count)} objects, {roots.Sum(r => r.Bytes) >> 20} MB of which large {roots.Sum(r => r.Large) >> 20} MB from {fields.Count} static fields in {clock.Elapsed.TotalSeconds:F1} s");
            text.AppendLine(Rest());
            text.AppendLine(Doubles());
            text.AppendLine("== by type");
            foreach (var t in types.OrderByDescending(t => t.Value.Bytes).Take(80)) text.AppendLine($"{t.Value.Bytes >> 20,6} MB {t.Value.Count,10}  large {t.Value.Large >> 20,5}  {Name(t.Key)}");
            text.AppendLine("== by nearest owner that is not a system type");
            foreach (var t in owners.OrderByDescending(t => t.Value.Bytes).Take(100)) text.AppendLine($"{t.Value.Bytes >> 20,6} MB {t.Value.Count,10}  large {t.Value.Large >> 20,5}  {Name(t.Key)}");
            text.AppendLine("== by static field, first one that reaches it");
            foreach (var i in Enumerable.Range(0, roots.Count).OrderByDescending(i => roots[i].Bytes).Take(150)) text.AppendLine($"{roots[i].Bytes >> 20,6} MB {roots[i].Count,10}  large {roots[i].Large >> 20,5}  {rootNames[i]}");
            text.AppendLine("== large arrays by type, owner and root");
            foreach (var g in large.GroupBy(l => (l.mt, l.owner, l.root)).OrderByDescending(g => g.Sum(l => l.size)).Take(120)) text.AppendLine($"{g.Sum(l => l.size) >> 20,6} MB {g.Count(),6}  {Name(g.Key.mt)} | {Name(g.Key.owner)} | {rootNames[g.Key.root]}");
            text.AppendLine(Sets());
            text.AppendLine("mode " + System.Runtime.GCSettings.LatencyMode);
            var want = (Environment.GetEnvironmentVariable("MENUPROBE_PATHS") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries);
            if (want.Length > 0) text.AppendLine(Paths(fields, t => want.Any(w => t.ToString().Contains(w)), 12));
            return text.ToString();
        }
    }
}

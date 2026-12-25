#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace RimWorldLoadingOptimizer
{
    public static class PatchJournal
    {
        public const string Feature = "XML patch journal";
        private const ulong Seed = 0x9E3779B97F4A7C15;

        private sealed class Stored
        {
            public readonly Dictionary<ulong, int> Offsets = new Dictionary<ulong, int>();
            public int[] Data = Array.Empty<int>();
        }

        private static string path, version;
        private static Task<Stored> loading;
        private static Stored stored;
        private static XmlDocument doc;
        private static XmlElement root;
        private static int thread;
        private static ulong state;
        internal static ulong Fingerprint => state;
        private static bool broken;
        private static Dictionary<XmlNode, int> ids;
        private static List<XmlNode> byId;
        private static List<int> previous, following;
        private static int last;
        private static List<ulong> used;
        private static Dictionary<ulong, int> added;
        private static List<int> data;
        private static double hashSeconds;

        public static int Replayed, Missed, Changes;
        public static Task Saving { get; private set; } = Task.CompletedTask;
        public static readonly MismatchLog Mismatches = new MismatchLog(Feature);

        public static void Prepare(string file, string build)
        {
            path = file;
            version = build;
            loading = Task.Run(Load);
        }

        public static void Start(XmlDocument document)
        {
            if (loading == null || document?.DocumentElement == null)
            {
                return;
            }
            var start = Stopwatch.GetTimestamp();
            stored = loading.Result;
            loading = null;
            doc = document;
            root = doc.DocumentElement;
            thread = Environment.CurrentManagedThreadId;
            broken = false;
            Replayed = Missed = Changes = 0;
            byId = new List<XmlNode>();
            for (var node = root.FirstChild; node != null; node = node.NextSibling)
            {
                byId.Add(node);
            }
            ids = new Dictionary<XmlNode, int>(byId.Count * 2, ReferenceEqualityComparer.Instance);
            previous = new List<int>(byId.Count * 2);
            following = new List<int>(byId.Count * 2);
            for (var i = 0; i < byId.Count; i++)
            {
                ids[byId[i]] = i;
                previous.Add(i - 1);
                following.Add(i + 1 < byId.Count ? i + 1 : -1);
            }
            last = byId.Count - 1;
            var hashes = new ulong[byId.Count];
            Parallel.For(0, (hashes.Length + 255) / 256, part =>
            {
                for (var i = part * 256; i < Math.Min(hashes.Length, (part + 1) * 256); i++)
                {
                    hashes[i] = HashNode(Seed, byId[i]);
                }
            });
            state = HashAttributes(HashText(Seed, root.Name), root);
            foreach (var hash in hashes)
            {
                state = Mix(state, hash);
            }
            used = new List<ulong>();
            added = new Dictionary<ulong, int>();
            data = new List<int>();
            doc.NodeInserted += OnInserted;
            doc.NodeRemoving += OnRemoving;
            doc.NodeRemoved += OnRemoved;
            doc.NodeChanged += OnChanged;
            hashSeconds = Stopwatch.GetElapsedTime(start).TotalSeconds;
        }

        public static void Stop(bool failed)
        {
            if (doc == null)
            {
                return;
            }
            doc.NodeInserted -= OnInserted;
            doc.NodeRemoving -= OnRemoving;
            doc.NodeRemoved -= OnRemoved;
            doc.NodeChanged -= OnChanged;
            if (Missed > 0 && !broken && !failed)
            {
                var (old, hits, fresh, records) = (stored, used, added, data);
                Saving = Task.Run(() => Save(old, hits, fresh, records));
            }
            doc = null;
            root = null;
            ids = null;
            byId = null;
            previous = following = null;
            stored = null;
            used = null;
            added = null;
            data = null;
        }

        public static string Stats() => $"{Feature}: {Replayed:N0} searches answered from the last start, {Missed:N0} searched and written for the next start, {Changes:N0} document changes followed, document fingerprint {hashSeconds:F2} s"
            + (broken ? ", stopped early because the document itself was replaced" : "") + (DevSwitches.Verify ? $", {Mismatches.Count} verify mismatches" : "");

        private static bool Active(XmlNode context) => doc != null && context == doc && !broken && Environment.CurrentManagedThreadId == thread;

        private static ulong Key(string xpath, bool single) => Mix(HashText(state, xpath), single ? 1UL : 0UL);

        public static bool TryReplay(XmlNode context, string xpath, bool single, out List<XmlNode> nodes)
        {
            nodes = null;
            if (!Active(context) || xpath == null)
            {
                return false;
            }
            var key = Key(xpath, single);
            if (!stored.Offsets.TryGetValue(key, out var at) || (nodes = Decode(stored.Data, at)) == null)
            {
                return false;
            }
            used.Add(key);
            Replayed++;
            return true;
        }

        public static void Record(XmlNode context, string xpath, bool single, IEnumerable<XmlNode> nodes)
        {
            if (!Active(context) || xpath == null)
            {
                return;
            }
            Missed++;
            var key = Key(xpath, single);
            if (added.ContainsKey(key))
            {
                return;
            }
            var at = data.Count;
            var count = 0;
            data.Add(0);
            foreach (var node in nodes)
            {
                if (!Encode(node))
                {
                    data.RemoveRange(at, data.Count - at);
                    return;
                }
                count++;
            }
            data[at] = count;
            added[key] = at;
        }

        public static bool TryPrevious(XmlNode node, out XmlNode result)
        {
            result = null;
            if (doc == null || broken || Environment.CurrentManagedThreadId != thread || !ids.TryGetValue(node, out var id))
            {
                return false;
            }
            result = previous[id] < 0 ? null : byId[previous[id]];
            return true;
        }

        private static bool Encode(XmlNode node)
        {
            var at = data.Count;
            data.Add(-1);
            data.Add(0);
            while (node != root)
            {
                if (node == null || node is XmlDocument)
                {
                    return false;
                }
                if (ids.TryGetValue(node, out var id))
                {
                    data[at] = id;
                    break;
                }
                var parent = ParentOf(node);
                var place = parent == null ? -1 : IndexOf(node, parent);
                if (place < 0)
                {
                    return false;
                }
                data.Add(node is XmlAttribute ? ~place : place);
                node = parent;
            }
            var steps = data.Count - at - 2;
            data[at + 1] = steps;
            data.Reverse(at + 2, steps);
            return true;
        }

        private static List<XmlNode> Decode(int[] from, int at)
        {
            var result = new List<XmlNode>(from[at]);
            for (var left = from[at++]; left > 0; left--)
            {
                var id = from[at++];
                var node = id < 0 ? root : id < byId.Count ? byId[id] : null;
                for (var steps = from[at++]; steps > 0; steps--)
                {
                    var step = from[at++];
                    if (step < 0)
                    {
                        var attributes = node?.Attributes;
                        node = attributes != null && ~step < attributes.Count ? attributes[~step] : null;
                        continue;
                    }
                    node = node?.FirstChild;
                    while (step-- > 0 && node != null)
                    {
                        node = node.NextSibling;
                    }
                }
                if (node == null)
                {
                    return null;
                }
                result.Add(node);
            }
            return result;
        }

        private static XmlNode ParentOf(XmlNode node) => node is XmlAttribute attribute ? attribute.OwnerElement : node.ParentNode;

        private static int IndexOf(XmlNode node, XmlNode parent)
        {
            if (node is XmlAttribute)
            {
                var attributes = parent.Attributes;
                for (var i = 0; i < attributes.Count; i++)
                {
                    if (attributes[i] == node)
                    {
                        return i;
                    }
                }
                return -1;
            }
            var place = 0;
            for (var child = parent.FirstChild; child != null; child = child.NextSibling, place++)
            {
                if (child == node)
                {
                    return place;
                }
            }
            return -1;
        }

        private static ulong Place(XmlNode node, XmlNode parent)
        {
            var index = IndexOf(node, parent);
            return (ulong)(node is XmlAttribute ? ~index : index);
        }

        private static bool Locate(XmlNode node, ref ulong where)
        {
            while (node != root)
            {
                if (node == null)
                {
                    return false;
                }
                if (node == doc)
                {
                    broken = true;
                    return false;
                }
                if (ids.TryGetValue(node, out var id))
                {
                    where = Mix(where, (ulong)id);
                    return true;
                }
                var parent = ParentOf(node);
                if (parent != null)
                {
                    where = Mix(where, Place(node, parent));
                }
                node = parent;
            }
            where = Mix(where, ulong.MaxValue);
            return true;
        }

        private static void OnInserted(object sender, XmlNodeChangedEventArgs e)
        {
            var node = e.Node;
            var where = 1UL;
            if (e.NewParent == root && !(node is XmlAttribute))
            {
                var after = -1;
                if (node.NextSibling is XmlNode next && !ids.TryGetValue(next, out after))
                {
                    broken = true;
                    return;
                }
                var before = after < 0 ? last : previous[after];
                var id = byId.Count;
                byId.Add(node);
                ids[node] = id;
                previous.Add(before);
                following.Add(after);
                Link(before, id, after, id);
                where = Mix(where, (ulong)after);
            }
            else if (!Locate(e.NewParent, ref where))
            {
                return;
            }
            else
            {
                where = Mix(where, Place(node, e.NewParent));
            }
            Changes++;
            state = HashNode(Mix(state, where), node);
        }

        private static void OnRemoving(object sender, XmlNodeChangedEventArgs e)
        {
            var where = 2UL;
            if (Locate(e.Node, ref where))
            {
                Changes++;
                state = Mix(state, where);
            }
        }

        private static void OnRemoved(object sender, XmlNodeChangedEventArgs e)
        {
            if (e.OldParent == root && ids.Remove(e.Node, out var id))
            {
                byId[id] = null;
                Link(previous[id], following[id], following[id], previous[id]);
            }
        }

        private static void OnChanged(object sender, XmlNodeChangedEventArgs e)
        {
            var where = 3UL;
            if (Locate(e.Node, ref where))
            {
                Changes++;
                state = HashText(Mix(state, where), e.Node.Value);
            }
        }

        private static void Link(int before, int next, int after, int prior)
        {
            if (before >= 0)
            {
                following[before] = next;
            }
            if (after >= 0)
            {
                previous[after] = prior;
            }
            else
            {
                last = prior;
            }
        }

        private static ulong Mix(ulong hash, ulong value)
        {
            hash = (hash ^ value) * Seed;
            return hash ^ (hash >> 32);
        }

        private static ulong HashText(ulong hash, string text)
        {
            if (text == null)
            {
                return Mix(hash, ulong.MaxValue);
            }
            hash = Mix(hash, (ulong)text.Length);
            var chars = text.AsSpan();
            var blocks = MemoryMarshal.Cast<char, ulong>(chars);
            foreach (var block in blocks)
            {
                hash = Mix(hash, block);
            }
            var rest = 0UL;
            foreach (var c in chars.Slice(blocks.Length * 4))
            {
                rest = (rest << 16) | c;
            }
            return Mix(hash, rest);
        }

        private static ulong HashAttributes(ulong hash, XmlElement element)
        {
            if (element.HasAttributes)
            {
                foreach (XmlAttribute attribute in element.Attributes)
                {
                    hash = HashText(HashText(hash, attribute.Name), attribute.Value);
                }
            }
            return hash;
        }

        private static ulong HashNode(ulong hash, XmlNode node)
        {
            hash = Mix(hash, (ulong)node.NodeType);
            if (node is XmlElement element)
            {
                hash = HashText(hash, element.Name);
                if (element.NamespaceURI.Length != 0)
                {
                    hash = HashText(hash, element.NamespaceURI);
                }
                hash = HashAttributes(hash, element);
                for (var child = element.FirstChild; child != null; child = child.NextSibling)
                {
                    hash = HashNode(hash, child);
                }
                return Mix(hash, 7);
            }
            return HashText(node is XmlAttribute || node is XmlProcessingInstruction ? HashText(hash, node.Name) : hash, node.Value);
        }

        private static Stored Load()
        {
            var result = new Stored();
            try
            {
                if (!File.Exists(path))
                {
                    return result;
                }
                var bytes = File.ReadAllBytes(path);
                var body = bytes.AsSpan(0, bytes.Length - sizeof(ulong));
                if (MemoryMarshal.Read<ulong>(bytes.AsSpan(body.Length)) != Checksum(body))
                {
                    return result;
                }
                using var reader = new BinaryReader(new MemoryStream(bytes));
                if (reader.ReadString() != version)
                {
                    return result;
                }
                var count = reader.ReadInt32();
                var length = reader.ReadInt32();
                result.Offsets.EnsureCapacity(count);
                for (var i = 0; i < count; i++)
                {
                    result.Offsets[reader.ReadUInt64()] = reader.ReadInt32();
                }
                result.Data = MemoryMarshal.Cast<byte, int>(body.Slice((int)reader.BaseStream.Position, length * sizeof(int))).ToArray();
                return result;
            }
            catch (Exception e)
            {
                RLOLog.Detail($"{Feature}: the journal of the last start could not be read ({e.GetType().Name}: {e.Message}); this start searches as usual and writes a new one");
                return new Stored();
            }
        }

        private static void Save(Stored old, List<ulong> hits, Dictionary<ulong, int> fresh, List<int> records)
        {
            try
            {
                var offsets = new Dictionary<ulong, int>(hits.Count + fresh.Count);
                var all = new List<int>(records.Count + old.Data.Length);
                foreach (var key in hits)
                {
                    if (offsets.TryAdd(key, all.Count))
                    {
                        var at = old.Offsets[key];
                        all.AddRange(old.Data.AsSpan(at, Length(old.Data, at)));
                    }
                }
                foreach (var pair in fresh)
                {
                    offsets.TryAdd(pair.Key, all.Count + pair.Value);
                }
                all.AddRange(CollectionsMarshal.AsSpan(records));
                var stream = new MemoryStream();
                using (var writer = new BinaryWriter(stream))
                {
                    writer.Write(version);
                    writer.Write(offsets.Count);
                    writer.Write(all.Count);
                    foreach (var pair in offsets)
                    {
                        writer.Write(pair.Key);
                        writer.Write(pair.Value);
                    }
                    writer.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(all)));
                    writer.Write(Checksum(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    using (var file = File.Create(path + ".new"))
                    {
                        stream.WriteTo(file);
                    }
                }
                File.Move(path + ".new", path, true);
            }
            catch (Exception e)
            {
                RLOLog.Detail($"{Feature}: could not be written ({e.GetType().Name}: {e.Message}); the next start searches as usual");
            }
        }

        private static int Length(int[] from, int at)
        {
            var end = at + 1;
            for (var left = from[at]; left > 0; left--)
            {
                end += 2 + from[end + 1];
            }
            return end - at;
        }

        private static ulong Checksum(ReadOnlySpan<byte> bytes)
        {
            var hash = Mix(Seed, (ulong)bytes.Length);
            var blocks = MemoryMarshal.Cast<byte, ulong>(bytes);
            foreach (var block in blocks)
            {
                hash = Mix(hash, block);
            }
            foreach (var b in bytes.Slice(blocks.Length * sizeof(ulong)))
            {
                hash = Mix(hash, b);
            }
            return hash;
        }
    }
}
#endif

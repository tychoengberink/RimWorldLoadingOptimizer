#if RW17
using System;
#endif
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class FastXPath
    {
        private sealed class NodeList : XmlNodeList
        {
            private readonly List<XmlNode> nodes;

            public NodeList(List<XmlNode> nodes) => this.nodes = nodes;

            public override int Count => nodes.Count;

            public override XmlNode Item(int index) => index >= 0 && index < nodes.Count ? nodes[index] : null;

            public override IEnumerator GetEnumerator() => nodes.GetEnumerator();
        }

        private sealed class DefIndex
        {
            private readonly XmlDocument doc;
            private readonly Dictionary<string, List<XmlElement>> byDefName = new Dictionary<string, List<XmlElement>>();
            private readonly Dictionary<string, List<XmlElement>> byName = new Dictionary<string, List<XmlElement>>();
            private readonly Dictionary<string, List<XmlElement>> byParentName = new Dictionary<string, List<XmlElement>>();
            private readonly Dictionary<string, List<XmlElement>> byTag = new Dictionary<string, List<XmlElement>>();
            private bool tagsUnordered;
#if RW17
            private Dictionary<string, List<XmlElement>> nested, attributed;

            public XmlDocument Document => doc;
#else
            private HashSet<string> nested;
#endif
            private Dictionary<XmlElement, int> ordinals;
            private int maxOrdinal;
            private bool dirty = true;
            private readonly Dictionary<XmlElement, string[]> keysOf = new Dictionary<XmlElement, string[]>();
            private readonly HashSet<XmlElement> stale = new HashSet<XmlElement>();
            public static int Rebuilds, Reindexed;

            private readonly XmlNodeChangedEventHandler inserted;
            private readonly XmlNodeChangedEventHandler removing;
            private readonly XmlNodeChangedEventHandler changed;

#if RW17
            private string lastXPath;
            private XmlNodeList lastResult;
            private readonly XmlNodeChangedEventHandler removed;
            private bool foreign;

            public bool Repeats(string xpath, out XmlNodeList result)
            {
                result = lastXPath == xpath ? lastResult : null;
                return result != null;
            }

            public void Keep(string xpath, XmlNodeList result)
            {
                lastXPath = result is NodeList ? xpath : null;
                lastResult = result;
            }

#endif
            public DefIndex(XmlDocument doc)
            {
                this.doc = doc;
#if RW17
                inserted = (_, e) => { lastXPath = null; OnInserted(e); };
                removing = (_, e) => { lastXPath = null; OnRemoving(e); };
                changed = (_, e) => { lastXPath = null; Touch(e.Node, e.NewParent); };
#else
                inserted = (_, e) => OnInserted(e);
                removing = (_, e) => OnRemoving(e);
                changed = (_, e) => Touch(e.Node, e.NewParent);
#endif
#if RW17
                removed = (_, _) => lastXPath = null;
                doc.NodeRemoved += removed;
#endif
                doc.NodeInserted += inserted;
                doc.NodeRemoving += removing;
                doc.NodeChanged += changed;
            }

            public void Detach()
            {
#if RW17
                doc.NodeRemoved -= removed;
#endif
                doc.NodeInserted -= inserted;
                doc.NodeRemoving -= removing;
                doc.NodeChanged -= changed;
                byDefName.Clear();
                byName.Clear();
                byParentName.Clear();
                byTag.Clear();
                keysOf.Clear();
                stale.Clear();
                nested = null;
#if RW17
                attributed = null;
#endif
                ordinals = null;
                dirty = true;
            }

            private bool Ready()
            {
                if (dirty)
                {
                    Rebuild();
                    if (dirty)
                    {
                        return false;
                    }
                }
                if (stale.Count > 0)
                {
                    var root = doc.DocumentElement;
                    foreach (var element in stale)
                    {
                        if (element.ParentNode == root && keysOf.ContainsKey(element))
                        {
                            RemoveKeys(element);
                            AddKeys(element);
                            Reindexed++;
                        }
                    }
                    stale.Clear();
                }
                return true;
            }

#if RW17
            // A dense tag is cheaper to visit in one native XPath traversal than by
            // constructing a navigator and an iterator for every matching definition.
            public bool PreferDocumentScan(string tag)
            {
                return Ready() && keysOf.Count >= 1024 &&
                    (tag == "*" || (byTag.TryGetValue(tag, out var matches) && matches.Count >= keysOf.Count / 4));
            }

            public XmlNodeList SelectOriginal(string xpath) => doc.SelectNodes(xpath);
#endif

            public List<XmlElement> ByTag(string tag)
            {
                if (!Ready())
                {
                    return null;
                }
                if (tag == "*")
                {
                    var all = new List<XmlElement>();
                    foreach (XmlNode child in doc.DocumentElement.ChildNodes)
                    {
                        if (child is XmlElement element)
                        {
                            all.Add(element);
                        }
                    }
                    return all;
                }
                if (tagsUnordered)
                {
                    byTag.Clear();
                    foreach (XmlNode child in doc.DocumentElement.ChildNodes)
                    {
                        if (child is XmlElement element && element.NamespaceURI == "")
                        {
                            Bucket(byTag, element.Name).Add(element);
                        }
                    }
                    tagsUnordered = false;
                }
                return byTag.TryGetValue(tag, out var list) ? new List<XmlElement>(list) : new List<XmlElement>();
            }

            public bool OnlyAtRoot(string name)
            {
                var root = doc.DocumentElement;
#if RW17
                return root != null && root.Name == "Defs" && root.NamespaceURI == "" && !Nested().ContainsKey(name);
#else
                return root != null && root.Name == "Defs" && root.NamespaceURI == "" && !Nested().Contains(name);
#endif
            }

            public bool OnlyRootIsNamed(string name)
            {
                if (!OnlyAtRoot(name))
                {
                    return false;
                }
                var tagged = ByTag(name);
                return tagged != null && tagged.Count == 0;
            }

#if RW17
            private Dictionary<string, List<XmlElement>> Nested()
            {
                if (nested == null)
                {
                    nested = new Dictionary<string, List<XmlElement>>();
                    attributed = new Dictionary<string, List<XmlElement>>();
                    const int perWorker = 4096;
                    var defs = ByTag("*") ?? new List<XmlElement>();
                    var parts = new (Dictionary<string, List<XmlElement>> Names, Dictionary<string, List<XmlElement>> Attributes)[(defs.Count + perWorker - 1) / perWorker];
                    Parallel.For(0, parts.Length, i =>
                    {
                        var part = (new Dictionary<string, List<XmlElement>>(), new Dictionary<string, List<XmlElement>>());
                        for (var at = i * perWorker; at < Math.Min(defs.Count, (i + 1) * perWorker); at++)
                        {
                            AddNames(defs[at], defs[at], part.Item1, part.Item2);
                        }
                        parts[i] = part;
                    });
                    foreach (var part in parts)
                    {
                        Join(part.Names, nested);
                        Join(part.Attributes, attributed);
                    }
                }
                return nested;
            }

            private static void Join(Dictionary<string, List<XmlElement>> part, Dictionary<string, List<XmlElement>> whole)
            {
                foreach (var pair in part)
                {
                    if (whole.TryGetValue(pair.Key, out var defs))
                    {
                        defs.AddRange(pair.Value);
                    }
                    else
                    {
                        whole[pair.Key] = pair.Value;
                    }
                }
            }

            private static void Note(Dictionary<string, List<XmlElement>> map, string name, XmlElement def)
            {
                var defs = Bucket(map, name);
                if (defs.Count == 0 || defs[^1] != def)
                {
                    defs.Add(def);
                }
            }

            private static void AddNames(XmlElement element, XmlElement def, Dictionary<string, List<XmlElement>> names, Dictionary<string, List<XmlElement>> attributes)
            {
                if (element != def)
                {
                    Note(names, element.LocalName, def);
                }
                if (element.HasAttributes)
                {
                    foreach (XmlAttribute attribute in element.Attributes)
                    {
                        Note(attributes, attribute.LocalName, def);
                    }
                }
                for (var child = element.FirstChild; child != null; child = child.NextSibling)
                {
                    if (child is XmlElement inner)
                    {
                        AddNames(inner, def, names, attributes);
                    }
                }
            }

            private void NamesInserted(XmlNode node, XmlNode parent)
            {
                if (parent == doc || node is XmlDocument || parent == null)
                {
                    nested = null;
                    return;
                }
                if (node is not XmlElement && node is not XmlAttribute)
                {
                    return;
                }
                var root = doc.DocumentElement;
                var def = parent == root ? node : parent;
                while (def != null && def.ParentNode != root)
                {
                    def = def.ParentNode;
                }
                if (def is not XmlElement top)
                {
                    return;
                }
                if (node is XmlAttribute attribute)
                {
                    Note(attributed, attribute.LocalName, top);
                }
                else
                {
                    AddNames((XmlElement)node, top, nested, attributed);
                }
            }

            public List<XmlElement> Narrow(string tag, List<XPathLite.Need> needs)
            {
                if (!Ready())
                {
                    return null;
                }
                Nested();
                var best = tag == "*" ? keysOf.Count : byTag.TryGetValue(tag, out var tagged) ? tagged.Count : 0;
                if (best == 0 && !(foreign && tag == "*"))
                {
                    return new List<XmlElement>();
                }
                List<List<XmlElement>> chosen = null;
                foreach (var need in needs)
                {
                    var lists = new List<List<XmlElement>>();
                    var count = 0;
                    foreach (var name in need.Names)
                    {
                        if (name[0] == '@' ? attributed.TryGetValue(name.Substring(1), out var defs) : nested.TryGetValue(name, out defs))
                        {
                            lists.Add(defs);
                            count += defs.Count;
                        }
                        if (need.OrTag && byTag.TryGetValue(name, out defs))
                        {
                            lists.Add(defs);
                            count += defs.Count;
                        }
                    }
                    if (count < best)
                    {
                        best = count;
                        chosen = lists;
                    }
                }
                if (chosen == null)
                {
                    return ByTag(tag);
                }
                var root = doc.DocumentElement;
                var found = new HashSet<XmlElement>();
                foreach (var defs in chosen)
                {
                    foreach (var def in defs)
                    {
                        if (def.ParentNode == root && (tag == "*" || def.Name == tag))
                        {
                            found.Add(def);
                        }
                    }
                }
                var ordered = new List<XmlElement>(found);
                if (ordered.Count > 1)
                {
                    var order = Ordinals();
                    ordered.Sort((a, b) => order[a].CompareTo(order[b]));
                }
                return ordered;
            }

            public List<XmlNode> InDocumentOrder(HashSet<XmlNode> nodes)
            {
                var root = doc.DocumentElement;
                var defs = new HashSet<XmlNode>();
                foreach (var node in nodes)
                {
                    var def = node;
                    while (def.ParentNode != root)
                    {
                        def = def is XmlAttribute attribute ? attribute.OwnerElement : def.ParentNode;
                    }
                    defs.Add(def);
                }
                var ordered = new List<XmlNode>(defs);
                var order = Ordinals();
                ordered.Sort((a, b) => order[(XmlElement)a].CompareTo(order[(XmlElement)b]));
                var output = new List<XmlNode>(nodes.Count);
                foreach (var def in ordered)
                {
                    XPathLite.InOrder(def, nodes, output);
                }
                return output;
            }
#else
            private HashSet<string> Nested()
            {
                if (nested == null)
                {
                    nested = new HashSet<string>();
                    foreach (XmlNode child in doc.DocumentElement.ChildNodes)
                    {
                        if (child is XmlElement element)
                        {
                            AddDescendants(element);
                        }
                    }
                }
                return nested;
            }

            private void AddDescendants(XmlNode node)
            {
                var stack = new Stack<XmlNode>();
                for (var child = node.FirstChild; child != null; child = child.NextSibling)
                {
                    stack.Push(child);
                }
                while (stack.Count > 0)
                {
                    var current = stack.Pop();
                    if (!(current is XmlElement))
                    {
                        continue;
                    }
                    nested.Add(current.LocalName);
                    for (var child = current.FirstChild; child != null; child = child.NextSibling)
                    {
                        stack.Push(child);
                    }
                }
            }

#endif
            public List<XmlElement> Find(string tag, List<string> keys, List<string> values)
            {
                if (!Ready())
                {
                    return null;
                }
#if RW17
                if (foreign && tag == "*")
                {
                    return null;
                }
#endif
                var found = new List<XmlElement>();
                for (var term = 0; term < values.Count; term++)
                {
                    var key = keys[term];
                    var value = values[term];
                    var map = key == "defName" ? byDefName : key == "@Name" ? byName : byParentName;
                    if (!map.TryGetValue(value, out var candidates))
                    {
                        continue;
                    }
                    foreach (var candidate in candidates)
                    {
                        if ((tag == "*" || candidate.Name == tag) && !found.Contains(candidate))
                        {
                            found.Add(candidate);
                        }
                    }
                }
                if (found.Count > 1)
                {
                    var order = Ordinals();
                    found.Sort((a, b) => order[a].CompareTo(order[b]));
                }
                return found;
            }

            private Dictionary<XmlElement, int> Ordinals()
            {
                if (ordinals == null)
                {
                    ordinals = new Dictionary<XmlElement, int>();
                    var i = 0;
                    foreach (XmlNode child in doc.DocumentElement.ChildNodes)
                    {
                        if (child is XmlElement element)
                        {
                            ordinals[element] = i++;
                        }
                    }
                    maxOrdinal = i;
                }
                return ordinals;
            }

            private void Rebuild()
            {
                byDefName.Clear();
                byName.Clear();
                byParentName.Clear();
                byTag.Clear();
                keysOf.Clear();
                stale.Clear();
                tagsUnordered = false;
                ordinals = null;
                Rebuilds++;
                var root = doc.DocumentElement;
                if (root == null || root.Name != "Defs" || root.NamespaceURI != "")
                {
                    return;
                }
                foreach (XmlNode child in root.ChildNodes)
                {
                    if (child is XmlElement element)
                    {
                        Add(element);
                    }
                }
                dirty = false;
            }

            private static IEnumerable<string> DefNames(XmlElement element)
            {
                foreach (XmlNode child in element.ChildNodes)
                {
                    if (child is XmlElement e && e.LocalName == "defName" && e.NamespaceURI == "")
                    {
                        yield return e.InnerText;
                    }
                }
            }

            private void Add(XmlElement element)
            {
                if (element.NamespaceURI != "")
                {
#if RW17
                    foreign = true;
#endif
                    return;
                }
                Bucket(byTag, element.Name).Add(element);
                AddKeys(element);
            }

            private void AddKeys(XmlElement element)
            {
                var keys = new List<string>();
                foreach (var defName in DefNames(element))
                {
                    Bucket(byDefName, defName).Add(element);
                    keys.Add("d" + defName);
                }
                var name = element.GetAttributeNode("Name");
                if (name != null)
                {
                    Bucket(byName, name.Value).Add(element);
                    keys.Add("n" + name.Value);
                }
                var parentName = element.GetAttributeNode("ParentName");
                if (parentName != null)
                {
                    Bucket(byParentName, parentName.Value).Add(element);
                    keys.Add("p" + parentName.Value);
                }
                keysOf[element] = keys.ToArray();
            }

            private void Remove(XmlElement element)
            {
                if (byTag.TryGetValue(element.Name, out var tagged))
                {
                    tagged.Remove(element);
                }
                RemoveKeys(element);
                stale.Remove(element);
            }

            private void RemoveKeys(XmlElement element)
            {
                if (!keysOf.TryGetValue(element, out var keys))
                {
                    return;
                }
                foreach (var key in keys)
                {
                    var map = key[0] == 'd' ? byDefName : key[0] == 'n' ? byName : byParentName;
                    if (map.TryGetValue(key.Substring(1), out var list))
                    {
                        list.Remove(element);
                    }
                }
                keysOf.Remove(element);
            }

            private static List<XmlElement> Bucket(Dictionary<string, List<XmlElement>> map, string key)
            {
                if (!map.TryGetValue(key, out var list))
                {
                    list = new List<XmlElement>(1);
                    map[key] = list;
                }
                return list;
            }

            private void OnInserted(XmlNodeChangedEventArgs e)
            {
#if RW17
                if (nested != null)
                {
                    NamesInserted(e.Node, e.NewParent);
                }
#else
                if (nested != null)
                {
                    if (e.NewParent == doc || e.Node is XmlDocument || e.NewParent == null)
                    {
                        nested = null;
                    }
                    else if (e.Node is XmlElement inserted)
                    {
                        if (e.NewParent != doc.DocumentElement)
                        {
                            nested.Add(inserted.LocalName);
                        }
                        AddDescendants(inserted);
                    }
                }
#endif
                if (dirty)
                {
                    return;
                }
                if (e.NewParent == doc.DocumentElement && e.Node is XmlElement element)
                {
                    if (element != doc.DocumentElement.LastChild)
                    {
                        tagsUnordered = true;
                    }
                    if (ordinals != null && element == doc.DocumentElement.LastChild)
                    {
                        ordinals[element] = ++maxOrdinal;
                    }
                    else
                    {
                        ordinals = null;
                    }
                    Add(element);
                    return;
                }
                Touch(e.Node, e.NewParent);
            }

            private void OnRemoving(XmlNodeChangedEventArgs e)
            {
                if (dirty)
                {
                    return;
                }
                if (e.OldParent == doc.DocumentElement && e.Node is XmlElement element)
                {
                    ordinals?.Remove(element);
                    Remove(element);
                    return;
                }
                Touch(e.Node, e.OldParent);
            }

            private void Touch(XmlNode node, XmlNode parent)
            {
                if (dirty)
                {
                    return;
                }
                var root = doc.DocumentElement;
                if (node == root || parent == doc || node is XmlDocument)
                {
                    dirty = true;
                    return;
                }
                parent = parent ?? node.ParentNode;
                if (!(node is XmlAttribute) && parent is XmlAttribute owningAttribute)
                {
                    node = owningAttribute;
                    parent = null;
                }
                if (node is XmlAttribute attribute)
                {
                    var owner = attribute.OwnerElement ?? parent as XmlElement;
                    if ((attribute.Name == "Name" || attribute.Name == "ParentName") && owner != null && owner.ParentNode == root)
                    {
                        stale.Add(owner);
                    }
                    return;
                }
                for (var current = node is XmlElement ? node : parent; current != null && current != root; current = current.ParentNode)
                {
                    if (current.LocalName == "defName" && current.ParentNode?.ParentNode == root)
                    {
                        stale.Add((XmlElement)current.ParentNode);
                        return;
                    }
                }
            }
        }
    }
}

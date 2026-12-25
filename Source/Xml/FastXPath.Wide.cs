#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml;

namespace RimWorldLoadingOptimizer
{
    public static partial class FastXPath
    {
        internal static int Widened;

        private static bool TryWide(XmlDocument doc, DefIndex index, string xpath, out XmlNodeList result)
        {
            result = null;
            if (DevSwitches.NoDirectXPath || doc.DocumentType != null)
            {
                return false;
            }
            var branches = Branches(Normalize(xpath));
            if (branches == null)
            {
                return false;
            }
            List<XmlNode> found = null;
            HashSet<XmlNode> merged = null;
            foreach (var branch in branches)
            {
                var nodes = Branch(doc, index, branch.Trim());
                if (nodes == null)
                {
                    return false;
                }
                if (found == null)
                {
                    found = nodes;
                }
                else
                {
                    merged ??= new HashSet<XmlNode>(found);
                    merged.UnionWith(nodes);
                }
            }
            if (merged != null)
            {
                if (merged.Contains(doc.DocumentElement))
                {
                    return false;
                }
                found = index.InDocumentOrder(merged);
            }
            Widened++;
            Hits++;
            result = new NodeList(found);
            return true;
        }

        private static List<string> Branches(string xpath)
        {
            var branches = new List<string>();
            var start = 0;
            for (var i = 0; i < xpath.Length; i++)
            {
                var c = xpath[i];
                if (c is '"' or '\'')
                {
                    i = xpath.IndexOf(c, i + 1);
                    if (i < 0)
                    {
                        return null;
                    }
                }
                else if (c == '[')
                {
                    i = Close(xpath, i);
                    if (i < 0)
                    {
                        return null;
                    }
                }
                else if (c == '|')
                {
                    branches.Add(xpath.Substring(start, i - start));
                    start = i + 1;
                }
            }
            branches.Add(xpath.Substring(start));
            return branches;
        }

        private static List<XmlNode> Branch(XmlDocument doc, DefIndex index, string xpath)
        {
            var root = doc.DocumentElement;
            if (root == null || root.Name != "Defs" || root.NamespaceURI != "")
            {
                return null;
            }
            if (xpath.StartsWith(".//", StringComparison.Ordinal))
            {
                xpath = xpath.Substring(1);
            }
            string within = null;
            var at = 0;
            if (xpath.StartsWith("//", StringComparison.Ordinal))
            {
                if (xpath.StartsWith("//Defs/", StringComparison.Ordinal))
                {
                    if (!index.OnlyRootIsNamed("Defs"))
                    {
                        return null;
                    }
                    at = 2;
                }
                else
                {
                    within = xpath.Substring(2);
                    if (within.StartsWith('*') || Name.Match(within).Value == "Defs")
                    {
                        return null;
                    }
                }
            }
            else if (xpath.StartsWith('/'))
            {
                at = 1;
            }
            var output = new List<XmlNode>();
            var holds = true;
            if (within == null)
            {
                if (string.CompareOrdinal(xpath, at, "Defs", 0, 4) == 0)
                {
                    at += 4;
                }
                else if (at < xpath.Length && xpath[at] == '*')
                {
                    at++;
                }
                else
                {
                    return null;
                }
                while (at < xpath.Length && xpath[at] == '[')
                {
                    var close = Close(xpath, at);
                    var kept = close < 0 ? null : StartupSelectors.OfRoot(xpath.Substring(at, close + 1 - at));
                    if (kept == null)
                    {
                        return null;
                    }
                    if (holds && !kept.HoldsForRoot(root, (tag, defNames, needs) => defNames == null
                        ? index.Narrow(tag, needs)
                        : index.Find(tag, Enumerable.Repeat("defName", defNames.Count).ToList(), defNames)))
                    {
                        holds = false;
                    }
                    at = close + 1;
                }
                if (at == xpath.Length)
                {
                    if (holds)
                    {
                        output.Add(root);
                    }
                    return output;
                }
                if (xpath[at] != '/')
                {
                    return null;
                }
                at++;
                if (at < xpath.Length && xpath[at] == '/')
                {
                    within = xpath.Substring(at + 1);
                }
            }
            XPathLite lite;
            var tag = "*";
            if (within != null)
            {
                lite = StartupSelectors.Within(within);
            }
            else
            {
                if (at < xpath.Length && xpath[at] == '*')
                {
                    at++;
                }
                else
                {
                    var name = Name.Match(xpath, at, xpath.Length - at);
                    if (!name.Success)
                    {
                        return null;
                    }
                    tag = name.Value;
                    at += tag.Length;
                }
                var start = at;
                while (at < xpath.Length && xpath[at] == '[')
                {
                    at = Close(xpath, at) + 1;
                    if (at == 0)
                    {
                        return null;
                    }
                }
                if (at < xpath.Length && (xpath[at] != '/' || at + 1 == xpath.Length))
                {
                    return null;
                }
                lite = StartupSelectors.Lite(xpath.Substring(start, at - start), at < xpath.Length ? xpath.Substring(at + 1) : null);
            }
            if (!holds)
            {
                return lite == null ? null : output;
            }
            var defs = lite == null ? null : index.Narrow(tag, lite.Needs);
            if (defs == null)
            {
                return null;
            }
            lite.Append(defs, output);
            return output;
        }
    }
}
#endif

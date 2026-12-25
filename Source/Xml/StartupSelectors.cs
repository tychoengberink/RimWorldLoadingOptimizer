#if RW17
using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.XPath;

namespace RimWorldLoadingOptimizer
{
    // Owned by the patching thread. Never cache a navigator or results across XML mutations.
    internal static class StartupSelectors
    {
        private static readonly Dictionary<string, XPathExpression> expressions = new();
        // A disjunction is safe to narrow only if every term needs the same child.
        private static readonly Regex ChildTerm = new Regex(
            @"\G(?<first>[A-Za-z_][A-Za-z0-9_.-]*)(?:/[A-Za-z_][A-Za-z0-9_.-]*)*(?:\s*=\s*(?:""[^""]*""|'[^']*'))?(?:\s+or\s+|\]\z)",
            RegexOptions.CultureInvariant);
        private static readonly Dictionary<(string, string), XPathLite> direct = new();
        internal static long Skipped { get; private set; }
        internal static int Direct { get; private set; }
        internal static int Engine { get; private set; }

        internal static int Count => expressions.Count;
        internal static void Clear()
        {
            expressions.Clear();
            direct.Clear();
        }

        internal static bool IsDirect(string predicates, string path) => Lite(predicates, path) != null;

        internal static XPathLite Within(string path)
        {
            if (!direct.TryGetValue((null, path), out var lite))
            {
                lite = XPathLite.CompileWithin(path);
                if (direct.Count < 4096)
                {
                    direct.Add((null, path), lite);
                }
            }
            return lite;
        }

        internal static XPathLite OfRoot(string predicates) => XPathLite.Compile(predicates, null, 0);

        internal static XPathLite Lite(string predicates, string path)
        {
            if (DevSwitches.NoDirectXPath)
            {
                return null;
            }
            if (!direct.TryGetValue((predicates, path), out var lite))
            {
                lite = XPathLite.Compile(predicates, path);
                if (direct.Count < 4096)
                {
                    direct.Add((predicates, path), lite);
                }
            }
            return lite;
        }

        internal static void Append(List<XmlElement> defs, string predicates, string path, List<XmlNode> output)
        {
            if (predicates.Length == 0 && IsChildName(path))
            {
                foreach (var def in defs)
                {
                    for (var child = def.FirstChild; child != null; child = child.NextSibling)
                    {
                        if (child is XmlElement && child.Name == path && child.NamespaceURI.Length == 0)
                            output.Add(child);
                    }
                }
                return;
            }

            var lite = defs.Count != 0 && defs[0].OwnerDocument.DocumentType == null ? Lite(predicates, path) : null;
            if (lite != null)
            {
                Direct++;
                lite.Append(defs, output);
                return;
            }
            Engine++;
            var expression = Expression(predicates, path);
            var required = DevSwitches.ExperimentalNeighbors && defs.Count >= 64 && defs[0].OwnerDocument.DocumentType == null
                ? RequiredChild(predicates, path) : null;
            foreach (var def in defs)
            {
                if (required != null && def[required, ""] == null)
                {
                    Skipped++;
                    continue;
                }
                var iterator = def.CreateNavigator().Select(expression);
                while (iterator.MoveNext())
                    output.Add(((IHasXmlNode)iterator.Current).GetNode());
            }
        }

        internal static bool Understands(XmlDocument document, string predicates, string path)
        {
            if ((predicates.Length == 0 && IsChildName(path)) || Lite(predicates, path) != null)
            {
                return true;
            }
            try
            {
                document.CreateNavigator().Select(Expression(predicates, path));
                return true;
            }
            catch (XPathException)
            {
                return false;
            }
        }

        private static XPathExpression Expression(string predicates, string path)
        {
            var selector = "self::node()" + predicates + (path == null ? "" : "/" + path);
            if (!expressions.TryGetValue(selector, out var expression))
            {
                expression = XPathExpression.Compile(selector);
                if (selector.Length <= 512 && expressions.Count < 512)
                    expressions.Add(selector, expression);
            }
            return expression;
        }

        private static string RequiredChild(string predicates, string path)
        {
            if (predicates.Length == 0)
            {
                var slash = path?.IndexOf('/') ?? -1;
                if (slash < 1 || path.Contains('|')) return null;
                var child = path.Substring(0, slash);
                return IsChildName(child) ? child : null;
            }
            if (predicates[0] != '[' || predicates[^1] != ']') return null;
            string name = null;
            for (int i = 1; i < predicates.Length;)
            {
                var match = ChildTerm.Match(predicates, i);
                if (!match.Success) return null;
                var first = match.Groups["first"].Value;
                if (name != null && name != first) return null;
                name = first;
                i += match.Length;
            }
            return name;
        }

        private static bool IsChildName(string path)
        {
            if (string.IsNullOrEmpty(path) || !(char.IsAsciiLetter(path[0]) || path[0] == '_')) return false;
            foreach (char c in path)
                if (!char.IsAsciiLetterOrDigit(c) && c != '_' && c != '-' && c != '.') return false;
            return true;
        }
    }
}
#endif

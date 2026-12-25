#if RW17
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Xml;

namespace RimWorldLoadingOptimizer
{
    internal sealed class XPathLite
    {
        private enum Axis { Child, Attribute, Text, Descendant, Within, Parent, Following }

        private enum Want { Any, Equal, NotEqual, First, All }

        private sealed class Step
        {
            public Axis Axis;
            public string Name;
            public readonly List<Test> Tests = new List<Test>();
        }

        private struct Search
        {
            public Want Want;
            public string Literal;
            public XmlNode Found;
            public List<XmlNode> Output;
        }

        private enum Kind { Or, And, Not, True, False, Exists, Equal, NotEqual, Contains, StartsWith, Translated, Position }

        private sealed class Test
        {
            public Kind Kind;
            public Test Left, Right;
            public Step[] Path;
            public string Literal, From, To;
            public int Number;
        }

        private sealed class Unsupported : Exception
        {
        }

        internal readonly struct Need
        {
            public readonly string[] Names;
            public readonly bool OrTag;

            public Need(string[] names, bool orTag)
            {
                Names = names;
                OrTag = orTag;
            }
        }

        private readonly Test[] tests;
        private readonly Step[] path;
        private readonly bool unordered;

        internal readonly List<Need> Needs = new List<Need>();

        private XPathLite(Test[] tests, Step[] path)
        {
            this.tests = tests;
            this.path = path;
            unordered = path != null && Unordered(path);
            foreach (var test in tests)
            {
                AddNeeds(test, Needs);
            }
            if (path != null)
            {
                AddNeeds(path, Needs);
            }
        }

        private static bool Unordered(Step[] steps)
        {
            for (var i = 0; i < steps.Length; i++)
            {
                if (steps[i].Axis is Axis.Parent or Axis.Following || steps[i].Axis is Axis.Descendant or Axis.Within && i + 1 < steps.Length)
                {
                    return true;
                }
            }
            return false;
        }

        private static void AddNeeds(Step[] steps, List<Need> needs)
        {
            foreach (var step in steps)
            {
                if (step.Axis is Axis.Parent or Axis.Following)
                {
                    return;
                }
                if (step.Name != null && step.Axis != Axis.Text)
                {
                    needs.Add(new Need(new[] { step.Axis == Axis.Attribute ? "@" + step.Name : step.Name }, step.Axis == Axis.Within));
                }
                foreach (var test in step.Tests)
                {
                    AddNeeds(test, needs);
                }
            }
        }

        private static void AddNeeds(Test test, List<Need> needs)
        {
            switch (test.Kind)
            {
                case Kind.And:
                    AddNeeds(test.Left, needs);
                    AddNeeds(test.Right, needs);
                    break;
                case Kind.Or:
                    var left = new List<Need>();
                    var right = new List<Need>();
                    AddNeeds(test.Left, left);
                    AddNeeds(test.Right, right);
                    if (left.Count != 0 && right.Count != 0)
                    {
                        needs.Add(new Need(left[0].Names.Union(right[0].Names).ToArray(), left[0].OrTag || right[0].OrTag));
                    }
                    break;
                case Kind.Exists:
                case Kind.Equal:
                case Kind.NotEqual:
                    AddNeeds(test.Path, needs);
                    break;
                case Kind.Contains:
                case Kind.StartsWith:
                case Kind.Translated:
                    if (test.Literal.Length != 0)
                    {
                        AddNeeds(test.Path, needs);
                    }
                    break;
            }
        }

        internal static XPathLite CompileWithin(string path)
        {
            try
            {
                var parser = new Parser(path);
                var steps = parser.Path(0, true, true);
                return parser.AtEnd && steps.Length != 0 ? new XPathLite(Array.Empty<Test>(), steps) : null;
            }
            catch (Unsupported)
            {
                return null;
            }
        }

        internal static XPathLite Compile(string predicates, string path, int above = 1)
        {
            try
            {
                var tests = new List<Test>();
                var parser = new Parser(predicates);
                while (!parser.AtEnd)
                {
                    tests.Add(parser.Predicate(above));
                    if (tests[^1].Kind == Kind.Position)
                    {
                        return null;
                    }
                }
                Step[] steps = null;
                if (path != null)
                {
                    parser = new Parser(path);
                    steps = parser.Path(0, true, false);
                    if (!parser.AtEnd || steps.Length == 0)
                    {
                        return null;
                    }
                }
                return new XPathLite(tests.ToArray(), steps);
            }
            catch (Unsupported)
            {
                return null;
            }
        }

        internal bool HoldsForRoot(XmlElement root, Func<string, List<string>, List<Need>, List<XmlElement>> candidates) =>
            Array.TrueForAll(tests, test => HoldsForRoot(test, root, candidates));

        private static bool HoldsForRoot(Test test, XmlElement root, Func<string, List<string>, List<Need>, List<XmlElement>> candidates)
        {
            switch (test.Kind)
            {
                case Kind.Or: return HoldsForRoot(test.Left, root, candidates) || HoldsForRoot(test.Right, root, candidates);
                case Kind.And: return HoldsForRoot(test.Left, root, candidates) && HoldsForRoot(test.Right, root, candidates);
                case Kind.Not: return !HoldsForRoot(test.Left, root, candidates);
            }
            if (test.Kind is not (Kind.Exists or Kind.Equal or Kind.NotEqual) || test.Path.Length == 0
                || test.Path[0] is not { Axis: Axis.Child, Name: not null } step || step.Tests.Exists(t => t.Kind == Kind.Position))
            {
                return Holds(test, root);
            }
            var needs = new List<Need>();
            List<string> defNames = null;
            foreach (var condition in step.Tests)
            {
                AddNeeds(condition, needs);
                defNames ??= DefNames(condition);
            }
            AddNeeds(test.Path[1..], needs);
            var defs = candidates(step.Name, defNames, needs);
            if (defs == null)
            {
                return Holds(test, root);
            }
            var search = new Search { Literal = test.Literal, Want = test.Kind == Kind.Equal ? Want.Equal : test.Kind == Kind.NotEqual ? Want.NotEqual : Want.Any };
            var position = 0;
            foreach (var def in defs)
            {
                if (def.LocalName == step.Name && def.NamespaceURI.Length == 0 && Accepts(step, def, ref position) && Visit(def, test.Path, 1, ref search))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<string> DefNames(Test test)
        {
            switch (test.Kind)
            {
                case Kind.And:
                    return DefNames(test.Left) ?? DefNames(test.Right);
                case Kind.Or:
                    var left = DefNames(test.Left);
                    var right = left == null ? null : DefNames(test.Right);
                    return right == null ? null : left.Concat(right).ToList();
                case Kind.Equal when test.Path.Length == 1 && test.Path[0] is { Axis: Axis.Child, Name: "defName", Tests.Count: 0 }:
                    return new List<string> { test.Literal };
                default:
                    return null;
            }
        }

        private const int PerWorker = 2048;

        internal void Append(List<XmlElement> defs, List<XmlNode> output)
        {
            if (defs.Count <= PerWorker)
            {
                Append(defs, 0, defs.Count, output);
                return;
            }
            var parts = new List<XmlNode>[(defs.Count + PerWorker - 1) / PerWorker];
            Parallel.For(0, parts.Length, i => Append(defs, i * PerWorker, Math.Min(defs.Count, (i + 1) * PerWorker), parts[i] = new List<XmlNode>()));
            foreach (var part in parts)
            {
                output.AddRange(part);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private void Append(List<XmlElement> defs, int from, int to, List<XmlNode> output)
        {
            var search = new Search { Want = Want.All, Output = output };
            for (var at = from; at < to; at++)
            {
                var def = defs[at];
                var kept = true;
                foreach (var test in tests)
                {
                    if (!Holds(test, def))
                    {
                        kept = false;
                        break;
                    }
                }
                if (!kept)
                {
                    continue;
                }
                if (path == null)
                {
                    output.Add(def);
                }
                else if (unordered)
                {
                    var found = new List<XmlNode>();
                    var within = new Search { Want = Want.All, Output = found };
                    Visit(def, path, 0, ref within);
                    if (found.Count > 1)
                    {
                        InOrder(def, new HashSet<XmlNode>(found), output);
                    }
                    else
                    {
                        output.AddRange(found);
                    }
                }
                else
                {
                    Visit(def, path, 0, ref search);
                }
            }
        }

        internal static void InOrder(XmlNode node, HashSet<XmlNode> wanted, List<XmlNode> output)
        {
            if (wanted.Contains(node))
            {
                output.Add(node);
            }
            if (node is not XmlElement element)
            {
                return;
            }
            if (element.HasAttributes)
            {
                foreach (XmlAttribute attribute in element.Attributes)
                {
                    if (wanted.Contains(attribute))
                    {
                        output.Add(attribute);
                    }
                }
            }
            for (var child = node.FirstChild; child != null; child = child.NextSibling)
            {
                InOrder(child, wanted, output);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static bool Holds(Test test, XmlNode node)
        {
            switch (test.Kind)
            {
                case Kind.Or: return Holds(test.Left, node) || Holds(test.Right, node);
                case Kind.And: return Holds(test.Left, node) && Holds(test.Right, node);
                case Kind.Not: return !Holds(test.Left, node);
                case Kind.True: return true;
                case Kind.False: return false;
            }
            var search = new Search { Literal = test.Literal };
            switch (test.Kind)
            {
                case Kind.Exists:
                    return Visit(node, test.Path, 0, ref search);
                case Kind.Equal:
                    search.Want = Want.Equal;
                    return Visit(node, test.Path, 0, ref search);
                case Kind.NotEqual:
                    search.Want = Want.NotEqual;
                    return Visit(node, test.Path, 0, ref search);
                default:
                    search.Want = Want.First;
                    var value = Visit(node, test.Path, 0, ref search) ? Value(search.Found) : "";
                    if (test.Kind == Kind.Translated)
                    {
                        return Translates(value, test);
                    }
                    return test.Kind == Kind.Contains ? value.Contains(test.Literal, StringComparison.Ordinal) : value.StartsWith(test.Literal, StringComparison.Ordinal);
            }
        }

        private static bool Translates(string value, Test test)
        {
            var at = 0;
            foreach (var c in value)
            {
                var from = test.From.IndexOf(c);
                if (from >= test.To.Length)
                {
                    continue;
                }
                if (at == test.Literal.Length || test.Literal[at] != (from < 0 ? c : test.To[from]))
                {
                    return false;
                }
                at++;
            }
            return at == test.Literal.Length;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static bool Visit(XmlNode context, Step[] steps, int at, ref Search search)
        {
            if (at == steps.Length)
            {
                switch (search.Want)
                {
                    case Want.Any: return true;
                    case Want.Equal: return Value(context) == search.Literal;
                    case Want.NotEqual: return Value(context) != search.Literal;
                    case Want.First: search.Found = context; return true;
                    default: search.Output.Add(context); return false;
                }
            }
            var step = steps[at];
            if (step.Axis == Axis.Attribute)
            {
                var attribute = (context as XmlElement)?.GetAttributeNode(step.Name);
                return attribute != null && Visit(attribute, steps, at + 1, ref search);
            }
            var position = 0;
            if (step.Axis == Axis.Parent)
            {
                return Visit(context.ParentNode, steps, at + 1, ref search);
            }
            if (step.Axis == Axis.Within)
            {
                if ((step.Name == null || context.LocalName == step.Name && context.NamespaceURI.Length == 0)
                    && Accepts(step, context, ref position) && Visit(context, steps, at + 1, ref search))
                {
                    return true;
                }
                for (var child = context.FirstChild; child != null; child = child.NextSibling)
                {
                    if (child is XmlElement && Visit(child, steps, at, ref search))
                    {
                        return true;
                    }
                }
                return false;
            }
            var inText = false;
            for (var child = step.Axis == Axis.Following ? context.NextSibling : context.FirstChild; child != null; child = child.NextSibling)
            {
                if (step.Axis == Axis.Text)
                {
                    var text = IsText(child);
                    if (text && !inText && Accepts(step, child, ref position) && Visit(child, steps, at + 1, ref search))
                    {
                        return true;
                    }
                    inText = text;
                    continue;
                }
                if (child is not XmlElement element)
                {
                    continue;
                }
                if ((step.Name == null || element.LocalName == step.Name && element.NamespaceURI.Length == 0)
                    && Accepts(step, element, ref position) && Visit(element, steps, at + 1, ref search))
                {
                    return true;
                }
                if (step.Axis == Axis.Descendant && Visit(element, steps, at, ref search))
                {
                    return true;
                }
            }
            return false;
        }

        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
        private static bool Accepts(Step step, XmlNode node, ref int position)
        {
            foreach (var test in step.Tests)
            {
                if (test.Kind == Kind.Position ? ++position != test.Number : !Holds(test, node))
                {
                    return false;
                }
            }
            return true;
        }

        private static bool IsText(XmlNode node) =>
            node.NodeType is XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.Whitespace or XmlNodeType.SignificantWhitespace;

        private static string Value(XmlNode node)
        {
            if (!IsText(node))
            {
                return node.InnerText;
            }
            var value = node.Value;
            for (var next = node.NextSibling; next != null && IsText(next); next = next.NextSibling)
            {
                value += next.Value;
            }
            return value;
        }

        private sealed class Parser
        {
            private readonly string text;
            private int at;

            public Parser(string text)
            {
                this.text = text;
                Space();
            }

            public bool AtEnd => at == text.Length;

            private char Now => at < text.Length ? text[at] : '\0';

            private void Space()
            {
                while (at < text.Length && text[at] is ' ' or '\t' or '\r' or '\n')
                {
                    at++;
                }
            }

            private bool Eat(string symbol)
            {
                if (string.CompareOrdinal(text, at, symbol, 0, symbol.Length) != 0)
                {
                    return false;
                }
                at += symbol.Length;
                Space();
                return true;
            }

            private void Need(string symbol)
            {
                if (!Eat(symbol))
                {
                    throw new Unsupported();
                }
            }

            private static bool Starts(char c) => char.IsAsciiLetter(c) || c == '_';

            private string PeekName()
            {
                if (!Starts(Now))
                {
                    return null;
                }
                var end = at + 1;
                while (end < text.Length && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '_' or '-' or '.'))
                {
                    end++;
                }
                if (end < text.Length && (text[end] == ':' || text[end] > 127))
                {
                    throw new Unsupported();
                }
                return text.Substring(at, end - at);
            }

            private bool EatWord(string word)
            {
                if (PeekName() != word)
                {
                    return false;
                }
                at += word.Length;
                Space();
                return true;
            }

            private string Literal()
            {
                var quote = Now;
                if (quote != '"' && quote != '\'')
                {
                    return null;
                }
                var end = text.IndexOf(quote, at + 1);
                if (end < 0)
                {
                    throw new Unsupported();
                }
                var value = text.Substring(at + 1, end - at - 1);
                at = end + 1;
                Space();
                return value;
            }

            public Test Predicate(int depth)
            {
                Need("[");
                Test test;
                if (char.IsAsciiDigit(Now))
                {
                    var start = at;
                    while (char.IsAsciiDigit(Now))
                    {
                        at++;
                    }
                    if (!int.TryParse(text.AsSpan(start, at - start), out var number))
                    {
                        throw new Unsupported();
                    }
                    Space();
                    test = new Test { Kind = Kind.Position, Number = number };
                }
                else
                {
                    test = Or(depth);
                }
                Need("]");
                return test;
            }

            private Test Or(int depth)
            {
                var left = And(depth);
                while (EatWord("or"))
                {
                    left = new Test { Kind = Kind.Or, Left = left, Right = And(depth) };
                }
                return left;
            }

            private Test And(int depth)
            {
                var left = Term(depth);
                while (EatWord("and"))
                {
                    left = new Test { Kind = Kind.And, Left = left, Right = Term(depth) };
                }
                return left;
            }

            private Test Term(int depth)
            {
                if (Eat("("))
                {
                    var inner = Or(depth);
                    Need(")");
                    if (!(AtEnd || Now is ']' or ')' || PeekName() is "and" or "or"))
                    {
                        throw new Unsupported();
                    }
                    return inner;
                }
                var literal = Literal();
                if (literal != null)
                {
                    var kind = Eat("!=") ? Kind.NotEqual : Eat("=") ? Kind.Equal : throw new Unsupported();
                    return new Test { Kind = kind, Literal = literal, Path = Operand(depth) };
                }
                var name = PeekName();
                if (name != null && name != "text")
                {
                    var start = at;
                    at += name.Length;
                    Space();
                    if (Eat("("))
                    {
                        return Function(name, depth);
                    }
                    at = start;
                }
                var path = Operand(depth);
                if (Eat("!="))
                {
                    return new Test { Kind = Kind.NotEqual, Path = path, Literal = Literal() ?? throw new Unsupported() };
                }
                if (Eat("="))
                {
                    return new Test { Kind = Kind.Equal, Path = path, Literal = Literal() ?? throw new Unsupported() };
                }
                return new Test { Kind = Kind.Exists, Path = path };
            }

            private Test Function(string name, int depth)
            {
                Test test;
                switch (name)
                {
                    case "not":
                        test = new Test { Kind = Kind.Not, Left = Or(depth) };
                        break;
                    case "true":
                        test = new Test { Kind = Kind.True };
                        break;
                    case "false":
                        test = new Test { Kind = Kind.False };
                        break;
                    case "contains":
                    case "starts-with":
                        var path = First(depth);
                        Need(",");
                        test = new Test { Kind = name == "contains" ? Kind.Contains : Kind.StartsWith, Path = path, Literal = Literal() ?? throw new Unsupported() };
                        break;
                    case "boolean":
                        test = new Test { Kind = Kind.Exists, Path = Operand(depth) };
                        break;
                    case "count":
                        test = new Test { Kind = Kind.Exists, Path = Operand(depth) };
                        Need(")");
                        var none = Eat("=");
                        if (!none && !Eat(">") || !Eat("0") || !(AtEnd || Now is ']' or ')' || PeekName() is "and" or "or"))
                        {
                            throw new Unsupported();
                        }
                        return none ? new Test { Kind = Kind.Not, Left = test } : test;
                    case "translate":
                        test = new Test { Kind = Kind.Translated, Path = First(depth) };
                        Need(",");
                        test.From = Literal() ?? throw new Unsupported();
                        Need(",");
                        test.To = Literal() ?? throw new Unsupported();
                        Need(")");
                        Need("=");
                        test.Literal = Literal() ?? throw new Unsupported();
                        return test;
                    default:
                        throw new Unsupported();
                }
                Need(")");
                if (Now is '=' or '!' or '<' or '>')
                {
                    throw new Unsupported();
                }
                return test;
            }

            private Step[] First(int depth)
            {
                var path = Operand(depth);
                return Unordered(path) ? throw new Unsupported() : path;
            }

            private Step[] Operand(int depth)
            {
                var path = Path(depth, false, false);
                if (Now is '<' or '>' or '+' or '|' or '*' or '-')
                {
                    throw new Unsupported();
                }
                return path;
            }

            public Step[] Path(int depth, bool outer, bool within)
            {
                var steps = new List<Step>();
                var deep = outer && !within && Eat("/");
                while (true)
                {
                    Step step = null;
                    if (Now == '.')
                    {
                        at++;
                        if (Now == '.')
                        {
                            at++;
                            if (deep || within || --depth < 0)
                            {
                                throw new Unsupported();
                            }
                            steps.Add(new Step { Axis = Axis.Parent });
                        }
                        Space();
                        if (deep || within || Now is '.' or '[' || char.IsAsciiDigit(Now))
                        {
                            throw new Unsupported();
                        }
                    }
                    else if (Eat("@"))
                    {
                        step = new Step { Axis = Axis.Attribute, Name = PeekName() };
                        if (deep || within || step.Name == null || step.Name == "xmlns")
                        {
                            throw new Unsupported();
                        }
                        at += step.Name.Length;
                        Space();
                    }
                    else if (Eat("*"))
                    {
                        step = new Step { Axis = within ? Axis.Within : deep ? Axis.Descendant : Axis.Child };
                    }
                    else if (!deep && !within && depth > 0 && Eat("following-sibling::"))
                    {
                        step = new Step { Axis = Axis.Following };
                        if (!Eat("*"))
                        {
                            step.Name = PeekName() ?? throw new Unsupported();
                            at += step.Name.Length;
                            Space();
                        }
                    }
                    else
                    {
                        var name = PeekName() ?? throw new Unsupported();
                        at += name.Length;
                        Space();
                        step = new Step { Axis = within ? Axis.Within : deep ? Axis.Descendant : Axis.Child, Name = name };
                        if (Eat("("))
                        {
                            if (name != "text" || deep || within)
                            {
                                throw new Unsupported();
                            }
                            Need(")");
                            step.Axis = Axis.Text;
                        }
                    }
                    if (step != null)
                    {
                        steps.Add(step);
                        if (step.Axis is Axis.Child or Axis.Descendant)
                        {
                            depth++;
                        }
                        within = false;
                        while (Now == '[')
                        {
                            var test = Predicate(depth);
                            if (step.Axis == Axis.Attribute || test.Kind == Kind.Position && (step.Axis is not (Axis.Child or Axis.Following) || step.Tests.Exists(t => t.Kind == Kind.Position)))
                            {
                                throw new Unsupported();
                            }
                            step.Tests.Add(test);
                        }
                    }
                    if (Now != '/')
                    {
                        return steps.ToArray();
                    }
                    at++;
                    if (step != null && step.Axis is Axis.Attribute or Axis.Text)
                    {
                        throw new Unsupported();
                    }
                    deep = Now == '/';
                    if (deep)
                    {
                        at++;
                    }
                    Space();
                }
            }
        }
    }
}
#endif

using RimWorld;
using RimWorldLoadingOptimizer;
using Verse;
using System.Xml;
using System.Xml.Linq;

namespace Verse
{
    public class CompProperties {}
    public class DefModExtension {}
    public class ThingDef
    {
        public ushort index;
        public List<CompProperties> comps = new();
        public List<DefModExtension> modExtensions;
    }
}

namespace RimWorld
{
    public class CompProperties_AffectedByFacilities : CompProperties
    {
        public List<ThingDef> linkableFacilities;
    }
}

internal static class ModSupportCases
{
    private sealed class Guest : DefModExtension {}

    internal static void Run(Action<bool,string> check, string root)
    {
        var path = Path.Combine(root, "templates.xml");
        foreach (var xml in new[] {
            "<Defs><Other><StatDef/></Other><StatDef xmlns='urn:ignore'/></Defs>",
            "<Defs><Other/><StatDef Name='a' Abstract='True'/><StatDef ParentName='a'/></Defs>",
            "<!DOCTYPE Defs [<!ENTITY key 'speed'>]><Defs><StatDef Name='&key;'/></Defs>" })
        {
            File.WriteAllText(path, xml);
            var expected = XDocument.Load(path).Root.Elements("StatDef").Select(x => x.ToString());
            var reader = new StatTemplateReader();
            reader.Scan(new[] { root });
            var actual = reader.Load(path).Root?.Elements("StatDef") ?? Enumerable.Empty<XElement>();
            check(expected.SequenceEqual(actual.Select(x => x.ToString())), "Un-Limited preserves direct StatDef elements and order");
        }
        File.WriteAllText(path, "<Defs><ThingDef><StatDef/></ThingDef></Defs>");
        check(new StatTemplateReader().Load(path).Root != null, "Un-Limited reads files the worker did not reach");
        var ahead = new StatTemplateReader();
        ahead.Scan(new[] { Path.Combine(root, "missing"), root });
        check(ahead.Load(path).Root == null, "Un-Limited does not read a file checked ahead again");
        File.WriteAllText(path, "<Defs><ThingDef/></Defs><");
        ahead = new StatTemplateReader();
        ahead.Scan(new[] { root });
        try { ahead.Load(path); check(false, "trailing malformed XML"); }
        catch (XmlException) { check(true, "Un-Limited preserves XML errors after skipped elements"); }
        File.Delete(path);

        var merged = new XmlDocument();
        merged.LoadXml("<Defs><A/><Planet Name='x'><b>1</b><biome k='v'><c>text</c><!--note--><d><e/></d></biome></Planet><B/></Defs>");
        var kept = (XmlElement)merged.SelectSingleNode("//biome");
        var copy = NodeCopy.Of(kept);
        check(copy.OuterXml == kept.OuterXml && copy.OwnerDocument != merged, "a def keeps an equal copy of its XML outside the def document");
        check(copy.ParentNode.Name == "Planet" && copy.ParentNode.Attributes["Name"].Value == "x" && copy.OwnerDocument.DocumentElement.Name == "Defs" && copy.OwnerDocument.OuterXml.Length < merged.OuterXml.Length, "the copy keeps its parents without their other children");

        merged.LoadXml("<Defs note='n'><A><defName>x</defName><c>1</c></A><B><defName>y</defName></B><A><defName>z</defName><c k='v'/></A></Defs>");
        var reduced = NodeCopy.Reduce(merged, new HashSet<string> { "Defs/A[defName='z']/c/@k", "Defs/A[defName='x']/c", "Defs/A[defName='missing']", "Defs" });
        check(reduced.OuterXml == "<Defs note=\"n\"><A><defName>x</defName><c>1</c></A><A><defName>z</defName><c k=\"v\" /></A></Defs>", "a reduced document keeps only the defs its patches touch, in order");

        var all = Enumerable.Range(0, 12).Select(i => new ThingDef { index = (ushort)i }).ToList();
        all[1].modExtensions = new() { new DefModExtension(), new Guest(), new Guest() };
        var allowed = new HashSet<ThingDef> { all[8], all[0] };
        List<ThingDef> Select(bool callback = false) => HospitalityCandidates.Select(all, allowed, typeof(Guest), callback);
        check(Select().SequenceEqual(new[] { all[0], all[1], all[8] }), "Hospitality visits indirect guest beds once in game order");
        // The guest is disallowed before the original bed. Its indirect Allows
        // result must still trigger the recursive removal of its virtual def.
        HashSet<ThingDef> Apply(IEnumerable<ThingDef> candidates)
        {
            var state = new HashSet<ThingDef>(allowed);
            foreach (var def in candidates)
            {
                if (!state.Contains(def == all[1] ? all[8] : def)) continue;
                if (def == all[1]) state.Remove(all[0]);
                if (def != all[0]) state.Remove(def);
            }
            return state;
        }
        check(Apply(Select()).SetEquals(Apply(all)) && !Apply(Select()).Contains(all[0]),
            "Hospitality guest redirect preserves virtual def removal");
        allowed.Add(all[1]);
        check(Select().Count == 3 && Select(true) == all, "Hospitality avoids duplicates and leaves callbacks alone");
        allowed.Add(all[5]);
        check(Select() == all, "dense filter uses game loop");
        allowed.Clear();
        check(Select().Count == 0, "Hospitality empty filters need no calls");
        allowed.Add(new ThingDef());
        check(Select() == all, "unregistered filter entry uses game loop");

        var first = new CompProperties_AffectedByFacilities { linkableFacilities = new() { all[3], all[3] } };
        var second = new CompProperties_AffectedByFacilities { linkableFacilities = new() { all[4] } };
        all[0].comps.AddRange(new[] { first, second });
        all[2].comps.Add(first);
        check(FacilityScan.Find(all, all[3]).SequenceEqual(new[] { all[0], all[2] }) && FacilityScan.Find(all, all[4]).Count == 0,
            "facility scan preserves order and first component");
        first.linkableFacilities[0] = first.linkableFacilities[1] = all[4];
        check(FacilityScan.Find(all, all[4]).SequenceEqual(new[] { all[0], all[2] }) && FacilityScan.Find(all, all[3]).Count == 0,
            "facility scan sees in-place link change");
        all[0].comps[0] = second;
        first.linkableFacilities = null;
        check(FacilityScan.Find(all, all[4]).SequenceEqual(new[] { all[0] }), "facility scan sees component change and missing links");
        var many = Enumerable.Range(0, 1003).Select(i => new ThingDef()).ToList();
        for (var i = 0; i < many.Count; i += 7) many[i].comps.Add(second);
        check(FacilityScan.Find(many, all[4]).SequenceEqual(many.Where((_, i) => i % 7 == 0)) && FacilityScan.Find(new(), all[4]).Count == 0,
            "facility scan keeps game order across parts");
        many[500].comps = null;
        try { FacilityScan.Find(many, all[4]); check(false, "facility scan error"); }
        catch (NullReferenceException) { check(true, "facility scan preserves the original error"); }
        var here = typeof(FacilityScan).Assembly;
        var tokens = MemberReferences.Tokens(here, "NoSuchMember", nameof(Enumerable.Range));
        byte[] Il(string name) => typeof(ModSupportCases).GetMethods((System.Reflection.BindingFlags)60).Single(m => m.Name == name).GetMethodBody().GetILAsByteArray();
        check(tokens.Count > 0 && MemberReferences.Tokens(here, "NoSuchMember").Count == 0, "member reference table finds used names only");
        check(tokens.All(t => here.ManifestModule.ResolveMethod(t).Name == nameof(Enumerable.Range)), "member reference tokens resolve to the searched method");
        check(MemberReferences.Contains(Il("CallsRange"), tokens) && !MemberReferences.Contains(Il("CallsNothing"), tokens), "token search finds the call and nothing else");
    }

    static int CallsRange() => Enumerable.Range(0, 3).Count();

    static int CallsNothing() => Environment.TickCount;
}

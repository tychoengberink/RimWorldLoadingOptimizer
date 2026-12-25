using System.Xml;
using RimWorldLoadingOptimizer;

static class PatchJournalCases
{
    private static readonly string[] Queries =
    {
        "/Defs/D[defName='d{0}']", "Defs/D[defName='d{0}']/comps/li", "/Defs/*[@Name='N{0}']/stats", "Defs/D[@ParentName='N{0}']",
        "/Defs/D[defName='d{0}']/comps/li[@Class='C{1}']", "/Defs/D[defName='d{0}']/stats/@kind", "/Defs/D[defName='d{0}']/defName/text()",
        "/Defs/D[comps/li/v='{1}']", "/Defs/D[defName='d{0}' or defName='d{1}']/stats | /Defs/E[defName='d{0}']", "Defs/D/comps/li[v='{1}']/..",
        "/Defs/D[defName='absent']", "Defs", "/Defs/E",
    };

    private static XmlDocument Build(int defs)
    {
        var doc = new XmlDocument();
        doc.LoadXml("<Defs>" + string.Concat(Enumerable.Range(0, defs).Select(i =>
            $"<{(i % 7 == 0 ? "E" : "D")} Name='N{i}' ParentName='N{i % 9}'><!-- c --><defName>d{i}</defName><comps><li Class='C{i % 5}'><v>{i % 11}</v></li><li/></comps><stats kind='k{i % 3}'>s</stats></{(i % 7 == 0 ? "E" : "D")}>")) + "</Defs>");
        return doc;
    }

    private static string Patch(XmlDocument doc, int changeAt, ref bool previousOk)
    {
        var random = new Random(7);
        var root = doc.DocumentElement;
        var value = new XmlDocument();
        FastXPath.StartTimer();
        PatchJournal.Start(doc);
        for (var step = 0; step < 600; step++)
        {
            var query = string.Format(Queries[random.Next(Queries.Length)], random.Next(60), random.Next(11));
            var kind = random.Next(9);
            value.LoadXml($"<value><li Class='C{random.Next(5)}'><v>{(step == changeAt ? "changed" : random.Next(11).ToString())}</v></li>text</value>");
            if (kind == 0)
            {
                FastXPath.SelectSingleNode(doc, query)?.OwnerDocument.CreateComment("x");
                continue;
            }
            foreach (XmlNode node in FastXPath.SelectNodes(doc, query).Cast<XmlNode>().ToArray())
            {
                if (node == root || node.ParentNode == null && node is not XmlAttribute)
                {
                    continue;
                }
                var fresh = doc.ImportNode(value.DocumentElement.FirstChild, true);
                switch (kind)
                {
                    case 1 when node is XmlElement: node.AppendChild(fresh); break;
                    case 2 when node is XmlElement: node.PrependChild(fresh); break;
                    case 3 when node is XmlElement && random.Next(3) == 0: node.ParentNode.ReplaceChild(fresh, node); break;
                    case 4 when node is XmlElement && random.Next(6) == 0: node.ParentNode.RemoveChild(node); break;
                    case 5 when node is XmlElement e: e.SetAttribute("Name", "N" + random.Next(60)); break;
                    case 6 when node is XmlElement e: e.RemoveAttribute("ParentName"); break;
                    case 7 when node is XmlAttribute or XmlText: node.Value = "d" + random.Next(60); break;
                    case 8 when node.ParentNode == root: root.InsertBefore(node.CloneNode(true), root.ChildNodes[random.Next(root.ChildNodes.Count)]); break;
                }
            }
            var some = root.ChildNodes[random.Next(root.ChildNodes.Count)];
            var walked = root.FirstChild == some ? null : root.ChildNodes.Cast<XmlNode>().TakeWhile(n => n != some).Last();
            if (PatchJournal.TryPrevious(some, out var previous))
            {
                previousOk &= previous == walked;
            }
        }
        PatchJournal.Stop(false);
        FastXPath.StopWindow(null);
        PatchJournal.Saving.Wait();
        return doc.OuterXml;
    }

    public static void Run(Action<bool, string> check, string root)
    {
        var file = Path.Combine(root, "patch-journal.bin");
        var previousOk = true;
        string With(int defs, int changeAt, string build = "a")
        {
            PatchJournal.Prepare(file, build);
            return Patch(Build(defs), changeAt, ref previousOk);
        }
        string Without(int defs, int changeAt) => Patch(Build(defs), changeAt, ref previousOk);

        var plain = Without(200, -1);
        var changed = Without(200, 300);
        check(plain != changed && With(200, -1) == plain && PatchJournal.Replayed == 0 && PatchJournal.Missed > 400, "first start searches and writes the patch journal");
        var searches = PatchJournal.Missed;
        check(With(200, -1) == plain && PatchJournal.Missed == 0 && PatchJournal.Replayed == searches, "same document and patches: every search comes from the journal, same document");
        check(With(200, 300) == changed && PatchJournal.Replayed > 100 && PatchJournal.Missed > 100, "a changed patch value: searches again from there on, same document as without the journal");
        check(With(200, 300) == changed && PatchJournal.Missed == 0, "the journal is complete again on the start after a change");
        DevSwitches.Verify = true;
        check(With(200, 300) == changed && PatchJournal.Missed == 0 && PatchJournal.Mismatches.Count == 0, "verify finds every journal answer equal to the XPath engine");
        DevSwitches.Verify = false;
        check(With(201, 300) == Without(201, 300) && PatchJournal.Replayed == 0, "one more def in the document: no old answer is used");
        With(200, -1);
        check(With(200, -1, "b") == plain && PatchJournal.Replayed == 0, "another build of the game or the mod: no old answer is used");
        var bytes = File.ReadAllBytes(file);
        bytes[bytes.Length / 2] ^= 1;
        File.WriteAllBytes(file, bytes);
        check(With(200, -1, "b") == plain && PatchJournal.Replayed == 0, "a damaged journal is ignored");
        ulong After(Action<XmlElement> change)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<Defs><T P='Base' Q='b'><defName>X</defName><label>x</label></T></Defs>");
            PatchJournal.Prepare(file, "c");
            FastXPath.StartTimer();
            PatchJournal.Start(doc);
            change((XmlElement)doc.DocumentElement.FirstChild);
            var hash = PatchJournal.Fingerprint;
            PatchJournal.Stop(false);
            FastXPath.StopWindow(null);
            PatchJournal.Saving.Wait();
            return hash;
        }
        var edits = new Action<XmlElement>[]
        {
            t => { }, t => t.RemoveChild(t.FirstChild), t => t.RemoveChild(t.LastChild), t => t.RemoveAttribute("P"), t => t.RemoveAttribute("Q"), t => t.Attributes[1].Value = "new",
            t => t.LastChild.FirstChild.Value = "new", t => t.SetAttribute("R", "r"), t => t.Attributes.Prepend(t.OwnerDocument.CreateAttribute("R")).Value = "r",
        };
        check(edits.Select(After).Distinct().Count() == edits.Length, "attributes and children in the same place give different fingerprints");
        check(previousOk, "previous siblings under the root are followed through every change");
    }
}

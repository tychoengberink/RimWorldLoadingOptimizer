using System.Reflection;
using System.Xml;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorldLoadingOptimizer;
using Verse;

var root = GenFilePaths.SaveDataFolderPath;
var dir = Path.Combine(root, "RimWorldLoadingOptimizer", "xmlcache");
var meta = Path.Combine(dir, "defs.meta");
var config = Path.Combine(Directory.CreateDirectory(GenFilePaths.ConfigFolderPath).FullName, "Mod_RLO_RLOMod.xml");
var input = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Defs")).FullName, "a.xml");
var mod = LoadedModManager.RunningModsListForReading.Single();
var failures = 0;
void Check(bool ok, string description)
{
    Console.WriteLine((ok ? "PASS " : "FAIL ") + description);
    if (!ok) failures++;
}
object Field(string name) => typeof(XmlCache).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)?.GetValue(null);
string Key()
{
    XmlCache.Install(new Harmony("test"));
    return ((Task<string>)Field("fingerprint")).Result;
}
try
{
    ModSupportCases.Run(Check, root);
    PatchJournalCases.Run(Check, root);
    Check(ModClassProgress.Needed(6, new[] { 1, 1, 4, 2, -1 }).SequenceEqual(new[] { 0, 2, 4, 4, 4, 4 }),
        "mod classes: a mod waits for its own last class and for every mod before it");
    var profile = Path.Combine(root, "startup-1-0.jitprofile");
    bool Replayed(Action before)
    {
        File.WriteAllText(profile, "recorded");
        ProfileSeal.Close(profile, DateTime.UtcNow.AddMinutes(-1));
        before();
        return ProfileSeal.Open(profile) && File.Exists(profile);
    }
    Check(Replayed(() => { }) && ProfileSeal.Open(profile) && !File.Exists(profile), "JIT profile: replayed once after a finished recording, thrown away when the replay never finished");
    Check(!Replayed(() => File.WriteAllText(profile, "recordee")) && !Replayed(() => File.Delete(profile + ".sha256")) && !Replayed(() => File.WriteAllText(profile + ".sha256", "")),
        "JIT profile: a damaged or unsealed file is never replayed");
    File.WriteAllText(profile, "recorded");
    ProfileSeal.Close(profile, DateTime.UtcNow.AddMinutes(1));
    Check(!File.Exists(profile + ".sha256"), "JIT profile: a file from an earlier start is not sealed again");
    Directory.CreateDirectory(profile + ".sha256");
    Check(!ProfileSeal.Open(profile), "JIT profile: not used when its seal cannot be removed");
    Directory.Delete(profile + ".sha256");
    var tiering = new byte[64];
    foreach (var (at, number) in new[] { (12, 30), (16, 4000), (20, 100), (24, 0), (28, 0x101), (32, 13) })
    {
        BitConverter.TryWriteBytes(tiering.AsSpan(at), number);
    }
    var twice = tiering.Concat(tiering).ToArray();
    Check(CodeTiering.DelayAt(tiering) == 20 && CodeTiering.DelayAt(twice) == -1 && CodeTiering.DelayAt(new byte[64]) == -1,
        "code tiering: the waiting time is only found between the settings around it, and only once");
    var delays = CodeTiering.Find();
    Check(Environment.Version.Major == 10 ? delays.Count == 1 && System.Runtime.InteropServices.Marshal.ReadInt32(delays[0]) == 100 : delays.Count <= 1,
        $"code tiering: found {delays.Count} time(s) in {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}, once in the game's runtime");
    var beside = Directory.CreateTempSubdirectory("rlo-start").FullName;
    try
    {
        var none = StartFile.PathFor(beside, "Game");
        var own = Path.Combine(beside, "Game.runtimeconfig.json");
        File.WriteAllText(own, "{}");
        var file = StartFile.PathFor(beside, "Game");
        var four = StartFile.Content(4);
        var values = System.Text.Json.JsonDocument.Parse(four).RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");
        Check(none == null && file == Path.Combine(beside, "Game.runtimeconfig.dev.json") && values.GetProperty("System.GC.Server").GetBoolean() && values.GetProperty("System.GC.HeapCount").GetInt32() == 4,
            "start file: valid JSON, only beside the game's own settings file");
        Check(StartFile.Apply(file, null) == null && StartFile.Apply(file, four).StartsWith("wrote") && StartFile.Apply(file, four) == null && StartFile.Apply(file, StartFile.Content(8)).StartsWith("wrote")
            && File.ReadAllText(file) == StartFile.Content(8) && StartFile.Apply(file, null).StartsWith("removed") && Directory.GetFiles(beside).Length == 1,
            "start file: written, updated and removed without leaving anything behind");
        foreach (var other in new[] { "", "{ }", four.Replace("4,", "2,"), four + " " })
        {
            File.WriteAllText(file, other);
            Check(StartFile.Apply(file, four).StartsWith("left alone") && StartFile.Apply(file, null) == null && File.ReadAllText(file) == other, "start file: a file somebody else made or changed is never touched");
        }
        var before = StartFile.GameHasItsOwn(file);
        File.WriteAllText(own, "{\"System.GC.Server\": false}");
        Check(!before && StartFile.GameHasItsOwn(file), "start file: not used once the game brings settings of its own");
    }
    finally
    {
        Directory.Delete(beside, true);
    }
    Check(RestartSettings.WithHook(null, "/a/h.dll", ':') == "/a/h.dll" && RestartSettings.WithHook("/x.dll", "/a/h.dll", ':') == "/x.dll:/a/h.dll"
        && RestartSettings.WithHook("/x.dll:/a/h.dll", "/a/h.dll", ':') == null && RestartSettings.WithHook(null, "/a:b/h.dll", ':') == null && RestartSettings.WithHook(null, "h.dll", ':') == null,
        "startup hook: added once, after hooks that are already there, never with a path the runtime would split");
    Check(RestartSettings.WithoutHook("/x.dll:/a/RimWorldLoadingOptimizer.StartupHook.dll", ':') == "/x.dll" && RestartSettings.WithoutHook("/a/RimWorldLoadingOptimizer.StartupHook.dll", ':') == "",
        "startup hook: taken out again without touching the hooks of others");
    foreach (var size in new[] {64, 65, 127, 128, 129, 513})
        Check(ResearchCases.Matches(size, size), $"research neighbors preserve collision order across moves with {size} projects");

    var history = Path.Combine(root, "atlas", "history.txt");
    var keyA = new string('A', 64);
    var keyB = new string('B', 64);
    var prefetchFile = Path.Combine(root, "RimWorldLoadingOptimizer", "atlas-page-keys.txt");
    AtlasPagePrefetch.OpenPostfix("outside", false, true);
    AtlasPagePrefetch.BakePrefix();
    AtlasPagePrefetch.OpenPostfix(keyA, false, true);
    AtlasPagePrefetch.OpenPostfix("skipped", false, false);
    AtlasPagePrefetch.OpenPostfix(keyB, true, true);
    var bakeError = new Exception("injected bake failure");
    Check(AtlasPagePrefetch.BakeFinalizer(bakeError) == bakeError && !File.Exists(prefetchFile),
          "failed atlas bake does not publish prefetch hints");
    AtlasPagePrefetch.BakeFinalizer(null);
    Check(File.ReadAllLines(prefetchFile).SequenceEqual(new[] { keyA, keyB }),
          "record both cold and warm page requests in order, ignoring skipped lookups");
    var pagesA = new[] { keyA };
    var pagesB = new[] { keyB };
    Check(ReferenceEquals(AtlasHistory.Rotate(history, pagesA), pagesA), "first sweep leaves current pages alone");
    Check(AtlasHistory.Rotate(history, pagesB).SequenceEqual(new[] { keyB, keyA }), "one temporary switch keeps both atlas sets");
    Check(AtlasHistory.Rotate(history, pagesA).SequenceEqual(new[] { keyA, keyB }), "switching back retains original keys");
    Check(ReferenceEquals(AtlasHistory.Rotate(history, pagesA), pagesA), "second identical boot expires old pages");
    Check(AtlasHistory.Rotate(history, Array.Empty<string>()).SequenceEqual(pagesA) &&
          AtlasHistory.Rotate(history, Array.Empty<string>()).Count == 0, "empty boot gets only one grace sweep");
    File.WriteAllText(history, "corrupt");
    Check(ReferenceEquals(AtlasHistory.Rotate(history, pagesB), pagesB), "ignore malformed history");
    var many = Enumerable.Range(1, 50).Select(i => i.ToString("X64")).Append("other-key").ToArray();
    Check(AtlasHistory.Rotate(history, many).Contains("other-key") && File.ReadAllLines(history).Length == 32,
          "cap retained pages without dropping current game keys");
    Check(AtlasHistory.Rotate(history, pagesA).Count == 33, "retain at most 32 extra pages");
    // Exercise the real query parser, live index and patch-window lifecycle.
    var tree = new XmlDocument();
    tree.LoadXml("<Defs><D ParentName='P'><defName>A</defName><flag/></D>" +
        "<D Name='B'><defName>B</defName><flag/></D><D><defName>A</defName></D>" +
        string.Concat(Enumerable.Repeat("<D><other/></D>", 1100)) + "<Rare><flag/></Rare></Defs>");
    bool SameQuery(string query)
    {
        var actual = FastXPath.SelectNodes(tree, query).Cast<XmlNode>().ToArray();
        return actual.SequenceEqual(tree.SelectNodes(query).Cast<XmlNode>());
    }
    FastXPath.StartTimer();
    try
    {
        Check(SameQuery("/Defs/D[defName='A' and flag]/flag") &&
              SameQuery("Defs/D[@ParentName = 'P' and not(other)]") &&
              SameQuery("/Defs/D[@Name='B' and flag]") &&
              FastXPath.IndexedConjunctions == 3, "mandatory keys narrow candidates and retain all conditions");
        Check(SameQuery("/Defs/D[defName='A' and flag or @Name='B']") &&
              SameQuery("/Defs/D[defName='A' and (flag or other)]") &&
              FastXPath.IndexedConjunctions == 3, "disjunctions cannot discard alternative matches");
        var firstDef = (XmlElement)tree.DocumentElement.FirstChild;
        firstDef["defName"].InnerText = "C";
        firstDef.SetAttribute("ParentName", "Q");
        Check(SameQuery("Defs/D[defName='C' and flag]") &&
              SameQuery("Defs/D[defName='A' and flag]") &&
              SameQuery("Defs/D[@ParentName='Q' and flag]"), "reindex changed names before conjunction lookup");
        const string keyed = "/Defs/D[defName='C' and flag]";
        var beforeQuery = GC.GetAllocatedBytesForCurrentThread();
        var selected = FastXPath.SelectNodes(tree, keyed);
        var queryBytes = GC.GetAllocatedBytesForCurrentThread() - beforeQuery;
        Check(selected.Count == 1 && selected[0] == firstDef && queryBytes < 32768,
              $"indexed conjunction avoids 1,100 per-definition evaluations ({queryBytes} bytes)");
        Check(SameQuery("/Defs/D[defName='C' and flag or(@Name='B')]") &&
              SameQuery("/Defs/D[@ParentName='Q' and not(other)]/flag") &&
              SameQuery("/Defs/D[defName='C' and flag][@Name='absent']"),
              "function-style spacing, negation and trailing predicates preserve native results");
        var furniture = new XmlDocument();
        furniture.LoadXml("<Defs><ThingDef Name='Ferny_HoloProjectorBase' ParentName='LampBase'/>" +
            "<ThingDef ParentName='LampBase'><defName>ucp_holodancerbase</defName></ThingDef>" +
            "<ThingDef ParentName='LampBase'><defName>ucp_holodancerbasemale</defName></ThingDef></Defs>");
        const string projectors = "Defs/ThingDef[@ParentName='LampBase' and (defName='ucp_holodancerbase' or defName='ucp_holodancerbasemale')]";
        foreach (XmlElement projector in FastXPath.SelectNodes(furniture, projectors))
            projector.SetAttribute("ParentName", "Ferny_HoloProjectorBase");
        Check(FastXPath.SelectNodes(furniture, projectors).Count == 0 &&
              FastXPath.SelectNodes(furniture, "Defs/ThingDef[@ParentName='Ferny_HoloProjectorBase']").Count == 2 &&
              FastXPath.SelectNodes(furniture, "Defs/ThingDef[@Name='Ferny_HoloProjectorBase']").Count == 1,
              "projector patch changes both children and preserves the parent when present");

        var scans = FastXPath.DocumentScans;
        Check(SameQuery("/Defs/D[not(flag)]") && SameQuery("Defs/*/flag") &&
              SameQuery("/Defs/Rare[flag]") && FastXPath.DocumentScans == scans + 2,
              "only dense tags and wildcards use document scans");
        var odd = new XmlDocument();
        odd.LoadXml("<Defs><D ParentName='P' rank='2'/><D ParentName='P' rank='2'/><m:D xmlns:m='urn:mod' Name='A'/></Defs>");
        Check(new[] { "Defs/D[@ParentName='P'][@rank + 0]", "Defs/*[@Name='A']", "Defs/*[@ParentName='P']" }.All(query =>
              FastXPath.SelectNodes(odd, query).Cast<XmlNode>().SequenceEqual(odd.SelectNodes(query).Cast<XmlNode>())),
              "numeric predicates keep their position meaning and wildcards see namespaced defs");
        XmlNode detached = null;
        XmlNodeChangedEventHandler during = (_, e) => detached = FastXPath.SelectNodes(odd, "Defs/D/flag")[0];
        odd.DocumentElement.FirstChild.AppendChild(odd.CreateElement("flag"));
        odd.NodeRemoving += during;
        odd.DocumentElement.FirstChild.RemoveChild(odd.DocumentElement.FirstChild.FirstChild);
        odd.NodeRemoving -= during;
        Check(detached.ParentNode == null && FastXPath.SelectNodes(odd, "Defs/D/flag").Count == 0, "a query made while a node is being removed is not remembered");
        const string repeated = "/Defs/D[defName='B']/flag";
        var mutations = new Action<XmlElement>[]
        {
            def => def.AppendChild(tree.CreateElement("flag")),
            def => def.RemoveChild(def.LastChild),
            def => def["defName"].InnerText = "Z",
            def => def["defName"].FirstChild.Value = "B",
            def => def["flag"].SetAttribute("Class", "x"),
        };
        var subject = (XmlElement)tree.SelectSingleNode("/Defs/D[defName='B']");
        FastXPath.SelectNodes(tree, repeated);
        var answers = FastXPath.Repeated;
        Check(SameQuery(repeated) && FastXPath.Repeated == answers + 1 && mutations.All(mutate =>
        {
            mutate(subject);
            answers = FastXPath.Repeated;
            return SameQuery(repeated) && FastXPath.Repeated == answers;
        }), "a repeated query is answered from memory until the document changes");
        tree.DocumentElement.PrependChild(tree.DocumentElement.LastChild);
        Check(SameQuery("Defs/*/flag") && SameQuery("/Defs/D[flag]/defName"), "document scans preserve order after moving a definition");
    }
    finally { FastXPath.StopWindow(null); }
    Check(!FastXPath.HasIndex(tree) && StartupSelectors.Count == 0, "patch window releases index and expressions");

    DevSwitches.NoDirectXPath = false;
    FastXPath.StartTimer();
    try
    {
        var wide = new XmlDocument();
        wide.LoadXml("<Defs><T Name='A'><defName>a</defName><subs><li Class='J'><n>1</n></li><li Class='K'><subs><li Class='J'/><n>2</n></subs></li></subs></T>" +
            "<K><defName>k</defName><race>a</race><li Class='J'/></K><T ParentName='A' MayRequire='Some.Mod'><defName>b</defName><n>1</n></T><li><n>1</n></li></Defs>");
        var shapes = new[]
        {
            "//li", ".//li[@Class='J']", "//li[n='1']/n", "//T//li", "//T/subs//li[@Class='J']", "Defs//li/subs/li", "Defs//*[n]", "Defs//*[@Class='K']/subs/n",
            "Defs/T/subs/li[n='1']/../li", "Defs/T//li/..", "Defs/T/subs/li[1]/following-sibling::*[1]", "Defs/T[../K[race='a']]/defName",
            "Defs/T[defName='b'] | Defs/K | //li", "Defs/K/race | Defs/T[@Name='A']/defName", "Defs[T/defName='b']/K/race", "Defs[not(T/defName='zz')]", "Defs[K[race='zz']]/T",
            "Defs[T[defName='b']]/K", "Defs[T[defName='k']]/K", "Defs[T[defName='zz' or defName='b'][n='1']]/K", "Defs[T[defName='b' and n='2']]/K", "Defs[not(T[defName='a']/subs/li[@Class='J'])]/K",
            "Defs[T[defName='a' or n]/subs//n='2']/K", "Defs[T[2]/n]/K", "Defs[T/n!='1' or K/li]/T", "Defs[*[defName='k']]/T", "Defs[T[defName='b']/../K[race='a']]/T", "Defs[T='x']/K", "Defs[K][T[@ParentName='A']]/K/race",
            "Defs/T[translate(@MayRequire,'ABCDEFGHIJKLMNOPQRSTUVWXYZ','abcdefghijklmnopqrstuvwxyz')='some.mod']", "Defs/T[count(subs/li)=0]", "Defs/T[count(subs//li)>0]", "Defs/T[boolean(n)]", "Defs/T[./following-sibling::T]", "Defs/T[./following-sibling::K/race]", "//Defs/T[n]",
        };
        bool Refuses(string query) { try { FastXPath.SelectNodes(wide, query); return false; } catch (System.Xml.XPath.XPathException) { return true; } }
        bool AllSame() => shapes.All(query => FastXPath.SelectNodes(wide, query).Cast<XmlNode>().SequenceEqual(wide.SelectNodes(query).Cast<XmlNode>()));
        var missedBefore = FastXPath.Fallbacks;
        Check(AllSame() && FastXPath.Fallbacks == missedBefore, "unions, parents, siblings and nested searches are answered without the XPath engine");
        Check(Refuses("Defs[T[defName='zz']]/T[@Name=='B']/n") && Refuses("Defs[T[defName='zz']]/T[foo(x)]") && Refuses("Defs[T[defName='zz']]/"),
            "a mistake after a root condition that does not hold is still an error");
        Check(Refuses("/Defs/T[defName='zz']/subs/") && Refuses("/Defs/T[defName='zz']/subs/li[@Class='J'") && Refuses("/Defs/T[defName='zz']/subs[foo(x)]")
            && FastXPath.SelectNodes(wide, "/Defs/T[defName='zz']/subs/li[@Class='J']").Count == 0, "a mistake after a def that does not exist is still an error");
        var foreignOnly = new XmlDocument();
        foreignOnly.LoadXml("<Defs><T xmlns='urn:x'/></Defs>");
        Check(FastXPath.SelectNodes(foreignOnly, "Defs[not(U)]/*").Count == 1, "a wildcard finds defs in another namespace");
        var top = (XmlElement)wide.DocumentElement.FirstChild;
        var edits = new Action[]
        {
            () => top["subs"].AppendChild(top["subs"].FirstChild.CloneNode(true)),
            () => wide.DocumentElement.InsertBefore(wide.DocumentElement.LastChild.CloneNode(true), top),
            () => top.SetAttribute("Class", "J"),
            () => wide.DocumentElement["K"].InnerXml = "<subs><li Class='K'><n>1</n><n>2</n></li></subs>",
            () => wide.DocumentElement.RemoveChild(top),
            () => wide.DocumentElement.PrependChild(top),
        };
        Check(edits.All(edit => { edit(); return AllSame(); }), "the index of nested names follows every change to the document");
    }
    finally
    {
        FastXPath.StopWindow(null);
        DevSwitches.NoDirectXPath = true;
    }

    var broad = new XmlDocument();
    broad.LoadXml("<Defs>" + string.Concat(Enumerable.Repeat("<D><other/></D>", 100)) +
        "<D><race><body>Human</body></race></D><D><race/><race><body>A or B</body></race></D>" +
        "<D><race xmlns='foreign'><body>Human</body></race></D></Defs>");
    var candidates = broad.DocumentElement.ChildNodes.Cast<XmlElement>().ToList();
    bool SameBroad(string predicate, string tail)
    {
        var selected = new List<XmlNode>();
        StartupSelectors.Append(candidates, predicate, tail, selected);
        var xpath = "/Defs/D" + predicate + (tail == null ? "" : "/" + tail);
        return selected.SequenceEqual(broad.SelectNodes(xpath).Cast<XmlNode>());
    }
    var skipped = StartupSelectors.Skipped;
    Check(SameBroad("[race/body='Human' or race/body='A or B']", null) &&
          SameBroad("", "race/body") && StartupSelectors.Skipped == skipped + 202,
          "skip only missing required children in broad queries");
    skipped = StartupSelectors.Skipped;
    Check(SameBroad("[race/body='Human' or other]", null) && SameBroad("[not(race)]", null) &&
          SameBroad("[race = false()]", null) && StartupSelectors.Skipped == skipped,
          "alternative children, negation and boolean comparisons keep native evaluation");
    candidates[0].InnerXml = "<race><body>Human</body></race>";
    Check(SameBroad("[race/body='Human']", "race"), "required-child check sees newly inserted elements");
    StartupSelectors.Clear();

    var selectorDoc = new XmlDocument();
    selectorDoc.LoadXml("<Defs><D><a/><a xmlns='x'/><a n='2'/></D><D><a n='3'/></D></Defs>");
    var defs = selectorDoc.DocumentElement.ChildNodes.Cast<XmlElement>().ToList();
    bool Matches(string predicates, string path)
    {
        var nodes = new List<XmlNode>();
        StartupSelectors.Append(defs, predicates, path, nodes);
        return nodes.SequenceEqual(selectorDoc.SelectNodes("/Defs/D" + predicates + "/" + path).Cast<XmlNode>());
    }
    Check(Matches("", "a") && StartupSelectors.Count == 0, "direct children respect namespaces and document order");
    Check(Matches("[a]", "a[@n]") && Matches("", "a[1]") && Matches("", "*"), "predicate, position and wildcard selectors");
    defs[0].InnerXml = "<a n='7'/><a n='8'/>";
    Check(Matches("[a]", "a[@n]") && StartupSelectors.Count == 3, "compiled selectors read the live document");
    for (int i = 1; i < 540; i++) Matches("", $"a[{i}]");
    Check(StartupSelectors.Count == 512, "bounded selector cache");
    StartupSelectors.Clear();
    Check(StartupSelectors.Count == 0, "release selectors after patching");

    DevSwitches.NoDirectXPath = false;
    var direct = new XmlDocument();
    direct.LoadXml("<Defs><D Name='A' k='1'><defName>One</defName><l><li Class='X'><n>5</n></li><li>b</li><li>b</li><li Class='Y'><l><li>deep</li></l></li></l>" +
        "<t>x<!--c--><![CDATA[y]]>z</t><e/><or>1</or></D><D><defName>Two</defName><l/><t>xyz</t><t>q</t><a xmlns='x'>One</a><race><body>Human</body><race><body>In</body></race></race></D><D><t> <b>x</b>y</t><and>2</and></D></Defs>");
    var directDefs = direct.DocumentElement.ChildNodes.Cast<XmlElement>().ToList();
    foreach (var (predicates, path) in new[]
    {
        ("[defName='One']", "l/li"), ("[defName = \"One\" or defName=\"Two\"]", null), ("[@Name]", "l/li[@Class='X']/n"), ("[not(@Name)]", "t"), ("", "l/li[2]"),
        ("", "l/li[text()='b'][2]"), ("", "l//li"), ("", "l//li/n"), ("[l//li='deep']", "@k"), ("[t='xyz']", null), ("[t!='xyz']", null), ("[t/text()='z']", null), ("", "t/text()"),
        ("[contains(defName,'w')]", "race//body[text()='In']"), ("[starts-with(@Name,'A') and (or='1' or e)]", "or"), ("[and]", "and"), ("[l/li[@Class='X' and n='5']]", "l/li[not(@Class)]"),
        ("[contains(t,'xy')]", "t"), ("[a='One']", null), ("['One'=defName]", "*"), ("[*='x']", null), ("[t[.='q']]", "./t"), ("[true()][not(false())]", "race/race/body"), ("[l/li/n]", "l/li[n]/n"),
        ("[defName='One'][l]", "l/*[@Class][2]"), ("[contains(missing,'')]", null), ("[starts-with(e,'')]", "e"),
    })
    {
        var nodes = new List<XmlNode>();
        var before = StartupSelectors.Direct;
        StartupSelectors.Append(directDefs, predicates, path, nodes);
        Check(StartupSelectors.Direct == before + 1 && nodes.SequenceEqual(direct.SelectNodes("/Defs/D" + predicates + (path == null ? "" : "/" + path)).Cast<XmlNode>()),
              $"direct evaluation equals the XPath engine for D{predicates}/{path}");
    }
    foreach (var (predicates, path) in new[]
    {
        ("[1]", null), ("[n > 5]", null), ("[count(l)=1]", null), ("", "../D"), ("", "l//li[1]"), ("[x:y]", null), ("[l/li[last()]]", null), ("[a|b]", null), ("[(l)/li]", null),
        ("[defName=t]", null), ("[not(e)=true()]", null), ("", "l/"), ("[defName='One'", null), ("[a and]", null), ("[@*]", null), ("", "t/text()/a"), ("[n + 1]", null),
    })
    {
        Check(!StartupSelectors.IsDirect(predicates, path), $"leave D{predicates}/{path} to the XPath engine");
    }
    StartupSelectors.Clear();

    foreach (var size in new[] { 65536, 7, 4194305, 37 })
    {
        var bytes = new byte[size];
        new Random(size).NextBytes(bytes);
        Check(GiddyUpOffsets.LevelDigest(new Waylith.Graphics.Textures.TestTexture(bytes), size) ==
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), $"exact texture digest for {size} bytes");
    }
    var texture = new Waylith.Graphics.Textures.TestTexture(new byte[65536]);
    GiddyUpOffsets.LevelDigest(texture, 65536);
    var allocationStart = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 16; i++) GiddyUpOffsets.LevelDigest(texture, 65536);
    var allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
    Check(allocated < 65536, $"16 repeated hashes allocate less than one texture level ({allocated} bytes)");

    var output = new List<XmlNode>(4);
    StartupSelectors.Append(defs, "", "a", output);
    allocationStart = GC.GetAllocatedBytesForCurrentThread();
    for (int i = 0; i < 256; i++)
    {
        output.Clear();
        StartupSelectors.Append(defs, "", "a", output);
    }
    allocated = GC.GetAllocatedBytesForCurrentThread() - allocationStart;
    Check(output.Count == 3 && allocated < 1024, $"256 direct child scans reuse output storage ({allocated} bytes)");

    var menuHooks = new Harmony("menu");
    MainMenu.Install(menuHooks);
    var started = 0;
    MainMenu.GameStarting += () => started++;
    MainMenu.GameStart();
    Check(started == 1 && !MainMenu.Reached && menuHooks.Installed.Count == 3, "shared direct game start hooks notify before menu cleanup");
    foreach (var item in menuHooks.Installed.Concat(menuHooks.Installed)) MainMenu.UnpatchAfterStartup(item.target);
    LongEventHandler.Pending();
    Check(menuHooks.Removed.SequenceEqual(menuHooks.Installed.Select(i => i.target)), "unpatch once per target in registration order");

    // Process-local changes only. Exercise the same environment handoff as a game restart.
    var keys = new[] { "DOTNET_gcServer", "COMPlus_gcServer", "DOTNET_GCHeapCount", "COMPlus_GCHeapCount" };
    var previous = keys.ToDictionary(k => k, Environment.GetEnvironmentVariable);
    void Forget()
    {
        foreach (var k in keys) Environment.SetEnvironmentVariable(k, null);
        RestartVariables.Passed.Clear();
    }
    string After(string name)
    {
        var restart = new System.Diagnostics.ProcessStartInfo();
        RestartVariables.AddTo(restart);
        return restart.Environment.TryGetValue(name, out var value) ? value : null;
    }
    try
    {
        var list = System.IO.Path.GetTempFileName();
        bool Listed(string ids) { System.IO.File.WriteAllText(list, "<ModsConfigData><activeMods>" + ids + "</activeMods><knownExpansions><li>a.b</li></knownExpansions></ModsConfigData>"); return RestartVariables.Lists(list, "a.b"); }
        Check(Listed("<li>x</li><li>A.b</li>") && Listed("<li>a.b_steam</li>") && !Listed("<li>a.bc</li>") && !Listed("") && !Listed("<li>") && !RestartVariables.Lists(list + "x", "a.b"),
            "a restarted game without this mod gets none of its settings");
        System.IO.File.Delete(list);
        Forget();
        void Pass() => GcLatency.PassOnServerGc(false, 24L << 30, 18);
        GcLatency.PassOnServerGc(false, 12L << 30, 18);
        GcLatency.PassOnServerGc(false, 24L << 30, 2);
        GcLatency.PassOnServerGc(true, 24L << 30, 18);
        Check(keys.All(k => After(k) == null), "leave small systems and running server GC alone");
        Environment.SetEnvironmentVariable("DOTNET_gcServer", "0");
        Pass();
        Check(After("DOTNET_gcServer") == "0" && After("DOTNET_GCHeapCount") == null, "respect explicit workstation GC");
        Forget();
        Pass();
        Check(After("DOTNET_GCHeapCount") == "4", "24 GB machine limits automatic server heaps to four");
        Forget();
        Environment.SetEnvironmentVariable("COMPlus_GCHeapCount", "3");
        Pass();
        Check(After("DOTNET_GCHeapCount") == null, "preserve explicit COMPlus heap count");
        Forget();
        Environment.SetEnvironmentVariable("DOTNET_GCHeapCount", "2");
        Pass();
        Check(After("DOTNET_GCHeapCount") == "2", "preserve explicit DOTNET heap count");
        Forget();
        GcLatency.PassOnServerGc(false, 15L << 30, 4);
        Check(After("DOTNET_gcServer") == "1" &&
            After("DOTNET_GCHeapCount") == "2", "four cores use two heaps at the minimum memory threshold");
        Forget();
        GcLatency.PassOnServerGc(false, 32L << 30, 18);
        Check(After("DOTNET_GCHeapCount") == "8", "keep existing defaults at 32 GiB");
        Check(keys.All(k => Environment.GetEnvironmentVariable(k) == null), "programs the game opens do not get the settings of a restarted game");
        var next = new System.Diagnostics.ProcessStartInfo();
        RestartVariables.AddTo(next);
        Forget();
        foreach (var name in new[] { "DOTNET_gcServer", "DOTNET_GCHeapCount", "RLO_RESTART_VARIABLES" }) Environment.SetEnvironmentVariable(name, next.Environment[name]);
        RestartVariables.TakeOver();
        Check(After("DOTNET_GCHeapCount") == "8" && RestartVariables.Get("DOTNET_gcServer") == "1" && Environment.GetEnvironmentVariable("DOTNET_gcServer") == null
            && Environment.GetEnvironmentVariable("RLO_RESTART_VARIABLES") == null, "a restarted game keeps the settings for its own next restart and hides them from other programs");
        Forget();
        Environment.SetEnvironmentVariable("DOTNET_gcServer", "1");
        RestartVariables.Set("DOTNET_gcServer", "0");
        next = new System.Diagnostics.ProcessStartInfo();
        RestartVariables.AddTo(next);
        foreach (var name in new[] { "DOTNET_gcServer", "RLO_OWN_DOTNET_gcServer", "RLO_RESTART_VARIABLES" }) Environment.SetEnvironmentVariable(name, next.Environment[name]);
        RestartVariables.Passed.Clear();
        RestartVariables.TakeOver();
        Check(RestartVariables.Get("DOTNET_gcServer") == "0" && After("DOTNET_gcServer") == "0" && Environment.GetEnvironmentVariable("DOTNET_gcServer") == "1"
            && Environment.GetEnvironmentVariable("RLO_OWN_DOTNET_gcServer") == null && RestartVariables.Passed.Remove("DOTNET_gcServer") && After("DOTNET_gcServer") == "1",
            "a value the player set comes back once the setting for a restarted game is dropped");
        Forget();
    }
    finally
    {
        foreach (var kv in previous) Environment.SetEnvironmentVariable(kv.Key, kv.Value);
    }
    File.WriteAllText(input, "<Defs><ThingDef>12</ThingDef></Defs>");
    var stamp = File.GetLastWriteTimeUtc(input);
    var first = Key();
    File.WriteAllText(input, "<Defs><ThingDef>18</ThingDef></Defs>");
    File.SetLastWriteTimeUtc(input, stamp);
    Check(first != Key(), "same size and timestamp, different content");
    var assembly = Path.Combine(Directory.CreateDirectory(Path.Combine(root, "Assemblies")).FullName, "a.dll");
    File.WriteAllBytes(assembly, new byte[] { 1, 2, 3 });
    var beforeAssembly = Key();
    var assemblyTime = File.GetLastWriteTimeUtc(assembly);
    File.WriteAllBytes(assembly, new byte[] { 1, 2, 4 });
    File.SetLastWriteTimeUtc(assembly, assemblyTime);
    Check(beforeAssembly != Key(), "same-size assembly replacement detected");
    var original = Key();
    File.WriteAllText(config, "<SettingsBlock><ModSettings><measureStep>2</measureStep><lastMeasurement>1s</lastMeasurement></ModSettings></SettingsBlock>");
    Check(original == Key(), "measurement-only settings preserve warm cache");
    File.WriteAllText(config, "<SettingsBlock><ModSettings><fastXPath>false</fastXPath></ModSettings></SettingsBlock>");
    var key = Key();
    Check(original != key, "functional setting invalidates cache");
    foreach (var failAt in new[] { 1, 2, 4, 9 })
    {
        var broken = new Harmony("test") { FailAt = failAt };
        bool threw = false;
        try { PatchInstallation.Run(() => XmlCache.Install(broken)); }
        catch (InvalidOperationException) { threw = true; }
        Check(threw && broken.Installed.Count == 0, $"partial installation rolls back at hook {failAt}");
    }
    var shared = new Harmony("test");
    var target = typeof(LoadedModManager).GetMethod(nameof(LoadedModManager.ApplyPatches));
    var earlier = new HarmonyMethod(typeof(XmlCache), nameof(XmlCache.Stats));
    PatchInstallation.Run(() => shared.InstallPatch(target, prefix: earlier));
    shared.FailAt = 5;
    try { PatchInstallation.Run(() => XmlCache.Install(shared)); }
    catch (InvalidOperationException) {}
    Check(shared.Installed.Single() == (target, earlier.method), "rollback preserves previous feature on same target");
    var doc = new XmlDocument();
    doc.Load(input);
    var lookup = new Dictionary<XmlNode, LoadableXmlAsset> {
        [doc.DocumentElement.FirstChild] = new() { name = "a", fullFolderPath = root, mod = mod }
    };
    List<LoadableXmlAsset> assets = null;
    Key();
    Check(Field("cached") == null, "cold load does not wait on a cache reader");
    Check(XmlCache.LoadModXmlPrefix(ref assets), "cold start uses game");
    XmlCache.ApplyPatchesPostfix(doc, lookup, true);
    XmlCache.ParseAndProcessXmlPostfix();
    var valid = File.ReadAllText(meta);
    var xml = Path.Combine(dir, "defs.xml");
    var validXml = File.ReadAllBytes(xml);
    bool Reads(string contents, bool recompute = true)
    {
        if (recompute)
        {
            var body = contents.Split("checksum ")[0];
            contents = body + "checksum " + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(body))) + "\n";
        }
        File.WriteAllText(meta, contents);
        File.WriteAllBytes(xml, validXml);
        return typeof(XmlCache).GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { key, LoadedModManager.RunningModsListForReading }) != null;
    }
    Check(!Reads(valid.Replace("owners 0", "owners 1")), "invalid owner rejected before activation");
    Check(!Reads(valid.Replace("asset 0", "asset 2")), "invalid mod index rejected");
    Check(!Reads(valid.Split("patched ")[0]), "truncated metadata rejected");
    Check(!Reads(valid.Replace("owners 0", "owners -2")), "negative owner outside sentinel rejected");
    Check(!Reads(valid.Replace("count test", "count fake")), "unknown package rejected");
    Check(!Reads(valid.Replace("owners 0", "owners -1"), false), "damaged metadata rejected");
    Check(Reads(valid), "valid cache reads");
    File.WriteAllText(xml, doc.OuterXml.Replace("18", "19"));
    Key();
    Check(XmlCache.LoadModXmlPrefix(ref assets) && !File.Exists(meta), "same-count XML corruption falls back and removes cache");
    Check(Reads(valid), "restored valid fixture");
    Key();
    Check(!XmlCache.LoadModXmlPrefix(ref assets), "warm start serves cache");
    XmlDocument warm = null;
    lookup.Clear();
    Check(!XmlCache.CombinePrefix(lookup, ref warm) && warm.OuterXml == doc.OuterXml && lookup.Values.Single().mod == mod,
        "roundtrip preserves XML and owner");
    XmlCache.ParseAndProcessXmlPostfix();
    Check(Field("cached") == null && Field("hit") == null, "no retained cache task or document");
    DevSwitches.Verify = true;
    typeof(XmlCache).GetField("loadedOnce", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, false);
    Key();
    Check(XmlCache.LoadModXmlPrefix(ref assets), "verify mode runs the game loader");
    doc.DocumentElement.FirstChild.InnerText = "99";
    XmlCache.ApplyPatchesPostfix(doc, lookup, true);
    Check(!File.Exists(meta) && File.Exists(Path.Combine(dir, "defs.skip")), "verify detects same-count content change");
    DevSwitches.Verify = false;
    File.Delete(Path.Combine(dir, "defs.skip"));
    var dynamicMod = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("OtherMod"), AssemblyBuilderAccess.Run);
    var type = dynamicMod.DefineDynamicModule("Test").DefineType("ExternalPatch", TypeAttributes.Public, typeof(PatchOperation)).CreateType();
    typeof(XmlCache).GetField("loadedOnce", BindingFlags.Static | BindingFlags.NonPublic).SetValue(null, false);
    Key();
    XmlCache.LoadModXmlPrefix(ref assets);
    XmlCache.OperationApplyPrefix((PatchOperation)Activator.CreateInstance(type));
    XmlCache.ApplyPatchesPostfix(doc, lookup, true);
    XmlCache.ParseAndProcessXmlPostfix();
    Check(!File.Exists(meta), "unknown custom patch operations prevent cache creation");
    XmlDocumentEditors.Other = "other.mod";
    Key();
    Check(XmlCache.LoadModXmlPrefix(ref assets) && Field("cached") == null, "no cached document once another mod edits the document outside the patches");
    XmlDocumentEditors.Other = null;
    Harmony.Foreign = new Harmony("VR.MissileGirl.Gagarin");
    Key();
    Check(XmlCache.LoadModXmlPrefix(ref assets) && Field("cached") == null, "other cache owner left intact");
}
finally { Directory.Delete(root, true); }
return failures;

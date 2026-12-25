#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class XmlCache
    {
        public const string Feature = "XML cache";
        private const string Format = "rlo-xmlcache 2";
        private const string MissileGirlHarmonyId = "VR.MissileGirl.Gagarin";

        private static readonly FieldInfo AssetName = AccessTools.Field(typeof(LoadableXmlAsset), nameof(LoadableXmlAsset.name));
        private static readonly FieldInfo AssetFolder = AccessTools.Field(typeof(LoadableXmlAsset), nameof(LoadableXmlAsset.fullFolderPath));
        private static readonly FieldInfo AssetMod = AccessTools.Field(typeof(LoadableXmlAsset), nameof(LoadableXmlAsset.mod));

        private sealed class Input
        {
            public string PackageId;
            public string Name;
            public List<string> Folders;
        }

        private sealed class Cached
        {
            public XmlDocument Document;
            public List<LoadableXmlAsset> Assets;
            public int[] Owners;
            public Dictionary<string, int> Counts;
            public int Patched;
        }

        private static string Dir => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "xmlcache");
        private static string XmlPath => Path.Combine(Dir, "defs.xml");
        private static string MetaPath => Path.Combine(Dir, "defs.meta");
        private static string SkipPath => Path.Combine(Dir, "defs.skip");

        private static Task<string> fingerprint;
        private static Task<Cached> cached;
        private static bool armed;
        private static bool foreignOperation;
        private static string pendingDigest;
        private static bool active;
        private static bool hitServed;
        private static bool loadedOnce;
        private static volatile bool watchingLateOperations;
        private static readonly object lateOperationGate = new object();
        private static bool skipPatchCleanup;
        private static Cached hit;
        private static List<string> pendingAssets;
        private static int[] pendingOwners;
        private static string state = "not reached";
        private static int files;
        private static double fingerprintSeconds, readSeconds, waitSeconds, writeSeconds;
        private static long readBytes;
        private static Task<System.Collections.Concurrent.ConcurrentDictionary<ModContentPack, LoadableXmlAsset[]>> patchFiles;
        private static int patchFilesServed;
        [ThreadStatic] private static bool readingAhead;
        private static double patchSeconds;

        public static bool Used { get; private set; }

        public static void Install(Harmony harmony)
        {
            if (AssetName == null || AssetFolder == null || AssetMod == null)
            {
                VersionCheck.Skip(Feature, "the game's XML asset fields changed");
                return;
            }
            var mods = LoadedModManager.RunningModsListForReading;
            var inputs = mods.Select(m => new Input { PackageId = m.PackageId, Name = m.Name, Folders = m.foldersToLoadDescendingOrder.ToList() }).ToList();
            var settingFiles = SettingFiles();
            var ownSettings = "Mod_" + RLOMod.Running(RLOMod.PackageId)?.FolderName + "_RLOMod.xml";
            var version = RimWorld.VersionControl.CurrentVersionStringWithRev;
            // Do not arm the replacement or schedule work until every hook is installed.
            var load = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.LoadModXML));
            var combine = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.CombineIntoUnifiedXML));
            var patch = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches));
            var assets = AccessTools.Method(typeof(DirectXmlLoader), nameof(DirectXmlLoader.XmlAssetsInModFolder));
            var clear = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ClearCachedPatches));
            var parse = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ParseAndProcessXML));
            var reset = AccessTools.Method(typeof(ModsConfig), nameof(ModsConfig.Reset));
            var apply = AccessTools.Method(typeof(PatchOperation), nameof(PatchOperation.Apply));
            if (new[] { load, combine, patch, assets, clear, parse, reset, apply }.Any(m => m == null))
            {
                VersionCheck.Skip(Feature, "missing XML loading method");
                return;
            }

            harmony.InstallPatch(load,
                prefix: new HarmonyMethod(typeof(XmlCache), nameof(LoadModXmlPrefix)) { priority = Priority.Last });
            harmony.InstallPatch(combine,
                prefix: new HarmonyMethod(typeof(XmlCache), nameof(CombinePrefix)) { priority = Priority.Last });
            harmony.InstallPatch(patch,
                prefix: new HarmonyMethod(typeof(XmlCache), nameof(ApplyPatchesPrefix)) { priority = Priority.Last },
                postfix: new HarmonyMethod(typeof(XmlCache), nameof(ApplyPatchesPostfix)) { priority = Priority.First });
            harmony.InstallPatch(assets,
                prefix: new HarmonyMethod(typeof(XmlCache), nameof(PatchFilesPrefix)) { priority = Priority.Last });
            harmony.InstallPatch(clear,
                prefix: new HarmonyMethod(typeof(XmlCache), nameof(ClearCachedPatchesPrefix)) { priority = Priority.Last });
            harmony.InstallPatch(parse,
                postfix: new HarmonyMethod(typeof(XmlCache), nameof(ParseAndProcessXmlPostfix)) { priority = Priority.Last });
            harmony.InstallPatch(reset, prefix: new HarmonyMethod(typeof(XmlCache), nameof(TryDelete)));
            harmony.InstallPatch(apply, prefix: new HarmonyMethod(typeof(XmlCache), nameof(OperationApplyPrefix)));
            MainMenu.Then(() =>
            {
                watchingLateOperations = false;
                patchFiles = null;
                cached = null;
                hit = null;
            });
            MainMenu.UnpatchAfterStartup(apply);

            fingerprint = new Task<string>(() => Fingerprint(version, inputs, settingFiles, ownSettings));
            // On a first start, hashing can overlap the game's XML read and patching.
            if (File.Exists(MetaPath) && File.Exists(XmlPath))
            {
                cached = fingerprint.ContinueWith(t => t.Status == TaskStatus.RanToCompletion ? Read(t.Result, mods) : null, TaskContinuationOptions.ExecuteSynchronously);
                patchFiles = fingerprint.ContinueWith(t => t.Status == TaskStatus.RanToCompletion && t.Result == StoredFingerprint() ? ReadPatchFiles(mods) : null);
            }
            else
            {
                state = "miss, no cache yet";
                cached = null;
                patchFiles = null;
            }
            armed = true;
            RLOMod.StartAfterPatching(Feature, StartKey);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        private static List<KeyValuePair<string, byte[]>> SettingFiles()
        {
            var config = GenFilePaths.ConfigFolderPath;
            var result = new List<string>();
            if (!Directory.Exists(config))
            {
                return new List<KeyValuePair<string, byte[]>>();
            }
            result.AddRange(Directory.GetFiles(config, "Mod_*.xml"));
            var hugsLib = Path.Combine(config, "HugsLib", "ModSettings.xml");
            if (File.Exists(hugsLib))
            {
                result.Add(hugsLib);
            }
            result.Sort(StringComparer.Ordinal);
            return result.Select(file => new KeyValuePair<string, byte[]>(Path.GetFileName(file), File.ReadAllBytes(file))).ToList();
        }

        private static string Fingerprint(string version, List<Input> inputs, List<KeyValuePair<string, byte[]>> settingFiles, string ownSettings)
        {
            var watch = Stopwatch.StartNew();
            var perMod = new string[inputs.Count];
            var counts = new int[inputs.Count];
            Parallel.For(0, inputs.Count, i =>
            {
                var sb = new StringBuilder();
                sb.Append(inputs[i].PackageId).Append('\n');
                sb.Append("name ").Append(inputs[i].Name).Append('\n');
                foreach (var folder in inputs[i].Folders)
                {
                    sb.Append("folder ").Append(folder).Append('\n');
                    counts[i] += Stamp(sb, folder, "Defs/", "*.xml") + Stamp(sb, folder, "Patches/", "*.xml") + Stamp(sb, folder, "Assemblies/", "*.dll");
                }
                perMod[i] = sb.ToString();
            });
            using (var sha = SHA256.Create())
            {
                var all = new StringBuilder();
                all.Append(Format).Append('\n').Append(version).Append('\n');
                foreach (var mod in perMod)
                {
                    all.Append(mod);
                }
                foreach (var file in settingFiles)
                {
                    var bytes = file.Value;
                    if (file.Key == ownSettings)
                    {
                        var settings = new XmlDocument { XmlResolver = null };
                        settings.Load(new MemoryStream(bytes));
                        var options = settings.SelectSingleNode("/SettingsBlock/ModSettings");
                        if (options != null)
                        {
                            foreach (var name in new[] { "measureStep", "measureOffSeconds", "measureOffPatchSeconds", "measureOffCold", "measureOffPeakMb", "lastMeasurement", "startFile", "startFileAsked" })
                            {
                                if (options[name] != null) options.RemoveChild(options[name]);
                            }
                            foreach (var name in new[] { "modSupport", "modFixOff" })
                            {
                                if (options[name]?.HasChildNodes == false) options.RemoveChild(options[name]);
                            }
                            if (!options.HasChildNodes) continue;
                            bytes = Encoding.UTF8.GetBytes(options.InnerXml);
                        }
                    }
                    all.Append("setting ").Append(file.Key).Append(' ').Append(Convert.ToHexString(sha.ComputeHash(bytes))).Append('\n');
                }
                files = counts.Sum();
                var result = Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(all.ToString())));
                fingerprintSeconds = watch.Elapsed.TotalSeconds;
                return result;
            }
        }

        private static int Stamp(StringBuilder sb, string folder, string sub, string pattern)
        {
            var dir = new DirectoryInfo(Path.Combine(folder, sub));
            if (!dir.Exists)
            {
                return 0;
            }
            var found = dir.GetFiles(pattern, SearchOption.AllDirectories);
            Array.Sort(found, (a, b) => string.CompareOrdinal(a.FullName, b.FullName));
            foreach (var file in found)
            {
                using var stream = file.OpenRead();
                sb.Append(file.FullName, folder.Length, file.FullName.Length - folder.Length).Append(' ').Append(Convert.ToHexString(SHA256.HashData(stream))).Append('\n');
            }
            return found.Length;
        }

        private static string StoredFingerprint()
        {
            try
            {
                if (!File.Exists(MetaPath) || !File.Exists(XmlPath))
                {
                    return null;
                }
                using (var reader = new StreamReader(MetaPath))
                {
                    return reader.ReadLine() == Format ? reader.ReadLine()?.Substring("fingerprint ".Length) : null;
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static void StartKey()
        {
            var task = fingerprint;
            if (task == null || task.Status != TaskStatus.Created)
            {
                return;
            }
            try
            {
                task.Start();
            }
            catch (InvalidOperationException)
            {
            }
        }

        private static Cached Read(string current, List<ModContentPack> mods)
        {
            if (current == null || current != StoredFingerprint())
            {
                state = File.Exists(MetaPath) ? "miss, a mod, a file, a setting or the game changed" : "miss, no cache yet";
                return null;
            }
            try
            {
                var watch = Stopwatch.StartNew();
                var lines = File.ReadAllLines(MetaPath);
                if (lines.Length < 6 || lines[0] != Format || lines[1] != "fingerprint " + current)
                    throw new InvalidDataException("Invalid header");
                var body = string.Join("\n", lines, 0, lines.Length - 1) + "\n";
                if (lines.Last() != "checksum " + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))))
                    throw new InvalidDataException("Damaged index");
                string digest = null;
                var result = new Cached { Patched = -1, Assets = new List<LoadableXmlAsset>(), Counts = new Dictionary<string, int>() };
                foreach (var line in lines.Skip(2).Take(lines.Length - 3))
                {
                    var space = line.IndexOf(' ');
                    var kind = space < 0 ? line : line.Substring(0, space);
                    var rest = space < 0 ? "" : line.Substring(space + 1);
                    switch (kind)
                    {
                        case "asset":
                            var parts = rest.Split('\t');
                            var index = int.Parse(parts[0]);
                            if (index < -1 || index >= mods.Count || parts.Length != 3)
                                throw new InvalidDataException("Invalid asset");
                            result.Assets.Add(Asset(index == -1 ? null : mods[index], parts[1], parts[2]));
                            break;
                        case "owners":
                            result.Owners = rest.Length == 0 ? new int[0] : rest.Split(' ').Select(int.Parse).ToArray();
                            break;
                        case "count":
                            var tab = rest.LastIndexOf('\t');
                            result.Counts.Add(rest.Substring(0, tab), int.Parse(rest.Substring(tab + 1)));
                            break;
                        case "patched":
                            result.Patched = int.Parse(rest);
                            break;
                        case "xml":
                            digest = rest;
                            break;
                        default:
                            throw new InvalidDataException("Unknown index entry");
                    }
                }
                if (digest == null || result.Patched < 0 || result.Owners == null ||
                    result.Owners.Any(i => i < -1 || i >= result.Assets.Count) ||
                    result.Counts.Values.Any(count => count < 0) ||
                    !new HashSet<string>(mods.Select(m => m.PackageId)).SetEquals(result.Counts.Keys))
                    throw new InvalidDataException("Invalid ownership or def counts");
                var document = new XmlDocument();
                var settings = new XmlReaderSettings { IgnoreComments = false, IgnoreWhitespace = false, CheckCharacters = false, DtdProcessing = DtdProcessing.Prohibit };
                using var stream = new FileStream(XmlPath, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20, FileOptions.SequentialScan);
                using var hash = SHA256.Create();
                using (var checkedStream = new CryptoStream(stream, hash, CryptoStreamMode.Read))
                using (var reader = XmlReader.Create(checkedStream, settings))
                {
                    readBytes = stream.Length;
                    document.Load(reader);
                }
                if (Convert.ToHexString(hash.Hash) != digest || document.DocumentElement == null || document.DocumentElement.ChildNodes.Count != result.Owners.Length)
                {
                    throw new InvalidDataException("XML and index differ");
                }
                result.Document = document;
                readSeconds = watch.Elapsed.TotalSeconds;
                return result;
            }
            catch (Exception e)
            {
                TryDelete();
                state = $"miss, the cache could not be read ({e.GetType().Name}: {e.Message})";
                return null;
            }
        }

        private static System.Collections.Concurrent.ConcurrentDictionary<ModContentPack, LoadableXmlAsset[]> ReadPatchFiles(List<ModContentPack> mods)
        {
            var watch = Stopwatch.StartNew();
            var result = new System.Collections.Concurrent.ConcurrentDictionary<ModContentPack, LoadableXmlAsset[]>();
            Parallel.ForEach(mods, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, mod =>
            {
                readingAhead = true;
                try
                {
                    result[mod] = DirectXmlLoader.XmlAssetsInModFolder(mod, "Patches/");
                }
                finally
                {
                    readingAhead = false;
                }
            });
            patchSeconds = watch.Elapsed.TotalSeconds;
            return result;
        }

        public static bool PatchFilesPrefix(ModContentPack mod, string folderPath, List<string> foldersToLoadDebug, ref LoadableXmlAsset[] __result)
        {
            var reading = patchFiles;
            if (readingAhead || !skipPatchCleanup || folderPath != "Patches/" || foldersToLoadDebug != null || reading == null)
            {
                return true;
            }
            System.Collections.Concurrent.ConcurrentDictionary<ModContentPack, LoadableXmlAsset[]> ready;
            try
            {
                StartKey();
                ready = reading.Result;
            }
            catch (Exception)
            {
                return true;
            }
            if (ready == null || !ready.TryRemove(mod, out var assets))
            {
                return true;
            }
            patchFilesServed++;
            __result = assets;
            return false;
        }

        private static LoadableXmlAsset Asset(ModContentPack mod, string folder, string name)
        {
            var asset = (LoadableXmlAsset)RuntimeHelpers.GetUninitializedObject(typeof(LoadableXmlAsset));
            AssetName.SetValue(asset, name);
            AssetFolder.SetValue(asset, folder);
            AssetMod.SetValue(asset, mod);
            return asset;
        }

        public static bool LoadModXmlPrefix(ref List<LoadableXmlAsset> __result)
        {
            if (!armed)
            {
                active = false;
                hit = null;
                skipPatchCleanup = false;
                watchingLateOperations = false;
                return true;
            }
            armed = false;
            // Gagarin can install after our constructor. Never detach another owner's hooks.
            var load = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.LoadModXML));
            var other = Harmony.GetPatchInfo(load)?.Owners.Contains(MissileGirlHarmonyId) == true ? "Missile Girl" : XmlDocumentEditors.Owner();
            if (other != null)
            {
                state = $"{other} owns XML loading or changes the document";
                cached = null;
                patchFiles = null;
                loadedOnce = true;
                return true;
            }
            var watch = Stopwatch.StartNew();
            try
            {
                StartKey();
                hit = cached?.Result;
            }
            catch (Exception)
            {
                hit = null;
            }
            finally
            {
                // A completed Task retains its result, including the entire XML document.
                cached = null;
            }
            waitSeconds = watch.Elapsed.TotalSeconds;
            if (hit == null)
            {
                return true;
            }
            if (DevSwitches.Verify)
            {
                return true;
            }
            active = true;
            Used = true;
            skipPatchCleanup = true;
            __result = new List<LoadableXmlAsset>();
            return false;
        }

        public static bool CombinePrefix(Dictionary<XmlNode, LoadableXmlAsset> assetlookup, ref XmlDocument __result)
        {
            if (!active)
            {
                return true;
            }
            if (hitServed)
            {
                active = false;
                hit = null;
                return true;
            }
            hitServed = true;
            var i = 0;
            for (var child = hit.Document.DocumentElement.FirstChild; child != null; child = child.NextSibling, i++)
            {
                var owner = hit.Owners[i];
                if (owner >= 0)
                {
                    assetlookup[child] = hit.Assets[owner];
                }
            }
            __result = hit.Document;
            return false;
        }

        public static bool ApplyPatchesPrefix() => !active;

        public static void ApplyPatchesPostfix(XmlDocument xmlDoc, Dictionary<XmlNode, LoadableXmlAsset> assetlookup, bool __runOriginal)
        {
            if (fingerprint == null || loadedOnce)
            {
                pendingOwners = null;
                pendingAssets = null;
                return;
            }
            loadedOnce = true;
            if (active || armed || pendingOwners != null)
            {
                return;
            }
            if (!__runOriginal)
            {
                hit = null;
                state = "miss; not cached, another mod skipped the patching phase, so this XML was not patched on this start";
                return;
            }
            if (foreignOperation)
            {
                state = "custom patch operations can depend on external state";
                hit = null;
                TryDelete();
                return;
            }
            var watch = Stopwatch.StartNew();
            try
            {
                if (hit != null)
                {
                    bool same = hit.Document.OuterXml == xmlDoc.OuterXml;
                    var ordinal = 0;
                    for (var child = xmlDoc.DocumentElement.FirstChild; same && child != null; child = child.NextSibling)
                    {
                        assetlookup.TryGetValue(child, out var actual);
                        var owner = hit.Owners[ordinal++];
                        var expected = owner < 0 ? null : hit.Assets[owner];
                        same = actual?.mod == expected?.mod && actual?.name == expected?.name &&
                            actual?.fullFolderPath == expected?.fullFolderPath;
                    }
                    hit = null;
                    if (!same)
                    {
                        TryDelete();
                        File.WriteAllText(SkipPath, fingerprint.Result);
                        RLOLog.Warning("XML cache verification mismatch, using the game's XML");
                        return;
                    }
                    RLOLog.Detail("XML cache verification matched the game's XML");
                }
                if (fingerprint.IsFaulted || fingerprint.IsCanceled)
                {
                    state = "miss, input files could not be fingerprinted";
                    return;
                }
                if (File.Exists(SkipPath) && File.ReadAllText(SkipPath) == fingerprint.Result)
                {
                    state = "miss; not cached, on this mod list patch operations run after the patching phase and the cache cannot repeat them";
                    return;
                }
                Directory.CreateDirectory(Dir);
                File.Delete(MetaPath);
                var mods = LoadedModManager.RunningModsListForReading;
                var assetIndex = new Dictionary<LoadableXmlAsset, int>();
                var assets = new List<string>();
                var owners = new int[xmlDoc.DocumentElement.ChildNodes.Count];
                var i = -1;
                for (var child = xmlDoc.DocumentElement.FirstChild; child != null; child = child.NextSibling)
                {
                    owners[++i] = -1;
                    if (!assetlookup.TryGetValue(child, out var asset) || asset == null)
                    {
                        continue;
                    }
                    if (!assetIndex.TryGetValue(asset, out var index))
                    {
                        index = assets.Count;
                        assetIndex[asset] = index;
                        assets.Add($"asset {mods.IndexOf(asset.mod)}\t{asset.fullFolderPath}\t{asset.name}");
                    }
                    owners[i] = index;
                }
                var settings = new XmlWriterSettings { Indent = false, OmitXmlDeclaration = true, CheckCharacters = false, NewLineHandling = NewLineHandling.Entitize, Encoding = new UTF8Encoding(false) };
                var temp = XmlPath + ".tmp";
                using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 20))
                using (var hash = SHA256.Create())
                using (var checkedStream = new CryptoStream(stream, hash, CryptoStreamMode.Write))
                {
                    using (var writer = XmlWriter.Create(checkedStream, settings))
                        xmlDoc.Save(writer);
                    checkedStream.FlushFinalBlock();
                    pendingDigest = Convert.ToHexString(hash.Hash);
                }
                File.Move(temp, XmlPath, true);
                pendingAssets = assets;
                pendingOwners = owners;
                writeSeconds = watch.Elapsed.TotalSeconds;
                watchingLateOperations = true;
            }
            catch (Exception e)
            {
                state = $"miss, the cache could not be written ({e.GetType().Name}: {e.Message})";
                pendingOwners = null;
            }
        }

        public static void OperationApplyPrefix(PatchOperation __instance)
        {
            if (__instance.GetType().Assembly != typeof(PatchOperation).Assembly)
            {
                foreignOperation = true;
            }
            if (watchingLateOperations)
            {
                LateOperation(__instance);
            }
        }

        private static void LateOperation(PatchOperation operation)
        {
            lock (lateOperationGate)
            {
                if (!watchingLateOperations)
                {
                    return;
                }
                watchingLateOperations = false;
                pendingOwners = null;
                pendingAssets = null;
                TryDelete();
                state = $"miss; not cached, {operation.GetType().FullName} ran after the patching phase and the cache cannot repeat that";
                RLOLog.Detail(Feature + ": " + state);
                try
                {
                    File.WriteAllText(SkipPath, fingerprint.Result);
                }
                catch (Exception e)
                {
                    RLOLog.Warning($"{Feature}: could not record that this mod list is not cached, so the next start writes the cache again: {e.Message}");
                }
            }
        }

        public static bool ClearCachedPatchesPrefix()
        {
            if (!skipPatchCleanup)
            {
                return true;
            }
            skipPatchCleanup = false;
            foreach (var mod in LoadedModManager.RunningModsListForReading)
            {
                mod.ClearPatchesCache();
            }
            RLOLog.Message($"{Feature}: this start uses the patched XML of an earlier start. Errors about patches that failed or Defs files that are broken were only shown in that start.");
            return false;
        }

        private static Dictionary<string, int> Counts() => LoadedModManager.RunningModsListForReading
            .GroupBy(m => m.PackageId)
            .ToDictionary(g => g.Key, g => g.Sum(m => m.AllDefs.Count()));

        public static void ParseAndProcessXmlPostfix()
        {
            if (active)
            {
                active = false;
                var counts = Counts();
                var patched = LoadedModManager.PatchedDefsForReading.Count;
                var wrong = counts.Where(c => !hit.Counts.TryGetValue(c.Key, out var expected) || expected != c.Value).Select(c => c.Key).ToList();
                if (wrong.Count > 0 || counts.Count != hit.Counts.Count || patched != hit.Patched)
                {
                    state = $"hit, but the def counts differ ({string.Join(", ", wrong.Take(5))}{(patched != hit.Patched ? ", defs added by patches" : "")}); cache deleted, the next start loads normally";
                    RLOLog.Warning(Feature + ": " + state);
                    TryDelete();
                }
                else
                {
                    state = $"hit, {counts.Values.Sum() + patched} defs, counts per mod match";
                }
                hit = null;
                return;
            }
            if (pendingOwners == null)
            {
                return;
            }
            try
            {
                var sb = new StringBuilder();
                sb.Append(Format).Append('\n').Append("fingerprint ").Append(fingerprint.Result).Append('\n');
                foreach (var asset in pendingAssets)
                {
                    sb.Append(asset).Append('\n');
                }
                sb.Append("owners ").Append(string.Join(" ", pendingOwners)).Append('\n');
                foreach (var count in Counts())
                {
                    sb.Append("count ").Append(count.Key).Append('\t').Append(count.Value).Append('\n');
                }
                sb.Append("patched ").Append(LoadedModManager.PatchedDefsForReading.Count).Append('\n');
                sb.Append("xml ").Append(pendingDigest).Append('\n');
                var body = sb.ToString();
                var checksum = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
                File.WriteAllText(MetaPath + ".tmp", body + "checksum " + checksum + "\n");
                File.Move(MetaPath + ".tmp", MetaPath, true);
                state = state.StartsWith("miss") ? state + $"; new cache written in {writeSeconds:F2} s" : $"miss; new cache written in {writeSeconds:F2} s";
            }
            catch (Exception e)
            {
                state = $"miss, the cache could not be written ({e.GetType().Name}: {e.Message})";
                TryDelete();
            }
            pendingOwners = null;
            pendingAssets = null;
        }

        public static void TryDelete()
        {
            try
            {
                File.Delete(MetaPath);
                File.Delete(XmlPath);
            }
            catch (Exception)
            {
            }
        }

        public static string Stats() =>
            $"XML cache: {state}; key over {files:N0} files in {fingerprintSeconds:F2} s on a worker; cache read {readBytes >> 20} MB in {readSeconds:F2} s on a worker, LoadModXML waited {waitSeconds:F2} s for it; patch files of {patchFilesServed} mods read ahead on workers in {patchSeconds:F2} s";
    }
}
#endif

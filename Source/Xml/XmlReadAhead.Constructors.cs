#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class XmlReadAhead
    {
        private const string ProgressCounter = "ilyvion.LoadingProgress.LoadedModManager_LoadingDataTracker_Patches";

        private sealed class Combined
        {
            public readonly XmlDocument Document = new XmlDocument();
            public readonly Dictionary<XmlNode, LoadableXmlAsset> Lookup = new Dictionary<XmlNode, LoadableXmlAsset>();
            public readonly List<LoadableXmlAsset> Assets = new List<LoadableXmlAsset>();
            public readonly List<string> Errors = new List<string>();
            public int Changes;
        }

        private static ConcurrentDictionary<(ModContentPack mod, string folder), Lazy<(LoadableXmlAsset[] assets, string searched)>> early;
        private static Task<Combined> document;
        private static MethodBase combine;
        private static string combineState;
        private static int kept, readAgain;

        private static string EarlyMarker => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "early-xml.txt");

        private static void StartWithConstructors(Harmony harmony)
        {
            if (!ModClassProgress.Known || DevSwitches.NoXmlWithConstructors || !File.Exists(EarlyMarker))
            {
                return;
            }
            var mods = LoadedModManager.RunningModsListForReading.ToArray();
            var files = mods.Select(mod => folders.Select(folder => new Lazy<(LoadableXmlAsset[] assets, string searched)>(() =>
            {
                if (!Fingerprint.OnlyOurs(read) || !Fingerprint.OnlyOurs(construct))
                {
                    throw new InvalidOperationException("another mod patches the XML file loader");
                }
                var searched = Searched(mod, folder);
                return (Read(mod, folder), searched);
            })).ToArray()).ToArray();
            early = new ConcurrentDictionary<(ModContentPack mod, string folder), Lazy<(LoadableXmlAsset[] assets, string searched)>>(
                mods.SelectMany((mod, i) => folders.Select((folder, k) => KeyValuePair.Create((mod, folder), files[i][k]))));
            var next = -1;
            OnThreads(() =>
            {
                for (var i = Interlocked.Increment(ref next); i < mods.Length && early != null; i = Interlocked.Increment(ref next))
                {
                    ModClassProgress.WaitFor(i);
                    foreach (var file in files[i])
                    {
                        try
                        {
                            _ = file.Value;
                        }
                        catch (Exception)
                        {
                        }
                    }
                }
            });
            combine = AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.CombineIntoUnifiedXML));
            if (combine == null)
            {
                VersionCheck.Skip(Feature + ", combining", "a method it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature + ", combining", combine, CombinesAsExpected, "imports every child of every document into one document"))
            {
                return;
            }
            combineState = "left to the game";
            harmony.InstallPatch(combine, prefix: new HarmonyMethod(typeof(XmlReadAhead), nameof(ServeDocument)) { priority = Priority.Last });
            document = Task.Factory.StartNew(() => Combine(files.Select(f => f[0]).ToArray()), TaskCreationOptions.LongRunning);
        }

        private static bool CombinesAsExpected(List<CodeInstruction> code)
        {
            var called = VersionCheck.Called(code).ToList();
            return called.Count(m => m.DeclaringType == typeof(XmlDocument) && m.Name == nameof(XmlDocument.ImportNode)) == 1
                && called.Count(m => m.DeclaringType == typeof(XmlNode) && m.Name == nameof(XmlNode.AppendChild)) == 2
                && called.Count(m => m.DeclaringType == typeof(Log)) == 2;
        }

        private static string Searched(ModContentPack mod, string folder) =>
            string.Join("\n", mod.foldersToLoadDescendingOrder.Select(root => root + "|" + Contents(Path.Combine(root, folder))));

        internal static string Contents(string path)
        {
            var directory = new DirectoryInfo(path);
            return !directory.Exists ? "" : string.Join("|", directory.EnumerateFiles("*", SearchOption.AllDirectories)
                .Select(file => $"{file.FullName}*{file.Length}*{file.LastWriteTimeUtc.Ticks}").OrderBy(file => file, StringComparer.Ordinal));
        }

        private static LoadableXmlAsset[] Unchanged(ModContentPack mod, string folder)
        {
            if (early == null || !early.TryRemove((mod, folder), out var files))
            {
                return null;
            }
            var (assets, searched) = files.Value;
            if (searched != Searched(mod, folder))
            {
                Interlocked.Increment(ref readAgain);
                return null;
            }
            Interlocked.Increment(ref kept);
            return assets;
        }

        private static Combined Combine(Lazy<(LoadableXmlAsset[] assets, string searched)>[] defs)
        {
            var result = new Combined();
            XmlNodeChangedEventHandler changed = (_, _) => result.Changes++;
            var root = result.Document.CreateElement("Defs");
            result.Document.AppendChild(root);
            for (var i = 0; i < defs.Length; i++)
            {
                ModClassProgress.WaitFor(i);
                foreach (var asset in defs[i].Value.assets)
                {
                    result.Assets.Add(asset);
                    var source = asset.xmlDoc;
                    if (source != null)
                    {
                        source.NodeInserted += changed;
                        source.NodeRemoved += changed;
                        source.NodeChanged += changed;
                    }
                    if (source?.DocumentElement == null)
                    {
                        result.Errors.Add($"{asset.fullFolderPath + "/" + asset.name}: unknown parse failure");
                        continue;
                    }
                    if (source.DocumentElement.Name != "Defs")
                    {
                        result.Errors.Add($"{asset.fullFolderPath + "/" + asset.name}: root element named {source.DocumentElement.Name}; should be named Defs");
                    }
                    for (var child = source.DocumentElement.FirstChild; child != null; child = child.NextSibling)
                    {
                        var node = result.Document.ImportNode(child, true);
                        result.Lookup[node] = asset;
                        root.AppendChild(node);
                    }
                }
            }
            return result;
        }

        public static bool ServeDocument(List<LoadableXmlAsset> xmls, Dictionary<XmlNode, LoadableXmlAsset> assetlookup, ref XmlDocument __result, bool __runOriginal)
        {
            var task = document;
            document = null;
            if (task == null || !__runOriginal)
            {
                return true;
            }
            var rewrote = Harmony.GetPatchInfo(combine).Transpilers.FirstOrDefault(p => p.PatchMethod.DeclaringType?.FullName != ProgressCounter);
            if (rewrote != null)
            {
                combineState = $"left to the game, {rewrote.owner} rewrote that step";
                return true;
            }
            Combined ahead;
            try
            {
                ahead = task.Result;
            }
            catch (AggregateException e)
            {
                combineState = $"left to the game after {e.InnerException?.GetType().Name}: {e.InnerException?.Message}";
                return true;
            }
            if (ahead.Changes > 0 || assetlookup.Count > 0 || !ahead.Assets.SequenceEqual(xmls))
            {
                combineState = "left to the game, the XML files changed after they were combined";
                return true;
            }
            foreach (var error in ahead.Errors)
            {
                Log.Error(error);
            }
            assetlookup.EnsureCapacity(ahead.Lookup.Count);
            foreach (var pair in ahead.Lookup)
            {
                assetlookup.Add(pair.Key, pair.Value);
            }
            combineState = $"{ahead.Assets.Count:N0} files were already one document";
            __result = ahead.Document;
            return false;
        }

        private static void Remember(bool wanted)
        {
            if (!ModClassProgress.Known)
            {
                return;
            }
            var list = ModClassProgress.ModList();
            Task.Run(() =>
            {
                try
                {
                    if (!wanted)
                    {
                        File.Delete(EarlyMarker);
                    }
                    else if (!File.Exists(EarlyMarker) || File.ReadAllText(EarlyMarker) != list)
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(EarlyMarker));
                        File.WriteAllText(EarlyMarker, list);
                    }
                }
                catch (Exception e)
                {
                    RLOLog.Detail($"{Feature}: could not remember for the next start that it is useful ({e.Message})");
                }
            });
        }

        private static string ConstructorStats() => combineState == null ? "" : $"; {kept} of them read during the mod constructors, {readAgain} read again because they changed since; combining: {combineState}";
    }
}
#endif

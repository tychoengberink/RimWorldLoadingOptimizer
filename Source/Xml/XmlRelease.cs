using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class XmlRelease
    {
        private static readonly PropertyInfo HardcodedMapping = AccessTools.Property(typeof(TKeySystem), "ShouldUseHardcodedMapping");
        private static readonly AccessTools.FieldRef<HashSet<XmlNode>> TreatAsList = AccessTools.StaticFieldRefAccess<HashSet<XmlNode>>(AccessTools.Field(typeof(TKeySystem), "treatAsList"));

        public static int Skipped;
        public static bool ReleasedXmlExtensionsDocument;
        public static int Cleared;

        public static void Install(Harmony harmony)
        {
            if (HardcodedMapping == null || TreatAsList == null)
            {
                RLOLog.Warning("TKeySystem layout changed; def XML release skipped");
                return;
            }
            harmony.InstallPatch(AccessTools.Method(typeof(TKeySystem), nameof(TKeySystem.MarkTreatAsList)),
                prefix: new HarmonyMethod(typeof(XmlRelease), nameof(SkipWhenUnused)));
            harmony.InstallPatch(AccessTools.Method(typeof(TKeySystem), nameof(TKeySystem.BuildMappings)),
                postfix: new HarmonyMethod(typeof(XmlRelease), nameof(ReleaseAfterMappings)));
            installed = true;
#if RW17
            harmony.InstallPatch(AccessTools.Method(typeof(XmlContainer), nameof(XmlContainer.LoadDataFromXmlCustom)),
                postfix: new HarmonyMethod(typeof(XmlRelease), nameof(Remember)));
            harmony.InstallPatch(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ClearCachedPatches)),
                prefix: new HarmonyMethod(typeof(XmlRelease), nameof(KeepOwnCopies)));
            var bake = AccessTools.Method(typeof(GlobalTextureAtlasManager), nameof(GlobalTextureAtlasManager.BakeStaticAtlases));
            if (bake != null)
            {
                harmony.InstallPatch(bake, prefix: new HarmonyMethod(typeof(XmlRelease), nameof(ReleaseXmlExtensionsDocument)));
            }
#endif
        }

        private static bool installed;

        [StaticConstructorOnStartup]
        public static class AfterStaticConstructors
        {
            static AfterStaticConstructors()
            {
                if (installed)
                {
                    LongEventHandler.ExecuteWhenFinished(ReleaseXmlExtensionsDocument);
                }
            }
        }

        [Hook]
        private static void ReleaseXmlExtensionsDocument()
        {
#if RW17
            ReleaseSettingPatches();
#endif
            try
            {
                var manager = AccessTools.Field(AccessTools.TypeByName("XmlExtensions.PatchManager"), "XmlDocs")?.GetValue(null);
                var main = manager == null ? null : AccessTools.Property(manager.GetType(), "MainDocument");
                if (main == null || main.GetValue(manager) == null || SettingsReadDocument(manager.GetType().Assembly))
                {
                    return;
                }
                main.SetValue(manager, null);
                ForgetFoundNodes(manager.GetType().Assembly);
                ReleasedXmlExtensionsDocument = true;
            }
            catch (Exception e)
            {
                RLOLog.Warning($"could not release XML Extensions' document reference: {e.Message}");
            }
        }

#if RW17
        private static List<XmlContainer> containers = new List<XmlContainer>();

        public static void Remember(XmlContainer __instance) => containers?.Add(__instance);

        public static void KeepOwnCopies()
        {
            foreach (var container in containers ?? new List<XmlContainer>())
            {
                if (container.node is XmlElement node && node.OwnerDocument.DocumentElement?.Name == "Defs")
                {
                    container.node = NodeCopy.Of(node);
                }
            }
            containers = null;
        }

        private static void ReleaseSettingPatches()
        {
            try
            {
                var mod = AccessTools.TypeByName("CyanobotsGenes.CG_Mod");
                var worker = mod?.Assembly.GetType("CyanobotsGenes.PatchWorker");
                var document = worker == null ? null : AccessTools.Field(worker, "xml");
                var on = worker == null ? null : AccessTools.Field(worker, "patchOn");
                var off = worker == null ? null : AccessTools.Field(worker, "patchOff");
                if (document == null || on == null || off == null || !(AccessTools.Field(mod, "patchDict")?.GetValue(null) is IDictionary patches))
                {
                    return;
                }
                var workers = patches.Values.Cast<IEnumerable>().SelectMany(list => list.Cast<object>()).ToList();
                foreach (var shared in workers.GroupBy(one => (XmlDocument)document.GetValue(one)).ToList())
                {
                    var paths = new HashSet<string>();
                    if (shared.Key?.DocumentElement == null
                        || !shared.All(one => PatchPaths.Collect(on.GetValue(one), paths) && PatchPaths.Collect(off.GetValue(one), paths)))
                    {
                        continue;
                    }
                    var reduced = NodeCopy.Reduce(shared.Key, paths);
                    foreach (var one in shared)
                    {
                        document.SetValue(one, reduced);
                    }
                }
            }
            catch (Exception e)
            {
                RLOLog.Warning($"could not release the document held by Cyanobot's Genes: {e.Message}");
            }
        }
#endif

        private static void ForgetFoundNodes(Assembly xmlExtensions)
        {
            var pathed = xmlExtensions.GetType("XmlExtensions.PatchOperationExtendedPathed");
            var nodes = pathed == null ? null : AccessTools.Field(pathed, "nodes");
            var recorder = AccessTools.TypeByName("VisualXMLPatches.VisualXMLPatches");
            if (nodes == null || recorder == null || !(AccessTools.Field(recorder, "Patches")?.GetValue(null) is List<PatchOperation> patches))
            {
                return;
            }
            foreach (var patch in patches)
            {
                if (pathed.IsInstanceOfType(patch))
                {
                    nodes.SetValue(patch, null);
                }
            }
        }

        private static bool SettingsReadDocument(Assembly xmlExtensions)
        {
            var text = xmlExtensions.GetType("XmlExtensions.Setting.Text");
            var xpath = text == null ? null : AccessTools.Field(text, "xpath");
            var menuDef = xmlExtensions.GetType("XmlExtensions.SettingsMenuDef");
            if (xpath == null || menuDef == null)
            {
                return true;
            }
            var seen = new HashSet<object>(ReferenceComparer<object>.Instance);
            var pending = new Stack<object>(GenDefDatabase.GetAllDefsInDatabaseForDef(menuDef));
            while (pending.Count > 0)
            {
                var current = pending.Pop();
                if (current == null || current is string || !seen.Add(current))
                {
                    continue;
                }
                if (text.IsInstanceOfType(current) && xpath.GetValue(current) != null)
                {
                    return true;
                }
                if (current is IEnumerable items)
                {
                    foreach (var item in items)
                    {
                        pending.Push(item);
                    }
                    continue;
                }
                for (var type = current.GetType(); type != null && type.Assembly == xmlExtensions; type = type.BaseType)
                {
                    foreach (var field in AccessTools.GetDeclaredFields(type))
                    {
                        if (!field.IsStatic && !field.FieldType.IsValueType)
                        {
                            pending.Push(field.GetValue(current));
                        }
                    }
                }
            }
            return false;
        }

        private static bool? usesHardcodedMapping;

        private static bool UsesHardcodedMapping => usesHardcodedMapping ?? (usesHardcodedMapping = (bool)HardcodedMapping.GetValue(null)).Value;

        public static bool SkipWhenUnused()
        {
            if (!UsesHardcodedMapping)
            {
                return true;
            }
            Skipped++;
            return false;
        }

        public static void ReleaseAfterMappings()
        {
            if (!UsesHardcodedMapping)
            {
                return;
            }
            var set = TreatAsList();
            Cleared += set.Count;
            set.Clear();
            set.TrimExcess();
        }
    }
}

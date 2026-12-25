#if RW17
using System.Linq;
using System.Xml;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    internal static class XmlDocumentEditors
    {
        internal static string Owner()
        {
            var combine = Harmony.GetPatchInfo(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.CombineIntoUnifiedXML)));
            var parse = Harmony.GetPatchInfo(AccessTools.Method(typeof(TKeySystem), nameof(TKeySystem.Parse)));
            var patch = Harmony.GetPatchInfo(AccessTools.Method(typeof(LoadedModManager), nameof(LoadedModManager.ApplyPatches)));
            return new[] { combine?.Postfixes, parse?.Prefixes, parse?.Postfixes, patch?.Prefixes }
                .Where(hooks => hooks != null).SelectMany(hooks => hooks)
                .FirstOrDefault(hook => hook.owner != RLOMod.HarmonyId && hook.PatchMethod.GetParameters().Any(p => p.Name == "__args" || typeof(XmlNode).IsAssignableFrom(p.ParameterType.IsByRef ? p.ParameterType.GetElementType() : p.ParameterType)))
                ?.owner;
        }
    }
}
#endif

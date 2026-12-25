#if RW17
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class PatchPaths
    {
        private static readonly FieldInfo Path = AccessTools.Field(typeof(PatchOperationPathed), "xpath");
        private static readonly FieldInfo Steps = AccessTools.Field(typeof(PatchOperationSequence), "operations");
        private static readonly FieldInfo Match = AccessTools.Field(typeof(PatchOperationFindMod), "match");
        private static readonly FieldInfo NoMatch = AccessTools.Field(typeof(PatchOperationFindMod), "nomatch");

        private static readonly HashSet<System.Type> Pathed = new HashSet<System.Type>
        {
            typeof(PatchOperationAdd), typeof(PatchOperationReplace), typeof(PatchOperationRemove), typeof(PatchOperationInsert),
        };

        public static bool Collect(object operation, HashSet<string> paths)
        {
            if (operation == null)
            {
                return true;
            }
            var type = operation.GetType();
            if (Pathed.Contains(type))
            {
                paths.Add((string)Path.GetValue(operation) ?? "");
                return true;
            }
            if (type == typeof(PatchOperationSequence))
            {
                return Steps.GetValue(operation) is List<PatchOperation> steps && steps.All(step => Collect(step, paths));
            }
            return type == typeof(PatchOperationFindMod)
                && Collect(Match.GetValue(operation), paths)
                && Collect(NoMatch.GetValue(operation), paths);
        }
    }
}
#endif

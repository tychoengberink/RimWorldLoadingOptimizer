#if RW17
using System;
using System.Collections.Generic;
using Verse;

namespace RimWorldLoadingOptimizer
{
    internal static class HospitalityCandidates
    {
        internal static List<ThingDef> Select(List<ThingDef> all, HashSet<ThingDef> allowed, Type extension, bool callback)
        {
            // Callbacks can add later candidates. Dense filters are cheaper to leave alone.
            if (callback || allowed == null || allowed.Count > all.Count / 4) return all;
            var result = new List<ThingDef>(allowed.Count);
            if (allowed.Count == 0) return result;
            foreach (var def in allowed)
            {
                if (def == null || def.index >= all.Count || all[def.index] != def) return all;
                result.Add(def);
            }
            // Allows can redirect to an original bed even if the guest bed is absent
            // from allowedDefs. Keep the actual SetAllow calls and their original order.
            for (int i = 0; i < all.Count; i++)
            {
                var def = all[i];
                var extensions = def.modExtensions;
                if (extensions == null) continue;
                foreach (var item in extensions)
                {
                    if (!extension.IsInstanceOfType(item)) continue;
                    if (def.index != i) return all;
                    if (!allowed.Contains(def)) result.Add(def);
                    break;
                }
            }
            result.Sort((a, b) => a.index.CompareTo(b.index));
            return result;
        }
    }
}
#endif

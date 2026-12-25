#if RW17
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using RimWorld;
using Verse;

namespace RimWorldLoadingOptimizer
{
    internal static class FacilityScan
    {
        private const int Parts = 8;
        private static readonly ParallelOptions options = new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) };

        internal static List<ThingDef> Find(List<ThingDef> defs, ThingDef facility)
        {
            var count = defs.Count;
            var found = new List<ThingDef>[Parts];
            try
            {
                Parallel.For(0, Parts, options, part => found[part] = Find(defs, facility, count * part / Parts, count * (part + 1) / Parts));
            }
            catch (AggregateException)
            {
                return Find(defs, facility, 0, defs.Count);
            }
            var result = new List<ThingDef>();
            foreach (var part in found) result.AddRange(part);
            return result;
        }

        private static List<ThingDef> Find(List<ThingDef> defs, ThingDef facility, int from, int to)
        {
            var result = new List<ThingDef>();
            for (var i = from; i < to; i++)
            {
                foreach (var comp in defs[i].comps)
                {
                    if (comp is not CompProperties_AffectedByFacilities props) continue;
                    if (props.linkableFacilities != null && props.linkableFacilities.Contains(facility)) result.Add(defs[i]);
                    break;
                }
            }
            return result;
        }
    }
}
#endif

#if RW17
using System;
using System.Collections.Generic;

namespace RimWorldLoadingOptimizer
{
    public static partial class ModClassProgress
    {
        internal static int[] Needed(int mods, IEnumerable<int> ownerOfEachClass)
        {
            var result = new int[mods];
            var made = 0;
            foreach (var owner in ownerOfEachClass)
            {
                made++;
                if (owner >= 0)
                {
                    result[owner] = made;
                }
            }
            for (var i = 1; i < mods; i++)
            {
                result[i] = Math.Max(result[i], result[i - 1]);
            }
            return result;
        }
    }
}
#endif

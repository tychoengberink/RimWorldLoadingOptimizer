using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace RimWorldLoadingOptimizer
{
    // One synchronous feature install. Nested optional features have their own failure boundary.
    internal static class PatchInstallation
    {
#if RW17
        [ThreadStatic] private static List<(Harmony owner, MethodBase target, MethodInfo patch)> current;

        internal static void Run(Action install)
        {
            var parent = current;
            current = new List<(Harmony, MethodBase, MethodInfo)>();
            try
            {
                install();
            }
            catch
            {
                var failed = current;
                current = null;
                for (int i = failed.Count - 1; i >= 0; i--)
                {
                    var item = failed[i];
                    try
                    {
                        item.owner.Unpatch(item.target, item.patch);
                    }
                    catch (Exception e)
                    {
                        RLOLog.Error($"Could not roll back {item.patch} on {item.target}: {e}");
                    }
                }
                throw;
            }
            finally
            {
                current = parent;
            }
        }

#endif
        internal static void InstallPatch(this Harmony harmony, MethodBase original, HarmonyMethod prefix = null,
            HarmonyMethod postfix = null, HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
#if RW17
            if (original == null)
            {
                throw new MissingMethodException("Missing Harmony patch target");
            }
            // Harmony may publish patch information before rebuilding the replacement throws.
            void Track(HarmonyMethod patch)
            {
                if (patch == null) return;
                if (patch.method == null) throw new MissingMethodException("Missing Harmony patch method");
                current?.Add((harmony, original, patch.method));
            }
            Track(prefix);
            Track(postfix);
            Track(transpiler);
            Track(finalizer);
            InstallTiming.Patch(() => harmony.Patch(original, prefix, postfix, transpiler, finalizer));
#else
            harmony.Patch(original, prefix, postfix, transpiler, finalizer);
#endif
        }
    }
}

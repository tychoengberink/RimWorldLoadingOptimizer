using System;
using System.Collections.Generic;
using System.Reflection;
using WaylithClr;

namespace RimWorldLoadingOptimizer
{
    public static class BatchStage
    {
        public static Exception[] Rebuild(object transformer, MethodBase[] methods)
        {
            var handles = new RuntimeMethodHandle[methods.Length];
            var places = new Dictionary<RuntimeMethodHandle, int>(methods.Length);
            for (var i = 0; i < methods.Length; i++)
            {
                handles[i] = MethodBodyUpdater.GetDefinitionHandle(methods[i]);
                places[handles[i]] = i;
            }
            var result = new Exception[methods.Length];
            foreach (var failure in ((MethodBodyTransformer)transformer).Rebuild(handles))
            {
                result[places[failure.Method]] = failure.Exception;
            }
            return result;
        }

        public static void Prepare(MethodBase method) => MethodBodyUpdater.PrepareMethodBody(method);
    }
}

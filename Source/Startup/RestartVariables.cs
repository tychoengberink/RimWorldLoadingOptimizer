#if RW17
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;

namespace RimWorldLoadingOptimizer
{
    public static partial class RestartVariables
    {
        private const string Marker = "RLO_RESTART_VARIABLES";
        private const string Own = "RLO_OWN_";
        internal static readonly Dictionary<string, string> Passed = new Dictionary<string, string>();

        internal static string Get(string name) => Passed.TryGetValue(name, out var value) ? value : Environment.GetEnvironmentVariable(name);

        internal static void Set(string name, string value) => Passed[name] = value;

        internal static void TakeOver()
        {
            foreach (var name in (Environment.GetEnvironmentVariable(Marker) ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                if (Environment.GetEnvironmentVariable(name) is { } value)
                {
                    Passed[name] = value;
                }
                Environment.SetEnvironmentVariable(name, Environment.GetEnvironmentVariable(Own + name));
                Environment.SetEnvironmentVariable(Own + name, null);
            }
            Environment.SetEnvironmentVariable(Marker, null);
        }

        internal static bool Lists(string modsConfig, string packageId)
        {
            try
            {
                return XDocument.Load(modsConfig).Root.Elements("activeMods").Elements("li")
                    .Any(mod => mod.Value.Trim() is var id && (id.Equals(packageId, StringComparison.OrdinalIgnoreCase) || id.Equals(packageId + "_steam", StringComparison.OrdinalIgnoreCase)));
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static void AddTo(ProcessStartInfo restart)
        {
            if (Passed.Count == 0)
            {
                return;
            }
            foreach (var variable in Passed)
            {
                restart.Environment[variable.Key] = variable.Value;
                if (Environment.GetEnvironmentVariable(variable.Key) is { } own)
                {
                    restart.Environment[Own + variable.Key] = own;
                }
            }
            restart.Environment[Marker] = string.Join(';', Passed.Keys);
        }
    }
}
#endif

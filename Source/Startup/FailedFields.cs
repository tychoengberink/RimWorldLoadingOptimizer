#if RW17
using System.Collections.Concurrent;
using System.Linq;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class FailedFields
    {
        public const string Feature = "Notice when the game could not prepare some mods";
        private const string Sign = "the GC in use can't migrate instances";

        public static void Install()
        {
            LogMessage[] logged;
            lock (AccessTools.StaticFieldRefAccess<object>(typeof(Log), "logLock"))
            {
                logged = Log.Messages.Concat(AccessTools.StaticFieldRefAccess<ConcurrentQueue<LogMessage>>(typeof(Log), "offThreadMessages")).ToArray();
            }
            if (!logged.Any(message => message.type == LogMessageType.Error && message.text.Contains(Sign)))
            {
                if (RestartVariables.Passed.TryGetValue("DOTNET_gcServer", out var server) && server == "0")
                {
                    RestartVariables.Passed.Remove("DOTNET_gcServer");
                }
                return;
            }
            RestartVariables.Set("DOTNET_gcServer", "0");
            MainMenu.Then(() => Find.WindowStack.Add(new Dialog_MessageBox(
                "RimWorld could not prepare some of your mods in this start, so those mods will not work properly until you restart the game.\n\nThis is very rare and happens by chance. It does not mean that a mod is broken. Restart before you play or save.",
                "Restart now", GenCommandLine.Restart, "Later")));
        }
    }
}
#endif

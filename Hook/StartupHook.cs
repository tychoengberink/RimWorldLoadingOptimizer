using System;
using System.IO;
using System.Linq;
using System.Runtime;
using System.Threading;

internal static class StartupHook
{
    private const int LongestWaitMs = 60000;
    private const string Hooks = "DOTNET_STARTUP_HOOKS";

    public static void Initialize()
    {
        try
        {
            LeaveOtherPrograms();
            if (!File.Exists(Path.Combine(AppContext.BaseDirectory, "Assembly-CSharp.dll")))
            {
                return;
            }
            if (Environment.GetEnvironmentVariable("RLO_HOOK_JIT_PROFILE") != "0")
            {
                const string profile = "startup-0-0.jitprofile";
                var folder = Path.GetDirectoryName(typeof(StartupHook).Assembly.Location);
                ProfileOptimization.SetProfileRoot(folder);
                ProfileOptimization.StartProfile(RimWorldLoadingOptimizer.ProfileSeal.Open(Path.Combine(folder, profile)) ? profile : null);
            }
            new Thread(Run) { IsBackground = true, Name = "RLO startup hook" }.Start();
        }
        catch (Exception)
        {
        }
    }

    private static void LeaveOtherPrograms()
    {
        var own = typeof(StartupHook).Assembly.Location;
        var others = (Environment.GetEnvironmentVariable(Hooks) ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(hook => hook != own).ToArray();
        Environment.SetEnvironmentVariable(Hooks, others.Length == 0 ? null : string.Join(Path.PathSeparator, others));
    }

    private static void Run()
    {
        try
        {
            var deadline = Environment.TickCount64 + LongestWaitMs;
            while (!AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Assembly-CSharp"))
            {
                if (Environment.TickCount64 > deadline)
                {
                    return;
                }
                Thread.Sleep(20);
            }
            RimWorldLoadingOptimizer.EarlyListings.List(deadline);
        }
        catch (Exception)
        {
        }
    }
}

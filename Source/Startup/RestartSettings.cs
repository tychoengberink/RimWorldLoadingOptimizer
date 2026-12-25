#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class RestartSettings
    {
        private const string HookFile = "RimWorldLoadingOptimizer.StartupHook.dll";
        private const string Hooks = "DOTNET_STARTUP_HOOKS";
        private const string CountingDelay = "DOTNET_TC_CallCountingDelayMs";

        public static void Install(string modFolder, bool jitProfile)
        {
            var passed = new List<string>();
            if (RestartVariables.Get(CountingDelay) == null && Environment.GetEnvironmentVariable("DOTNET_TieredCompilation") != "0")
            {
                RestartVariables.Set(CountingDelay, "0");
                passed.Add("busy code is optimized right away instead of after loading");
            }
            var hook = CopyHook(Path.Combine(modFolder, "1.7", "StartupHook", HookFile), Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", HookFile));
            var hooks = hook == null ? null : WithHook(RestartVariables.Get(Hooks), hook, Path.PathSeparator);
            if (hooks != null && !DevSwitches.NoStartupHook)
            {
                RestartVariables.Set(Hooks, hooks);
                RestartVariables.Set("RLO_HOOK_JIT_PROFILE", jitProfile ? "1" : "0");
                passed.Add("the texture and sound folders of all mods are listed on several threads before the game asks for them");
            }
            if (passed.Count > 0)
            {
                RLOLog.Detail("if the game restarts itself, in the restarted game " + string.Join(", and ", passed));
            }
        }

        internal static void Forget()
        {
            RestartVariables.Passed.Remove(CountingDelay);
            RestartVariables.Passed.Remove("RLO_HOOK_JIT_PROFILE");
            if (RestartVariables.Passed.TryGetValue(Hooks, out var hooks))
            {
                var others = WithoutHook(hooks, Path.PathSeparator);
                if (others.Length == 0)
                {
                    RestartVariables.Passed.Remove(Hooks);
                }
                else
                {
                    RestartVariables.Set(Hooks, others);
                }
            }
        }

        internal static string WithoutHook(string hooks, char separator) =>
            string.Join(separator, hooks.Split(separator, StringSplitOptions.RemoveEmptyEntries).Where(hook => Path.GetFileName(hook) != HookFile));

        internal static void DropMissingHook()
        {
            if (!RestartVariables.Passed.TryGetValue(Hooks, out var hooks))
            {
                return;
            }
            try
            {
                foreach (var hook in hooks.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries).Where(hook => Path.GetFileName(hook) == HookFile))
                {
                    using (File.OpenRead(hook))
                    {
                    }
                }
            }
            catch (Exception e)
            {
                RLOLog.Detail($"startup hook: cannot be read any more ({e.Message}); the restarted game starts without it");
                RestartVariables.Passed.Remove(Hooks);
            }
        }

        private static string CopyHook(string from, string to)
        {
            try
            {
                if (!File.Exists(from))
                {
                    return null;
                }
                if (!File.Exists(to) || !File.ReadAllBytes(from).AsSpan().SequenceEqual(File.ReadAllBytes(to)))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to));
                    File.Copy(from, to + ".new", true);
                    File.Move(to + ".new", to, true);
                }
                return to;
            }
            catch (Exception e)
            {
                RLOLog.Detail($"startup hook: could not be copied to {to} ({e.Message}); a restarted game starts without it");
                return null;
            }
        }

        internal static string WithHook(string existing, string hook, char separator)
        {
            if (!Path.IsPathFullyQualified(hook) || hook.Contains(separator))
            {
                return null;
            }
            var hooks = (existing ?? "").Split(separator, StringSplitOptions.RemoveEmptyEntries);
            return hooks.Contains(hook) ? null : string.Join(separator, hooks.Append(hook));
        }
    }
}
#endif

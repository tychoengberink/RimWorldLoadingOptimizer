#if RW17
using System;
using System.IO;
using System.Reflection;
using System.Runtime;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static partial class StartFile
    {
        private const double PausesWorthAsking = 3;
        private static readonly string path = PathFor(AppContext.BaseDirectory, Assembly.GetEntryAssembly()?.GetName().Name);

        internal static bool InUse => AppContext.GetData(Profile) != null;

        private static int HeapCount => path == null || Environment.Version.Major != 10 || GameHasItsOwn(path) ? 0
            : GcLatency.ServerHeaps(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes, Environment.ProcessorCount);

        public static void Install(RLOSettings settings)
        {
            StartupPhaseFixes.Reports.Add(() => $"{Feature}: {(InUse ? "in use" : "not in use")}");
            var heaps = HeapCount;
            if (!settings.startFile && !settings.startFileAsked && path != null && File.Exists(path) && Ours(File.ReadAllText(path)))
            {
                RLOLog.Message($"{Feature}: switched on, the file next to the game is still there");
                settings.startFile = settings.startFileAsked = true;
                settings.Write();
            }
            if (settings.startFile && path != null && !File.Exists(path))
            {
                RLOLog.Message($"{Feature}: switched off, the file next to the game is gone");
                settings.startFile = settings.startFileAsked = false;
                settings.Write();
            }
            if (settings.startFile || settings.startFileAsked)
            {
                Save(settings);
            }
            else if (heaps > 0 && !settings.startFileAsked && !GCSettings.IsServerGC && !File.Exists(path) && RestartVariables.Get("DOTNET_gcServer") == null)
            {
                MainMenu.Then(() => Offer(settings));
            }
        }

        public static void Save(RLOSettings settings)
        {
            if (path == null)
            {
                return;
            }
            try
            {
                var heaps = HeapCount;
                var outcome = Apply(path, settings.startFile && settings.measureStep != Measurement.MeasureOff && heaps > 0 ? Content(heaps) : null);
                if (outcome != null)
                {
                    RLOLog.Message($"{Feature}: {outcome}");
                }
            }
            catch (Exception e)
            {
                RLOLog.Warning($"{Feature}: {path} could not be changed ({e.Message})");
                if (settings.startFile != File.Exists(path))
                {
                    var problem = settings.startFile
                        ? "RimWorld Loading Optimizer could not write this file, so RimWorld keeps starting with its own settings:"
                        : "RimWorld Loading Optimizer could not remove this file, so RimWorld keeps starting with the faster settings. Please delete it yourself:";
                    settings.startFile = false;
                    settings.startFileAsked = true;
                    void Tell() => Find.WindowStack.Add(new Dialog_MessageBox($"{problem}\n{path}\n\n{e.Message}"));
                    if (MainMenu.Reached)
                    {
                        Tell();
                    }
                    else
                    {
                        MainMenu.Then(Tell);
                    }
                }
            }
        }

        private static void Offer(RLOSettings settings)
        {
            var paused = GC.GetTotalPauseDuration().TotalSeconds;
            if (paused < PausesWorthAsking || settings.measureStep != Measurement.Idle)
            {
                return;
            }
            Find.WindowStack.Add(new Dialog_MessageBox(
                $"RimWorld can load your mods faster.\n\nIn this start everything stood still for {paused:F0} seconds in total, because the game cleans up memory in thousands of small steps. A better setting exists, but it has to be in place before the game starts, so a mod cannot switch it on by itself.\n\nRimWorld Loading Optimizer can put one small settings file next to the game. None of the game's own files are changed. It works from the next start on, for every start of RimWorld on this computer, also without this mod. The game uses more memory, about 1 to 2 GB with a very large mod list. Very rarely (once in about 270 starts on a Mac) the game cannot prepare some mods with this setting; you then get a message at the main menu and have to restart the game once.\n\nYou can switch it off again in the settings of RimWorld Loading Optimizer, or delete this file yourself:\n{path}",
                "Yes, load faster", () => Answer(settings, true), "No thanks", () => Answer(settings, false)));
        }

        private static void Answer(RLOSettings settings, bool yes)
        {
            settings.startFile = yes;
            settings.startFileAsked = true;
            LoadedModManager.GetMod<RLOMod>().WriteSettings();
        }
    }
}
#endif

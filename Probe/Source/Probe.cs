using System;
using System.Reflection;
using UnityEngine;
using Verse;

namespace MenuProbe
{
    [StaticConstructorOnStartup]
    public static class Start
    {
        static Start()
        {
            var host = new GameObject("MenuProbe");
            UnityEngine.Object.DontDestroyOnLoad(host);
            host.AddComponent<Watcher>();
            Timeline.Start();
            if (Environment.GetEnvironmentVariable("MENUPROBE_CYAN") == "1") CyanTest.Prepare();
            var text = Environment.GetEnvironmentVariable("MENUPROBE_TEXT");
            if (!string.IsNullOrEmpty(text)) LongEventHandler.ExecuteWhenFinished(() => TextTest.Write(text));
            if (Environment.GetEnvironmentVariable("MENUPROBE_SOAK") == "1") host.AddComponent<SoakTest>();
            if (Environment.GetEnvironmentVariable("MENUPROBE_MAP") == "1") { host.AddComponent<MapTest>(); TextureTest.Prepare(); }
        }
    }

    public class Watcher : MonoBehaviour
    {
        private Action menu;
        private PropertyInfo reached;
        private bool forcing;
        private bool restarted;
        private bool measured;
        private float since = -1;

        private void Update()
        {
            if (Current.ProgramState != ProgramState.Entry || LongEventHandler.AnyEventNowOrWaiting)
            {
                since = -1;
                return;
            }
            if (since < 0)
            {
                since = Time.realtimeSinceStartup;
                var type = GenTypes.GetTypeInAnyAssembly("RimWorldLoadingOptimizer.MainMenu");
                menu = type == null ? null : (Action)Delegate.CreateDelegate(typeof(Action), type.GetMethod("Prefix"));
                reached = type?.GetProperty("Reached");
            }
            if (Time.realtimeSinceStartup - since < 1f)
            {
                return;
            }
            if (menu != null && !forcing && !(bool)reached.GetValue(null))
            {
                forcing = true;
                Log.Message("[MenuProbe] the menu is not drawn, its work is started here");
            }
            if (forcing)
            {
                Event.current = new Event { type = EventType.Repaint };
                menu();
            }
            if (!measured && Environment.GetEnvironmentVariable("MENUPROBE_MEM") == "2" && Time.realtimeSinceStartup - since > 20f)
            {
                measured = true;
                Memory.Heap();
            }
            if (!measured && Environment.GetEnvironmentVariable("MENUPROBE_MEM") == "1" && Time.realtimeSinceStartup - since > 20f)
            {
                measured = true;
                Memory.Run();
            }
            if (!restarted && Time.realtimeSinceStartup - since > 8f)
            {
                restarted = true;
                foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables())
                {
                    var name = (string)v.Key;
                    if (name.StartsWith("DOTNET_") || name.StartsWith("RLO_"))
                    {
                        Log.Message("[MenuProbe] environment " + name + "=" + v.Value);
                    }
                }
                var again = Array.Exists(Environment.GetCommandLineArgs(), a => a.IndexOf("WaitForExitingPid", StringComparison.OrdinalIgnoreCase) >= 0);
                if (Environment.GetEnvironmentVariable("MENUPROBE_DEFS") is { } dump) DefDump.Run(dump);
                Log.Message("[MenuProbe] this is " + (again ? "a restarted game" : "a first start"));
                if (Environment.GetEnvironmentVariable("MENUPROBE_CYAN") == "1") CyanTest.Run();
                if (FailedFieldsTest.Wanted) FailedFieldsTest.Answer();
                foreach (System.Collections.DictionaryEntry v in Environment.GetEnvironmentVariables())
                    if (((string)v.Key).StartsWith("DOTNET_") || ((string)v.Key).StartsWith("RLO_")) Log.Message("[MenuProbe] env " + v.Key + "=" + v.Value);
                Log.Message("[MenuProbe] server GC " + System.Runtime.GCSettings.IsServerGC);
                if (!again && Environment.GetEnvironmentVariable("MENUPROBE_RESTART") == "1")
                {
                    if (Environment.GetEnvironmentVariable("MENUPROBE_DROP") == "1")
                    {
                        var file = System.IO.Path.Combine(GenFilePaths.ConfigFolderPath, "ModsConfig.xml");
                        System.IO.File.WriteAllText(file, System.IO.File.ReadAllText(file).Replace("<li>aruclya.rimworldloadingoptimizer</li>", ""));
                    }
                    GenCommandLine.Restart();
                }
            }
        }
    }
}

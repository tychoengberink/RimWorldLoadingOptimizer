using System;
using System.Linq;
using Verse;

namespace MenuProbe
{
    public class FailedFieldsTest : Mod
    {
        public static bool Wanted => Environment.GetEnvironmentVariable("MENUPROBE_FIELDS") == "1" && !Array.Exists(Environment.GetCommandLineArgs(), a => a.IndexOf("WaitForExitingPid", StringComparison.OrdinalIgnoreCase) >= 0);

        public FailedFieldsTest(ModContentPack content) : base(content)
        {
            if (Wanted) Log.Error("[Test] WaylithClr.FieldInjection: the GC in use can't migrate instances. This is a made-up error of the test mod.");
        }

        public static void Answer()
        {
            var dialogs = Find.WindowStack.Windows.OfType<Dialog_MessageBox>().ToList();
            foreach (var d in dialogs) Log.Message("[MenuProbe] dialog: " + d.text.ToString().Replace('\n', ' ') + " | " + d.buttonAText + " | " + d.buttonBText);
            var ours = dialogs.FirstOrDefault(d => d.text.ToString().Contains("could not prepare"));
            if (ours == null) Log.Error("[MenuProbe] the notice is missing");
            else ours.buttonAAction();
        }
    }
}

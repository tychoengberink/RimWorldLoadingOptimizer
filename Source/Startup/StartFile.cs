#if RW17
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace RimWorldLoadingOptimizer
{
    public static partial class StartFile
    {
        public const string Feature = "Fast runtime settings from the first second";
        internal const string Profile = "RimWorldLoadingOptimizer.StartFile";
        private const string Collector = "System.GC.Server", Heaps = "System.GC.HeapCount", CountingDelay = "System.Runtime.TieredCompilation.CallCountingDelayMs";
        private const string Seal = "  \"seal\": \"";

        internal static string PathFor(string folder, string app)
        {
            var settings = Path.Combine(folder, app + ".runtimeconfig");
            return File.Exists(settings + ".json") ? settings + ".dev.json" : null;
        }

        internal static bool GameHasItsOwn(string path)
        {
            var settings = File.ReadAllText(path.Replace(".dev.json", ".json"));
            return settings.Contains("System.GC.") || settings.Contains("System.Runtime.TieredCompilation");
        }

        internal static string Content(int heaps)
        {
            var body = $@"  ""note"": ""Written by RimWorld Loading Optimizer. RimWorld also starts without this file; delete it to go back to the game's own settings."",
  ""runtimeOptions"": {{
    ""configProperties"": {{
      ""{Collector}"": true,
      ""{Heaps}"": {heaps},
      ""{CountingDelay}"": 0,
      ""{Profile}"": ""1""
    }}
  }}
}}
";
            return "{\n" + Seal + SealOf(body) + "\",\n" + body;
        }

        internal static bool Ours(string content)
        {
            var from = "{\n" + Seal;
            if (!content.StartsWith(from))
            {
                return false;
            }
            var end = content.IndexOf('\n', from.Length);
            return end > 0 && content.Substring(from.Length, end - from.Length) == SealOf(content.Substring(end + 1)) + "\",";
        }

        private static string SealOf(string body) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)), 0, 8);

        internal static string Apply(string path, string content)
        {
            var present = File.Exists(path) ? File.ReadAllText(path) : null;
            if (present == content)
            {
                return null;
            }
            if (present != null && !Ours(present))
            {
                return content == null ? null : $"left alone, {path} was already there or was changed by hand";
            }
            if (content == null)
            {
                File.Delete(path);
                return $"removed {path}, the next start uses the game's own settings";
            }
            var draft = Path.Combine(Path.GetDirectoryName(path), Path.GetRandomFileName());
            File.WriteAllText(draft, content);
            File.Move(draft, path, true);
            return $"wrote {path}, used from the next start on";
        }
    }
}
#endif

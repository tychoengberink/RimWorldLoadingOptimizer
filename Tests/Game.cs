// Only the game and Harmony boundary is simulated. Cache I/O and worker tasks are real.
using System.Reflection;
namespace Verse
{
    public static class GenFilePaths
    {
        public static string SaveDataFolderPath = Directory.CreateTempSubdirectory().FullName;
        public static string ConfigFolderPath => Path.Combine(SaveDataFolderPath, "Config");
    }
    public class ModContentPack
    {
        public string PackageId = "test", Name = "test", FolderName = "RLO";
        public List<string> foldersToLoadDescendingOrder = new() { GenFilePaths.SaveDataFolderPath };
        public List<string> AllDefs = new() { "A" };
        public void ClearPatchesCache() {}
    }
    public class LoadableXmlAsset { public string name, fullFolderPath; public ModContentPack mod; }
    public class PatchOperation { public void Apply() {} }
    public static class ModsConfig { public static void Reset() {} }
    public static class DirectXmlLoader
    {
        public static LoadableXmlAsset[] XmlAssetsInModFolder(ModContentPack mod, string folder) => Array.Empty<LoadableXmlAsset>();
    }
    public static class LoadedModManager
    {
        public static List<ModContentPack> RunningModsListForReading = new() { new() };
        public static List<string> PatchedDefsForReading = new();
        public static void LoadModXML() {}
        public static void CombineIntoUnifiedXML() {}
        public static void ApplyPatches() {}
        public static void ClearCachedPatches() {}
        public static void ParseAndProcessXML() {}
    }
}
namespace RimWorld { public static class VersionControl { public const string CurrentVersionStringWithRev = "test"; } }
namespace RimWorldLoadingOptimizer
{
    static class Measurement { public static DateTime? ProcessStart => null; }
    static class GcFallback
    {
        public static bool Counting => false;
        public static (int, int) FullCollections() => (0, 0);
    }
    static class OriginalBody { public static System.Reflection.MethodBody Of(System.Reflection.MethodBase method) => method.GetMethodBody(); }
    static class DevSwitches { public static bool ExperimentalNeighbors = true, NoDirectXPath = true, NoStartupHook; public static bool Verify, Profile, KeepStartupPatches = false; }
    static class RLOMod
    {
        public const string PackageId = "test";
        public static Verse.ModContentPack Running(string id) => Verse.LoadedModManager.RunningModsListForReading.Single();
        public static void StartAfterPatching(string feature, Action start) => start();
    }
    sealed class HookAttribute : Attribute {}
    static class StartupPhaseFixes { public static List<Func<string>> Reports = new(); }
    static class VersionCheck { public static void Skip(string feature, string why) => throw new Exception(why); }
    static class RLOLog
    {
        public static void Message(string text) {}
        public static void Detail(string text) {}
        public static void Warning(string text) => Console.WriteLine(text);
        public static void Error(string text) => Console.WriteLine(text);
    }
}
namespace RimWorldLoadingOptimizer
{
    static class XmlDocumentEditors
    {
        public static string Other;
        public static string Owner() => Other;
    }
}
namespace HarmonyLib
{
    public static class AccessTools
    {
        public static FieldInfo Field(Type type, string name) => type.GetField(name);
        public static MethodInfo Method(Type type, string name) => type.GetMethod(name);
        public static ConstructorInfo Constructor(Type type, Type[] args) => type?.GetConstructor(args);
        public static Type[] GetTypesFromAssembly(Assembly assembly) => assembly.GetTypes();
        public static MethodInfo Method(Type type, string name, Type[] args) => type.GetMethod(name, args);
        public static Type TypeByName(string name) => null;
    }
    public static class Priority { public const int Last = 0, First = 800, Low = 200, High = 600; }
    public class HarmonyMethod(Type type, string name)
    {
        public MethodInfo method = type.GetMethod(name);
        public int priority;
    }
    public enum HarmonyPatchType { All }
    public class Harmony(string id)
    {
        public string Id => id;
        public int FailAt;
        public List<MethodBase> Removed = new();
        public void Unpatch(MethodBase target, HarmonyPatchType kind, string owner)
        {
            if (owner != Id) throw new Exception("foreign removal");
            Removed.Add(target);
        }
        public List<(MethodBase target, MethodInfo patch)> Installed = new();
        public static Harmony Foreign;
        public static Harmony GetPatchInfo(MethodBase target) => Foreign;
        public string[] Owners => new[] { Id };
        public MethodInfo Patch(MethodBase original, HarmonyMethod prefix = null, HarmonyMethod postfix = null,
            HarmonyMethod transpiler = null, HarmonyMethod finalizer = null)
        {
            foreach (var patch in new[] { prefix, postfix, transpiler, finalizer })
                if (patch != null) Installed.Add((original, patch.method));
            if (Installed.Count == FailAt) throw new InvalidOperationException("injected patch failure");
            return null;
        }
        public void Unpatch(MethodBase target, MethodInfo patch) => Installed.Remove((target, patch));
        public void UnpatchAll(string owner) => throw new Exception("unscoped removal");
    }
}

namespace Verse
{
    static class GlobalTextureAtlasManager { public static void BakeStaticAtlases() {} }
    static class MainMenuDrawer { public static void MainMenuOnGUI() {} }
    static class Game { public static void InitNewGame() {} }
    static class SavedGameLoaderNow { public static void LoadGameFromSaveFileNow() {} }
    static class LongEventHandler
    {
        public static Action Pending;
        public static void ExecuteWhenFinished(Action action) => Pending = action;
    }
}
namespace Waylith.Graphics.Textures
{
    public interface ITextureCacheSource : IDisposable { void ReadLevel(int index, Span<byte> data); }
    class TestTexture(byte[] bytes) : ITextureCacheSource
    {
        public void Dispose() {}
        public void ReadLevel(int index, Span<byte> data)
        {
            if (index != 0 || data.Length != bytes.Length) throw new ArgumentException();
            bytes.CopyTo(data);
        }
    }
}

namespace Verse
{
    static class GenTypes { public static Type[] AllSubclasses(Type type) => Array.Empty<Type>(); }
}
namespace HarmonyLib
{
    public class CodeInstruction
    {
        public object labels, blocks;
        public CodeInstruction(System.Reflection.Emit.OpCode opcode, object operand) => throw new NotSupportedException();
        public bool Calls(MethodInfo m) => throw new NotSupportedException();
        public CodeInstruction WithLabels(object value) => this;
        public CodeInstruction WithBlocks(object value) => this;
    }
}
namespace RimWorldLoadingOptimizer
{
    static class AssemblySafety { public static bool CanScan(Assembly a) => false; }
    static class IlScan { public static bool CallsAny(MethodInfo m, params MethodInfo[] calls) => false; }
    public class MismatchLog(string feature)
    {
        public int Count => 0;
        public void Report(string query) => throw new Exception(feature + " mismatch " + query);
    }
}
namespace UnityEngine
{
    public enum EventType { Repaint }
    public class Event { public static Event current = new(); public EventType type; }
}

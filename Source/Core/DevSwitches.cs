using System;
using System.Globalization;
using System.Linq;

namespace RimWorldLoadingOptimizer
{
    public static class DevSwitches
    {
        public static readonly bool AllOff = On("RLO_ALL_OFF");
        public static readonly bool Verify = On("RLO_VERIFY");
        public static readonly bool SelfCheck = On("RLO_SELF_CHECK");
        public static readonly bool IgnoreFingerprints = On("RLO_IGNORE_FINGERPRINTS");
        public static readonly bool Profile = On("RLO_PROFILE");
        public static readonly bool HeapStats = On("RLO_HEAP_STATS");
        public static readonly bool ObjectStats = On("RLO_OBJECT_STATS");
        public static readonly bool StringStats = On("RLO_STRING_STATS");
        public static readonly bool XmlStats = On("RLO_XML_STATS");
        public static readonly bool NoAtlasCache = On("RLO_NO_ATLAS_CACHE");
        public static readonly bool NoAtlasFlush = On("RLO_NO_ATLAS_FLUSH");
        public static readonly bool NoAtlasPacking = On("RLO_NO_ATLAS_PACKING");
        public static readonly bool NoMeshPool = On("RLO_NO_MESH_POOL");
        public static readonly bool NoBoost = On("RLO_NO_BOOST");
        public static readonly bool NoPrefetch = On("RLO_NO_PREFETCH");
        public static readonly bool KeepStartupPatches = On("RLO_KEEP_STARTUP_PATCHES");
        public static readonly long LazyIdleMs = long.TryParse(Environment.GetEnvironmentVariable("RLO_LAZY_IDLE_MS"), out var ms) && ms >= 0 ? ms : 6;
        public static readonly bool GraphicsProfile = On("RLO_GRAPHICS_PROFILE");
        public static readonly bool ThreadTimeline = On("RLO_THREAD_TIMELINE");
#if RW17
        public static readonly bool HospitalityFilters = On("RLO_HOSPITALITY_FILTERS");
        public static readonly bool NoDirectXPath = On("RLO_NO_DIRECT_XPATH");
        public static readonly bool NoResearchNeighbors = On("RLO_NO_RESEARCH_NEIGHBORS");
        public static readonly bool NoAssemblySeed = On("RLO_NO_ASSEMBLY_SEED");
        public static readonly bool NoHarmonyBatch = On("RLO_NO_HARMONY_BATCH");
        public static readonly bool NoCompileBehind = On("RLO_NO_COMPILE_BEHIND");
        public static readonly bool NoDefBuckets = On("RLO_NO_DEF_BUCKETS");
        public static readonly bool NoXmlReadAhead = On("RLO_NO_XML_READ_AHEAD");
        public static readonly bool NoEventDrain = On("RLO_NO_EVENT_DRAIN");
        public static readonly bool NoAtlasesAtMenu = On("RLO_NO_ATLASES_AT_MENU");
        public static readonly bool NoMemoryRelease = On("RLO_NO_MEMORY_RELEASE");
        public static readonly bool NoBundlePixels = On("RLO_NO_BUNDLE_PIXELS");
        public static readonly bool NoTextureConversion = On("RLO_NO_TEXTURE_CONVERSION");
        public static readonly bool NoContentPaths = On("RLO_NO_CONTENT_PATHS");
        public static readonly bool NoPatchJournal = On("RLO_NO_PATCH_JOURNAL");
        public static readonly bool NoContentWithConstructors = On("RLO_NO_CONTENT_WITH_CONSTRUCTORS");
        public static readonly bool RepeatContent = On("RLO_REPEAT_CONTENT");
        public static readonly bool NoCodeTiering = On("RLO_NO_CODE_TIERING");
        public static readonly bool NoRestartSettings = On("RLO_NO_RESTART_SETTINGS");
        public static readonly bool NoStartupHook = On("RLO_NO_STARTUP_HOOK");
        public static readonly bool NoXmlWithConstructors = On("RLO_NO_XML_WITH_CONSTRUCTORS");
        public static readonly bool ExperimentalNeighbors = On("RLO_EXPERIMENTAL_NEIGHBORS");
#endif
        public static readonly bool FilterDigest = On("RLO_FILTER_DIGEST");
        public static readonly bool NoFilterLoops = On("RLO_NO_FILTER_LOOPS");
        public static readonly bool ConstructorTiming = On("RLO_CONSTRUCTOR_TIMING");
        public static readonly bool LateModSupportVerify = On("RLO_LATE_SUPPORT_VERIFY");
        public static readonly string[] LateModSupportOff = List("RLO_LATE_SUPPORT_OFF").Select(s => s.ToLowerInvariant()).ToArray();
        public static readonly string[] ModConstructorSpeedupsOff = List("RLO_CONSTRUCTOR_FIXES_OFF");
        public static readonly float StartupFrameSeconds =
            float.TryParse(Environment.GetEnvironmentVariable("RLO_STARTUP_FRAME"), NumberStyles.Float, CultureInfo.InvariantCulture, out var f) && f > 0.1f ? f : 0.25f;

        private static bool On(string name) => Environment.GetEnvironmentVariable(name) == "1";

        private static string[] List(string name) => (Environment.GetEnvironmentVariable(name) ?? "").Split(',').Select(s => s.Trim()).ToArray();
    }
}

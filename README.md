![RimWorld Loading Optimizer](About/Preview.png)

# RimWorld Loading Optimizer

Load-time and memory optimizer for RimWorld with very large mod lists. It patches the base game and other mods' code paths; it does not change any def content.

The startup table uses the Progression packs 1–3 mod list ([1/3](https://steamcommunity.com/sharedfiles/filedetails/?id=3521297585), [2/3](https://steamcommunity.com/sharedfiles/filedetails/?id=3521319712), [3/3](https://steamcommunity.com/sharedfiles/filedetails/?id=3637541646)) with RimWorld Loading Optimizer 5.5.0 and the options listed below.

That table was measured with Harmony 3.0.1. Harmony 3.0.2 and newer install patches through the game's own method-body replacement, which takes longer on large mod lists; the numbers below have not been measured again with it.

The 5.3 verification runs on RimWorld 1.7 reported zero mismatches for the checks enabled then. The benchmark below used a different release. See [BENCHMARK.md](BENCHMARK.md) for reproduction and regression checks.

## Benchmarks

Version 6.0.0 reaches the main menu in 33 s with 1,579 mods on RimWorld 1.7, where 5.5.0 needs 91 s and every speedup off 202 s (Mac, Apple M5 Pro; with the extra support for fifteen other mods switched on in Mod Settings; it is off by default). See [the start file](#faster-from-the-first-second-the-start-file-17-large-mod-lists) for that table. On a Windows PC (Ryzen 7 5800X3D, 32 GB) with 1,580 mods it takes 76 s, against 329 s with every speedup off. The tables below are from 5.5.0.

"Off" = 5.5.0 with every speedup switched off (`RLO_ALL_OFF=1`); the mod stays loaded for the measurement and the log reports. "On" = 5.5.0 with its support for seven other mods (Vehicle Framework, Missile Girl, Giddy-Up 2, Worksites Expanded, TD Find Lib, Cherry Picker, Alien Worlds Framework) and the startup report switched on, and everything else at its default. Warm = Missile Girl's XML cache was used (a normal start); cold = it was not (first start after a mod or mod-list change). Loading Progress, Missile Girl and Performance Optimizer were active in every start.

### RimWorld 1.7

Mac: Apple M5 Pro, 24 GB unified memory, macOS.

| Start | Off | On | Change | Peak memory (off → on) |
|---|---|---|---|---|
| cold | 4:07 | **1:29** | −64% | 18.8 → 16.2 GB |
| warm | 2:57 | **1:13** | −59% | 17.3 → 15.0 GB |

Windows PC: AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080, Windows 11.

| Start | Off | On | Change | Peak memory (off → on) |
|---|---|---|---|---|
| cold | 5:38 | **2:45** | −51% | 18.2 → 18.3 GB |
| warm | 5:04 | **2:30** | −51% | 17.8 → 18.2 GB |

RimWorld 1.7.5014 (unstable branch), 1,553 mods (listed in [MODLIST.md](MODLIST.md)), measured on 20 November 2026 with one start each. The error log shows the same errors with RimWorld Loading Optimizer on and off.

Times are to the main menu; the times in seconds are in [BENCHMARK.md](BENCHMARK.md).

## XML cache safety on 1.7

RLO hashes Defs, Patches and Assemblies by content, checks the saved XML and its ownership index, and falls back to normal loading on corruption. A change to the format requires one cold start. Measurement history and measurement steps are excluded from the key. A custom PatchOperation from another assembly prevents cache creation because it may read external state. Missile Girl and WOWGAG retain control of their own caches. Other mods that modify XML directly using external state should be tested with `RLO_VERIFY=1` or with RLO's def XML cache disabled.

## Measure it on your own PC

Options → Mod Settings → RimWorld Loading Optimizer → **Start** next to "Measure how much RimWorld Loading Optimizer saves on your PC". The next start runs with every RimWorld Loading Optimizer feature switched off and records the time to the main menu; RimWorld then asks you to restart once more, runs with RimWorld Loading Optimizer on, and shows both times and the difference. Every start is also appended to `RimWorldLoadingOptimizer/measurements.csv` (and shown as a web page in `measurements.html`, with a button in Mod Settings) in the RimWorld save data folder (Windows: `%USERPROFILE%\AppData\LocalLow\Ludeon Studios\RimWorld by Ludeon Studios`, Mac: `~/Library/Application Support/RimWorld`) with time, XML patching time, warm or cold, peak memory (where the OS reports it), mod count and version.

- Do not change mods or settings between the two starts. If one start was cold (XML patching ran, for example after a mod update) and the other warm, the result window says the comparison is not fair.
- The first start after installing or updating RimWorld Loading Optimizer (or any mod) also builds the atlas cache, so it is slower than later starts. Run the measurement twice and use the second result.
- "Off" means RimWorld Loading Optimizer's features are switched off; the mod itself is still loaded.
- A measurement start has to end at the main menu. If it goes straight into a game (quick test, a mod that loads a save), the measurement is cancelled; start it again in Mod Settings.

## Load order

Put RimWorld Loading Optimizer directly after Harmony (its About.xml asks to load before Core, Faster Game Loading and Loading Progress). It still works further down, but the Harmony, type-name and patching speedups then miss every mod loaded before it.

## Faster from the first second: the start file (1.7, large mod lists)

RimWorld 1.7 starts with a memory setting for small programs: while a large mod list loads, everything stops thousands of times to clean up memory. The .NET runtime inside the game has a better setting, but it has to be in place before the game starts, so a mod cannot switch it on for the start it runs in.

RimWorld Loading Optimizer can put one small file next to the game: `RimWorld.runtimeconfig.dev.json`, beside the game's own `RimWorld.runtimeconfig.json` (Mac: inside `RimWorld.app/Contents/MacOS`). The runtime reads it at every start. It asks for the server garbage collector with four heaps (eight when the system reports 32 GB of memory or more; most PCs with 32 GB report slightly less and get four) and for busy code to be optimized right away.

- **It is off until you say yes.** After a start with at least 3 seconds of memory pauses the main menu asks once. The switch is "Fast runtime settings from the first second" in Mod Settings.
- **None of the game's own files change.** RimWorld also starts without the file. A file with that name that RimWorld Loading Optimizer did not write, or that you changed by hand, is left alone.
- **It counts for every start on this computer**, also without this mod. Switch it off in Mod Settings before you remove the mod, or delete the file yourself.
- **It uses more memory**, up to about 1.7 GB at the main menu with 1,579 mods. It is only offered with at least 15 GB of memory and four processor cores.
- **Steam launch options win.** A `DOTNET_...` launch option overrules the same setting in the file. You can remove the launch options that this README advised before (`DOTNET_GCgen0size`, `DOTNET_gcServer`, `DOTNET_GCHeapCount`).
- **Tested on a Mac with Apple silicon and on one Windows 11 PC.** The file is a standard part of .NET, so Linux should read it as well, but that has not been tested.

| Mac, Apple M5 Pro, 24 GB, RimWorld 1.7.5041, 1,579 mods, one start each | Main menu | Memory at the main menu | Highest |
|---|---|---|---|
| Every speedup off | 202.2 s | 14.2 GB | 17.1 GB |
| RimWorld Loading Optimizer 5.5.0 | 90.8 s | 15.3 GB | 15.3 GB |
| 6.0.0, without the file | 45.0 s | 5.6 GB | 8.5 GB |
| 6.0.0, with the file | 33.0 s | 7.3 GB | 9.9 GB |

The very first start, before the game has converted any texture for its own cache, on the same Mac with the file in place:

| Mods | Every speedup off | 5.5.0 | 6.0.0 |
|---|---|---|---|
| 1,579 | 401.8 s | 303.3 s | 134.9 s |
| 321 | 76.4 s | 65.6 s | 24.3 s |

Without the file, RimWorld Loading Optimizer still passes the same settings on when the game restarts itself, for example after a mod list change. It never triggers a restart.

**Known risk on macOS.** In 1 of about 270 starts with this setting, the game could not prepare the mods that add fields to the game's own classes ("the GC in use can't migrate instances" in the log). Those mods do not work properly in that start. It was not seen in about 130 starts with the game's own setting. RimWorld Loading Optimizer recognizes it and asks at the main menu to restart; that restart uses the game's own memory setting, so it cannot happen twice in a row. Do not save a game in such a start.

## Features

| Feature | What it patches | Effect |
|---|---|---|
| Fast XML patching | Every method that calls `SelectNodes`/`SelectSingleNode` in vanilla PatchOperations and in any mod assembly that defines PatchOperations (XML Extensions included) | XPaths such as `/Defs/ThingDef[defName="X"]/…` are answered from an exact def index that updates itself |
| Def XML release | `TKeySystem.MarkTreatAsList` / `BuildMappings`, and XML Extensions' `MainDocument` (released after the startup static constructors, and only when no XML Extensions setting reads it) | Stops vanilla and XML Extensions from pinning the whole merged def XML for the session (−390 MB live heap warm, −286 MB cold) |
| Shadowed texture release | Mod content holders after texture load | Frees textures overridden by a later mod. By default only from mods without code, which can't look their own textures up; a setting extends this to code mods |
| Recipe index | `ThingDef.AllRecipes` | One reverse pass instead of a scan of every recipe per item |
| Category cache | `ThingCategoryDef.DescendantThingDefs` | Flattened, read-only lists for recipe and stockpile filters |
| Texture lookup index | `ContentFinder<Texture2D>.Get` call sites inside `Graphic` classes | One dictionary lookup instead of scanning every mod, with a cache of misses |
| DDS fallback | `ModDdsLoader.TryLoadDds` | Loads the PNG when a shipped DDS is unusable (for example, sizes that are not a multiple of 4) |
| Audio | `ShouldStreamAudioClipFromFile`, `Thread.Sleep` (acts only on the flagged audio-load path; removed at the main menu) | Streams .ogg files of 100 KB or more the way the game already streams files over 300 KB, and yields instead of sleeping 1 ms per clip (audio load 13 s to 7 s) |
| Read textures ahead | Without Graphics Settings+: `ModDdsLoader.TryLoadDds` (self-checked). With Graphics Settings+: nothing unless its support is switched on | Four to eight background threads read the DDS files into native memory (at most 768 MB ahead) in load order, and the texture is built from that buffer instead of the main thread page-faulting a memory-mapped file (texture loading 85 s to 30 s, verified identical). Anything unusual falls back to the game's loader. With Graphics Settings+ and its support off, the files are only read ahead into the OS file cache |
| Faster early content loading | Faster Game Loading's early loader budget | While defs still load, mod content may use 250 ms per frame instead of 50 ms, and no frames are skipped |
| Atlas cache | `GlobalTextureAtlasManager.BakeStaticAtlases` | Stores the baked static atlases (pixels, rects, masks) on disk, keyed by every input texture (mod, path, size, format, file size and time; for textures from asset bundles the bundle file's size and time, for the game's built-in textures their resource path) and the relevant settings, and loads them on the next start instead of baking (~12 s and ~10 GB of peak memory saved; about 3.5 GB on disk for the Progression packs list, under `RimWorldLoadingOptimizer/atlas`). If the baked atlases are not readable on a system (seen on Windows), caching switches itself off until the game, mods, settings or RimWorld Loading Optimizer change |
| Load mod content during XML loading | The queued `ModContentPack.ReloadContent` steps | Mod sounds and textures load on the main thread while the game reads and patches the XML on its loading thread, instead of after it. A bar on the loading screen shows the progress |
| Bundle textures ahead (1.7) | Nothing new: runs in the frames of the feature above, through the game's own bundle lookup | The textures that graphics took from mod asset bundles on the last start are looked up again while the XML still loads. The game unpacks and converts such a texture on the main thread at its first lookup; the bundle reader keeps it, so the later lookup returns the same texture (1,076 textures, 3.6 s of main-thread work moved out of the phase after the defs). Follows the same setting |
| Think tree keys | `ThinkTreeKeyAssigner.AssignSingleKey` | Vanilla re-probes every taken key for each copied node (258 M probes); resuming each probe chain gives the identical keys with 119 k probes (−4.4 s) |
| Harmony module cache | `AccessTools.GetMethodByModuleAndToken` | Caches the module scan Harmony repeats for every existing patch whenever a method is patched again |
| Faster Harmony patching | MonoMod `MMReflectionImporter.ImportReference`, `ReflectionHelper._ResolveReflection` | Harmony turns every method, field and type a patch uses into Mono.Cecil and back; RimWorld Loading Optimizer remembers the object it came from, so the way back is a lookup. With Harmony 3.0.2 and newer that way back is taken twice, once when the replacement is built and once when Harmony writes the patched body for the game; both are lookups. Same generated code (verified with Harmony 3.0.3: 727,036 lookups, 0 mismatches) |
| Harmony tokens (1.7) | The runtime's `MethodBodyUpdater.GetNamedTypeToken` and `GetMethodToken` | Harmony 3 writes a patched method's new body into the game's runtime, which needs a token for every patch method and its class. The runtime made the class's token again for every patch method and searched the module's whole list of assembly references each time. RimWorld Loading Optimizer remembers type and method tokens per module (installing 14,800 patches: 43 s to 21 s on a list with 1,553 mods). The tokens Harmony asked for are listed in `harmony-tokens.txt`, and at the next start a worker thread lets the runtime make them in the same order, so the loading threads find them ready (2.6 s to 0.2 s). Follows the "Faster Harmony patching" setting; self-checked, both tokens must point at the same type or method |
| Fast content lookups | `ContentFinder` call sites in Graphic classes, Def `PostLoad`, `MaterialPool`, `AudioGrain_Folder` | Texture and sound lookups no longer walk the asset-bundle list of every mod (almost none have bundles) and folder lookups skip mods that have nothing under that path. Same results (verified) |
| Assembly type cache | `Assembly.GetTypes()` | Mono rebuilds the type array through a slow hash table on every call; RimWorld Loading Optimizer returns a copy of the first result. Assemblies that throw are never cached |
| Designator index | `DesignationCategoryDef.ResolveDesignators` | One pass over all buildable defs instead of one per category |
| Loading frame budget | `LongEventHandler` | During startup the loading screen runs 0.25 s of work per frame instead of 0.1 s; same work, same order, fewer redraws |
| Thing filter category allows | `ThingFilter.SetAllow` for a category | Allowing a whole category adds its things in one step from a set kept per category instead of one call per thing (default ingredient filters 2.1 s to 1.2 s); self-checked, follows the Category cache setting, steps aside when another mod patches `SetAllow` |
| Category sets | `ThingCategoryDef.DescendantThingDefs` results | `Contains` checks on category lists answered from a hash set; follows the Category cache setting |
| Type name index | `AccessTools.TypeByName` | Lookups that miss the fast paths are answered from an index in Harmony's exact order instead of listing all types of all assemblies per call |
| Patch file reuse | `ModContentPack.LoadPatches`, `DirectXmlLoader.XmlAssetsInModFolder` | Patch files parsed during def loading are reused instead of parsed a second time |
| XML previous-sibling cursor (1.7) | `XmlLinkedNode.PreviousSibling` (startup only) | Walks forward from the last previous sibling found instead of from the first child; removing or inserting many nodes in document order is no longer quadratic (Adaptive Storage Framework's def replacement: ~20 s to 0.4 s on cold starts), same nodes |
| Mesh buffer pool (1.7) | Waylith `MeshUploader.AllocateMeshBuffer` | While the device-local memory budget is used up, and only until 10 s after the main menu, small mesh buffers (up to 256 KB) are placed in a VMA pool with 32 MB blocks instead of one driver allocation each (the frame before the main menu: ~16 s to 0.1 s). Each buffer stays its own VkBuffer; the pool is emptied and destroyed before the allocator. Own setting |
| Mesh upload timing (1.7) | Waylith `MeshUploader` upload methods | Report only: times mesh uploads for the first 10 s after startup (main menu or straight into a game). Changes nothing |
| Keep previous atlas pages (1.7) | `TextureCacheStore.Sweep` | Keeps up to 32 previous page keys on disk for one extra startup to allow switching back to a mod list. The game still validates each page. This costs extra disk space when the lists differ. Disable in mod settings to resume normal cleanup. Requires RLO to load on both starts. |
| Atlas source stamps (1.7) | `StaticTextureAtlas.TryWriteSourceStamp` | File size and date of every atlas source texture are read on worker threads before baking; same cache key bytes. Own setting |
| GC latency (1.7) | `GCSettings.LatencyMode` | SustainedLowLatency from RimWorld Loading Optimizer's start until the main menu, so the runtime avoids blocking full memory clean-ups while loading; set back at the main menu. Follows the "skip the forced memory clean-up" setting |
| Background JIT profile (1.7) | `DeepProfiler.Start` until the main menu, only to know the loading phase | The .NET runtime records which methods get compiled during startup and compiles them again on a background thread on the next start. One profile per loading phase and one more per 1,000 static constructors, because the runtime keeps at most 16,384 records per profile (about 55,000 methods on a list with 1,553 mods). Only the timing of compilation changes. The files are `startup-<phase>-<n>.jitprofile` under `RimWorldLoadingOptimizer` in the save data folder, each with a checksum in a `.sha256` file next to it. A profile that is damaged, or that was in use when the game crashed, is thrown away and recorded again. Own setting |
| Free memory at the main menu (1.7) | `MainMenuDrawer.MainMenuOnGUI` (once), `GpuTextureService` cache lookups, `Texture2D.UploadLevels` | After loading, much of the memory in use is no longer needed: atlas pages and mod textures that were never drawn, unpacked blocks of asset bundles, folder listings, the plain copy of textures that mods made while loading (kept compressed), unused space in item filters and lookup tables of RimWorld Loading Optimizer itself. It lets go of that once at the main menu and cleans up once, in about a second. A texture goes back to the graphics card when it is first drawn, the way the game itself does when memory runs low. Textures that something wrote to on the graphics card, or changed in memory, are left alone. Own setting |
| Convert new textures on several threads (1.7) | `GpuTextureService.TryLoadTextureFromCacheDirect`, `Texture2D.LoadFromTextureCache`, `AssetBundleTextures.FlipNative` and `Decode`, `Texture2D.LoadRawTextureData` | On the first start, and after a mod adds or changes textures, the game converts each DDS file on the main thread and stores the result in its texture cache. That now happens ahead on the game's own reading threads, with the game's own functions, and the game then loads the texture from its cache like on any later start. Large textures are converted in parts on several threads. The first 30 results are compared with the game's own on every start; a difference switches it off. Own setting |
| Bundle texture pixels on demand (1.7) | `AssetBundleReader.BuildTexture` | The game unpacks every texture it takes from a mod's asset bundle, puts it on the graphics card and keeps both copies, also when it is never drawn. The pixels are now read when the texture is first drawn, the way the game already treats texture files. Own setting |
| Compact content path lists (1.7) | `StringTrieSet` of mod content | The names of all mod textures and sounds sit in a sorted list instead of a search tree with one node per letter. Same answers in the same order. Own setting |
| Harmony patches in batches (1.7) | `Harmony.PatchAll`, `PatchClassProcessor.Patch` | The methods that a mod patches in one call go to the game's runtime together and are compiled on up to four threads. The runtime searches every loaded assembly each time it replaces code; one search per batch replaces one per method. If a batch fails, that mod's patches are installed one by one from the next start on. Own setting |
| Assembly references (1.7) | Nothing: asks the runtime for one token early | The game's runtime does not find back the reference it made to a mod assembly without a public key and made two new ones for every type of a patch (17,062 for 1,818 assemblies). Correct references are now made once, before the first patch |
| XML patch journal (1.7) | XML patching | Patches find the same nodes as on the last start, so the answers are kept in `patch-journal.bin`. All patches still run, in the same order. A running fingerprint of the whole document decides whether an answer may be used; from the first difference on, patches search as usual. Own setting |
| Mod XML read-ahead (1.7) | `LoadedModManager` | The def and patch files of all mods are read and combined on worker threads while the mod classes are created. A file that changed in the meantime is read again |
| Atlas pages at the main menu (1.7) | `GlobalTextureAtlasManager` | When the last start loaded the same atlas pages from the game's cache, the main menu shows first and the pages load there, one per frame, or all at once when a game starts sooner. Own setting |
| Startup report | `RuntimeHelpers.RunClassConstructor` | Logs the slowest mod static constructors |
| Game sound read-ahead (1.7) | `UnityEngine.Resources.LoadStubResource` (its `AudioClip.Load` call) | Once the defs are loaded, the game's own sound files that the sub-sounds' grains will ask for are opened on worker threads with the game's `AudioClip.Open` (at most 128 MB waiting); the clip is then built from that on the thread that asks, exactly as `AudioClip.Load` builds it. Anything not ready is opened by the game as before |

### Extra support for other mods (off by default)

Each of these targets one mod, can be switched on separately in Mod Settings, and only acts when that mod is active. None of them re-implements the mod's own code: the mod's code still runs, and RimWorld Loading Optimizer only adds an index, a cache or a redirect around it. When that mod changes, each one either checks that the exact call it changes is still there, or compares its first results with the mod's own code and switches itself off for that start if they differ.

| Mod | What RimWorld Loading Optimizer does |
|---|---|
| Graphics Settings+ | Hands its own DDS loader the file bytes that were read ahead into memory |
| Missile Girl | Lets its own cache loader read the cache straight into the def document instead of copying every def, and skips an unused second read of the cache file; on 1.7 it reads the cache on several threads |
| Research Reinvented: Stepping Stones | Indexed recipe-user lookups |
| Lunar | Faster inlining fixer and patch conflict check |
| What's That Mod | Runs its patch scan at a point where it is cheaper |
| Children Wear Anything, Vehicle Framework, AV Mechanoid Skins | Route their texture lookups through RimWorld Loading Optimizer's texture index |
| Vehicle Framework (1.7) | Its pattern textures are made at the main menu, one pattern per frame, or earlier when a vehicle uses the pattern |
| UI Rethemed - Loading Screen (1.7) | Paints the pictures of its in-game loading screen at the main menu instead of while the game starts |
| Psycast Synergies (1.7) | Writes its field manual at the main menu instead of while the game starts |
| Performance Optimizer (1.7) | Its scan of the code of every mod starts at the main menu instead of next to the rest of the loading |
| CombatAI | Faster label scan, and its label patches are applied on the main thread |
| Loading Progress | Installs the support above before Loading Progress runs the static constructors |
| Giddy-Up 2 (1.7) | Remembers its rider draw offsets between starts, keyed on the exact texture content |
| Worksites Expanded (1.7) | Answers its tome-trader check directly while no game is loaded instead of an exception caught tens of thousands of times |
| Alien Worlds Framework (1.7) | Reuses last start's Worldbuilder preset images when their source textures are unchanged |
| Cherry Picker (1.7) | Runs the part of its startup code that removes the picked defs right after its class is initialized instead of while it is still being initialized (1.6 s to 0.3 s). Same code, same order; if that code ever failed, the error is reported for that call instead of on every later use of Cherry Picker |
| Un-Limited Reborn (1.7) | Until its settings are saved once, it reads every def file of every mod again at each start to find stat defs. A background thread checks those files ahead, so only the files with a stat def are read (about 3.2 s to 1.0 s with 13,670 files). Only for the tested version of the mod. |
| TD Find Lib (1.7) | Recipe users read during its startup come from an index, in the same order |
| Vanilla Trading Expanded (1.7) | Its product check and the market value recipe check use an index while it sorts items; steps aside when another mod (such as Performance Optimizer) patches the same method |

On by default since 5.4, each with its own switch in Mod Settings: PA Dynamic Seed Icons image read-ahead and the game sound read-ahead above. Keeping Missile Girl's rebuilt cache usable (writes its mod list again and drops stale hashes after a rebuild, with Missile Girl's own functions; works around a Missile Girl issue) is one of the switches below the Missile Girl support and is on when that support is on.

Patches on .NET methods that every mod calls (`Assembly.GetTypes`, `XmlChildNodes.Item`, `XmlLinkedNode.PreviousSibling`, `Thread.Sleep`) only exist during startup and are removed when the main menu opens, or when a game finishes loading if startup goes straight into one.

## Safety rules the code follows

- **Generic code:** it never patches methods of generic classes instantiated over reference types. Mono shares that code across instantiations, so such patches break `typeof(T)` and other instantiations. Call sites are redirected instead.
- **XPath scope:**
  - The XPath index is active only inside `LoadedModManager.ApplyPatches`, on the thread that patches, and detaches its document events afterwards.
  - Anything it cannot answer exactly falls back to real XPath: position predicates, numeric predicates and namespaces.
- **Cache invalidation:**
  - Caches are invalidated by content signatures and on `ClearAllPlayData` / `ClearDestroy`, which cover language changes and hot reload.
  - Hits are re-validated against the owning source.
- **Mod and game updates:** no speedup depends on a list of known game or mod versions. Every speedup first checks that the methods and fields it needs still exist, then:
  - a speedup that only measures or reports, or only marks a point in time, needs nothing more;
  - a speedup that changes one call checks that the call it needs is still there (and only that);
  - a speedup that replaces a result lets the original run next to it for its first results (200 by default, fewer for expensive ones), compares them, and only takes over when all of them match. On any difference it switches off for that start and the original code runs (`[RLO] <feature>: a result differed from the original code …`);
  - a passed check is remembered for that exact code and that build of RimWorld Loading Optimizer in `RimWorldLoadingOptimizer/verified-code.txt`, so the comparison runs once after every game, mod or RimWorld Loading Optimizer update;
  - two speedups also depend on internals a comparison cannot fully cover, so they additionally check that the Harmony or System.Xml methods they build on still make exactly the calls they were written around: building Harmony replacements at the first call (test, off by default), and reading Missile Girl's cache on several threads, which also compares its first read of every new code version with Missile Girl's own read and uses Missile Girl's result for that start.
  The startup report lists the checks in `code checks:` and `self-checks:` lines. Re-implemented game getters also step aside when another mod patches the same method, also when that mod adds its patch later during startup.
- **Other optimizers:** when another optimizer (for example Performance Fish or Performance Optimizer) replaces or rewrites a method that a speedup also works on, that speedup steps aside and leaves the method to the other optimizer. Patches that only add work before or after a method don't count.
- **Atlas cache files:** each cached atlas carries a 64-bit checksum that is verified while loading; a damaged or truncated file is rebaked instead of shown.
- **Transpilers:** they only redirect specific calls and leave the rest of the method intact, so other mods' transpilers still find their anchors. A transpiler that does not find the exact calls it expects leaves the method unchanged.

## Diagnostics

Environment variables for testing; none are needed for normal play.

| Variable | Effect |
|---|---|
| `RLO_VERIFY=1` | Enables differential checks, including comparing a warm RLO XML cache against fresh game XML and asset owners, and the detailed startup report |
| `RLO_ALL_OFF=1` | Starts with every feature off, like the "off" step of the measurement |
| `RLO_IGNORE_FINGERPRINTS=1` | Uses the few speedups that still need exact code even when that code changed (logged as a warning) |
| `RLO_SELF_CHECK=1` | Ignores `verified-code.txt`, so every speedup that can runs its self-check again (results are not remembered) |
| `RLO_NO_ATLAS_CACHE=1`, `RLO_NO_BOOST=1`, `RLO_NO_PREFETCH=1` | Switch off the atlas cache, faster early content loading or texture read-ahead |
| `RLO_PROFILE=1` | Turns on the detailed startup report and adds a startup profile and phase timeline to it |
| `RLO_STRING_STATS=1`, `RLO_OBJECT_STATS=1`, `RLO_XML_STATS=1`, `RLO_HEAP_STATS=1` | Memory statistics in the log |
| `RLO_LATE_SUPPORT_OFF=a,b` | Switches off single startup-code fixes: `lunar`, `av`, `vehicles`, `bracket`, or `all` |
| `RLO_LATE_SUPPORT_VERIFY=1` | Verify mode for the startup-code fixes only |
| `RLO_CONSTRUCTOR_TIMING=1` | Times selected mod static constructors |
| `RLO_CONSTRUCTOR_FIXES_OFF=a,b` | Switches off single mod-constructor speedups: `reflcache`, `asmcache`, `earlytypes`, `loadfrom`, `ilscan`, `cai`, or `all` |
| `RLO_KEEP_STARTUP_PATCHES=1` | Keeps the startup-only patches after the main menu instead of removing them (for crash testing) |
| `RLO_LAZY_IDLE_MS=0` | With "Build Harmony replacements at the first call (test)": milliseconds per frame for building the replacements that are still waiting in the main menu (default 6; 0 switches it off, a large value builds them all in the first frame, for measuring) |
| `RLO_STARTUP_FRAME=0.4` | Seconds of loading work per frame during startup (default 0.25) |

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

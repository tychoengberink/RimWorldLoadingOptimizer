# Changelog

## 6.0

Everything in this version is for RimWorld 1.7. On RimWorld 1.6 nothing changes from 5.5.

### Before the game starts
- Fast runtime settings from the first second: RimWorld starts with a memory setting for small programs, and a mod is too late to change it for the start it runs in. After a start with at least 3 seconds of memory pauses, the main menu asks once whether RimWorld Loading Optimizer may put one settings file next to the game. From the next start on the game then uses the server garbage collector and optimizes busy code right away. None of the game's own files change, and the file counts for every start of RimWorld, also without this mod. See the README for what it does, what it costs and how to remove it. This replaces the Steam launch options that the README advised before.
- When the game restarts itself, the restarted game gets the same settings, and the texture and sound folders of all mods are listed on several threads before the game asks for them. These values go to the restarted game only and no longer to other programs that the game opens. A restarted game without RimWorld Loading Optimizer in its mod list gets none of them. Own setting.
- Optimize busy code while loading: without the file above, the runtime waits with optimizing until no new code was compiled for a tenth of a second, which hardly ever happens while many mods load. RimWorld Loading Optimizer now sets that waiting time to zero in the running game (about 50 s to 38 s to the main menu on the large list). Only on macOS, and only when the setting is recognized with certainty. Own setting.
- Notice at the main menu when the game could not prepare some mods (see the README; about 1 in 270 starts with the file above on macOS), with a button that restarts the game with its own memory setting.

### Memory
- Free memory at the main menu: after loading, much of the memory in use is no longer needed. RimWorld Loading Optimizer now lets go of it once at the main menu: atlas pages and mod textures that were never drawn, unpacked blocks of asset bundles, folder listings, plain copies of textures that mods made while loading, and its own lookup tables. A texture goes back to the graphics card when it is first drawn, the way the game itself does when memory runs low. With 1,579 mods on a Mac the game uses 5.6 GB at the main menu instead of 15.3 GB with 5.5.0 (7.3 GB with the start file above). Own setting.
- Bundle texture pixels on demand: textures from mod asset bundles are read when they are first drawn, like texture files already are. Before, the game kept two copies of each one. Own setting.
- Compact content path lists: the names of all mod textures and sounds take a fraction of the memory. Own setting.

### Harmony
- Install Harmony patches in batches: the methods that a mod patches in one `PatchAll` go to the game's runtime together, and are compiled on up to four threads. The runtime searches every loaded assembly each time it replaces code, so one search per batch replaces one search per method (about 10,000 methods in 2,300 batches on the large list). When the last start with the same mods went well, the loading threads no longer wait for that compiling. Limit: within one `PatchAll`, a transpiler that calls a method the same `PatchAll` patches sees that method without its patch. If a batch fails, RimWorld Loading Optimizer puts the previous state back and installs that mod's patches one by one from the next start on. Own setting.
- Fewer assembly references: for a mod assembly without a public key the game's runtime does not find the reference it made earlier, so every type of a patch added two new ones and searched the whole list first. The game's own assembly ended up with 17,062 references to 1,818 assemblies. RimWorld Loading Optimizer now has correct references made once, at the start (about 5 s earlier at the main menu on the large list).
- Questions like "did this mod patch anything?" read only the patch records that name the mod.
- "Build Harmony replacements at the first call (test)" no longer switches the batches off when it does not work with the installed Harmony version.

### Defs and XML
- Remember what XML patches find: patches find the same nodes as on the last start, so the answers are kept in `patch-journal.bin`. All patches still run in the same order. A running fingerprint of the whole document decides whether an answer may be used; from the first difference on, patches search as usual. Own setting.
- More XPath forms are answered without the .NET XPath engine, including `//`, `..`, unions and a wider set of conditions. Checked outside the game on 22,345 XPaths from subscribed mods: no differences.
- The def and patch files of all mods are read and combined on worker threads while the mod classes are created. A file that changes in the meantime is read again.
- The first start after a mod update or a change to the mod list is faster: the XML of all mods is read ahead in that start too, and patches that ask whether a def exists (`Defs[ThingDef[defName="..."]]`) look it up by name instead of walking all defs (XML patching in such a start 3.2 s to 1.9 s on the large list).
- Defs are sorted into their databases in one pass instead of one pass per def type.
- The game's generated def parsers are released once the defs are read. The runtime walked all 1,851 of them for every Harmony patch that came after.
- The game's translation folder check, stuff appearance lookups, active mod name checks, weapon price check and stuff list repeat less work. Same results.

### Textures and sounds
- Convert new textures on several threads: on the first start, and after a mod adds or changes textures, the game turns every DDS file into its own format one by one and keeps the result in its texture cache. RimWorld Loading Optimizer now does that work ahead on the game's reading threads and puts the same bytes in the game's cache. A very first start with 1,579 mods took 135 s instead of 303 s with 5.5.0 and 402 s with every speedup off; with 321 mods 24 s instead of 66 and 76 s. Own setting.
- Textures and sounds already load while the mod classes are created, from the point after which no mod changed how they load on the last start.
- Load cached atlas pages at the main menu: atlas pages are only used to draw maps. When the last start loaded the same pages from the game's cache, the main menu shows first and the pages load there, one per frame, or all at once when a game starts sooner. Own setting.
- Songs from mods are read ahead like other sounds (0.3 s to 0.02 s on the large list).
- Several short loading steps run in one frame instead of one frame each.
- Background JIT profile: a damaged profile file could crash the game at every start. Profiles now have a checksum, and a profile that is damaged or was in use during a crash is recorded again.

### Support for other mods, off by default
- UI Rethemed - Loading Screen, Psycast Synergies and Performance Optimizer: work that is not needed before the main menu (loading screen pictures, an HTML field manual, a scan of all mod code) now runs at the main menu.
- Vehicle Framework: pattern textures are made at the main menu, one pattern per frame, or earlier when a vehicle uses the pattern. This replaces decoding each texture once instead of six times.
- Giddy-Up 2: its saved draw offsets are checked against the textures on a background thread.

### Other changes
- Un-Limited Reborn support, off by default under Extra support for other mods: a background thread checks the def files ahead, so its startup step reads only the files with a stat def (about 3.2 s to 1.0 s on the large list). It applies to the tested version of the mod.
- RimWorld Loading Optimizer's own setup does less work: it finds the code that searches XML from each mod's reference table instead of resolving every call in 35,873 methods, and reads the names of loaded assemblies once. Its setup outside Harmony took 0.8 to 1.2 s instead of 2.5 s on the large list.
- CombatAI support: a background thread checks the types ahead, so the label scan no longer holds up loading (about 0.8 s to 0.05 s on the large list).
- Facility links are searched in parallel on up to four threads during startup, in the original def order (about 0.7 s to 0.2 s on the large list).
- Experimental, enabled with `RLO_HOSPITALITY_FILTERS=1`. Narrows Hospitality's sparse removal loops while preserving guest beds. It requires the tested mod assembly version.
- Experimental, enabled with `RLO_EXPERIMENTAL_NEIGHBORS=1`. Research layout skips distant projects on large tabs. The search updates both positions after each move and preserves the original comparison order. RLO leaves layout to the game if another mod patches the coordinate clamp.
- Experimental, enabled with `RLO_EXPERIMENTAL_NEIGHBORS=1`. Broad XML queries can skip definitions missing a required child. Alternative branches with different children, boolean comparisons and negation still use the full selector.
- Keep up to 32 previous atlas page keys for one extra startup. The setting is on by default and affects disk retention only.
- Remember atlas requests that missed the cache during a successful bake so the next start can read rebuilt pages ahead.
- Added a macOS RimMods benchmark launcher that checks for Steam and a matching Workshop build before queuing a run.
- Fast XPath narrows searches with a required name and additional conditions. Broad queries over common tags can run in one document traversal. Both paths use the live XML.
- Fast XPath scans simple child names directly and reuses up to 512 compiled expressions during XML patching. Each query reads the current document.
- Giddy-Up offset checks share a scratch buffer of at most 4 MiB during startup. The saved offset format is unchanged.
- Startup measurement shares the game-start hooks. Cleanup removes RLO patches once per method in registration order.
- The server garbage collector uses at most four heaps when the runtime has less than 32 GiB available. RLO respects explicit heap counts from both DOTNET and COMPlus. The startup log records GC mode, configured heap count, managed memory and pause time.
- Failed feature installations roll back the Harmony patches registered during that installation. XML replacement is armed only after all its hooks are installed.
- The XML cache checks file contents, metadata integrity, asset ownership and the XML payload. Warm starts release the completed reader task. The new format requires one cache rebuild.
- RLO leaves XML caching to Missile Girl when present and skips creating a cache for third-party patch operations. Verification compares cached XML and owners against a fresh load.
- Measurement state no longer changes the XML cache key. The regression results and test command are in [BENCHMARK.md](BENCHMARK.md).

### Fixed
- With Loading Progress, the textures and sounds of one mod could be missing for a whole session (2 of about 60 starts on the large list, also in 5.5.0). Loading Progress keeps one list of timers per mod, and early content loading made two threads use that list at once. The list is now used by one thread at a time. A mod whose content fails to load early, for whatever reason, now loads at its usual moment in the game's own way instead of being skipped.
- A restarted game no longer loses a value that you set yourself (`DOTNET_gcServer` or `DOTNET_STARTUP_HOOKS`) when RimWorld Loading Optimizer passed on another one. Switching off "Skip the forced memory clean-up" or the settings for a restarted game now also counts for the very next restart.
- An XPath with a mistake after a condition on `Defs` is reported as an error again when that condition does not hold, as the game does. Before, such a patch counted as "nothing found".

## 5.5

### Changed
- Removed the Harmony dependency name index and the Harmony assembly name cache. Harmony has not run the code they sped up since Harmony 3.0.1, so they did nothing. The "Faster Harmony patch rebuilds" setting keeps the one step that is still used: decoding the stored patch list once instead of twice.
- Removed "Pre-compile patched methods". It compiled a patched method's original code ahead of time; Harmony 3.0.2 and newer replace that code when the patch is applied, so it no longer saved anything, also not with its safety rule switched off for a measurement.
- Removed the test "Merge repeated Harmony rebuilds". It switched itself off with Harmony 3.0.2 and newer, and merged almost nothing when it did run.
- README: an optional Steam launch option for the server garbage collector, with measurements against the workstation collector the game starts with.

### Fixed
- Early content loading stops when the game clears all loaded data after a mod error during loading. Before, it could still be loading a mod's textures and sounds on the main thread while the game cleared the same lists on the loading thread.
- Recipe index, RimWorld 1.7: a change to a recipe's users that keeps their number the same (one workbench removed, another added) is seen at the next read. Before, such a change could go unseen for up to 50 ms, and a workbench whose recipes were read in that time kept the old list for the session. On RimWorld 1.6 the check every 50 ms is unchanged.
- Category cache: the timed check of a category's content runs once per second again while the category is read all the time. Before, every read postponed it. This matters on RimWorld 1.6; on 1.7 the list version already catches such changes.
- Research tree layout per tab, think tree keys and the surgery index step aside when another mod patches the game method they replace, as the other def speedups already did. Before, a patch on the code they replace had no effect.
- Thing filter removal loops: the check of the game's code now tests that the eight loops it narrows are the ones that only disallow. Before, it only counted the eleven loops.
- Def XML cache, RimWorld 1.7: the cache is not written on a start where another mod skipped the patching phase. With Missile Girl, a start that used Missile Girl's own cache could store that older XML under the new key, and RimWorld Loading Optimizer then kept loading it, also after Missile Girl's cache was cleared.
- Def XML cache, RimWorld 1.7: the cache is deleted when the game resets the mod list after a load error, and a second load in the same session always takes the normal path. Before, the recovery load could use the cache of the full mod list.
- Release shadowed textures, RimWorld 1.6: an overridden texture keeps its place in its mod's content list and points at the winning texture, as on 1.7. Before, it was removed, so a graphic built from all textures in a folder (stack sizes, random variants) got fewer entries than without RimWorld Loading Optimizer. The atlas cache key reads the file of the winning texture.
- Fast content lookups and the texture lookup index step aside while another mod patches `ContentFinder.Get` or `GetAllInFolder`. Before, that mod's patch had no effect for the callers RimWorld Loading Optimizer redirects.
- Type name index, RimWorld 1.7: a type that the game's own assembly forwards to another assembly (`PriorityQueue`) is found, as the game's own lookup does. Forwarded types of mod assemblies are not indexed; a type that one mod assembly forwards to another mod assembly is found through that other assembly.

### RimWorld 1.7
- Works with Harmony 3.0.3 and 3.0.4. The error log is the same with RimWorld Loading Optimizer on and off.
- Building Harmony replacements at the first call (5.4) is rebuilt for Harmony 3.0.2 and newer, which install patches through the game's own method-body replacement. It is now a test that is off by default: "Build Harmony replacements at the first call (test)" in Mod Settings, no longer part of "Faster Harmony patch rebuilds". A small stand-in is put in place through the same game mechanism Harmony uses, and the real replacement is built when the method is first called, or as soon as another mod adds a patch that cannot wait (a transpiler, for example). Only methods that Harmony itself installs through the game are deferred. The first 200 are compared with Harmony's own build after every game, Harmony or RimWorld Loading Optimizer update. The work for methods that do run moves to the main menu, where the waiting replacements are built a little per frame (see below), or to their first call when a game is loaded before that is done. While a replacement is built the stand-in stays in place, so another thread that calls the method at that moment waits for the build instead of running the method without its patches. Known limit: while a method waits, code that reads its body through reflection sees the stand-in instead of the patched body. It needs the new file `RimWorldLoadingOptimizer.Stage.dll`, which sits next to the mod's own DLL.
- Fixed: with "Build Harmony replacements at the first call", a method patched with a generic patch method, or a patch method in a generic class, is built right away again. Building it at the first call lost the patch's type arguments, so every call failed with "The existing result contract requires an assignable type" (seen in 5.4 with the patch of The Children Need To Play, package `drati.ToddlersPlayExpanded`, on Comfort Bunny: no pawn or animal on the map was drawn).
- "Build Harmony replacements at the first call": the build at the first call uses the patch methods that were in hand when the patch was applied, as Harmony's own build does. Before, each one was looked up again by module and token, which can give another copy when the same assembly is loaded more than once.
- Load mod content during XML loading: the textures that graphics took from mod asset bundles on the last start are looked up again while the XML still loads, through the game's own bundle lookup. The game unpacks and converts a bundle texture on the main thread the first time it is asked for, which was after the XML; the bundle reader keeps what it built, so the later lookup gets the same texture. On a list with 1,553 mods, 1,076 textures (3.6 s of work) moved, and the phase after the defs took 4.4 s instead of 7 to 10 s. The list is `RimWorldLoadingOptimizer/bundle-textures.txt` in the save data folder and is written again on every start.
- Faster Harmony patching: the type tokens that the game's runtime makes for a patched method's new body are remembered per module and type. For every patch method the runtime asked again for the token of that method's class, and each time searched the module's whole list of assembly references, which grows with every mod that patches it; sometimes it added a second reference to the same type. On a list with 1,553 mods that search was about a fifth of the main thread's time during startup. Now the first token is used again: 95,254 of 124,730 requests were answered from memory, and installing 14,800 patches took 21 s instead of 43 s. The first 200 answers of every new game or mod version are compared with a fresh token from the runtime (both must point at the same type).
- Faster Harmony patching: method tokens are remembered too, and the tokens of the last start are made ahead on a worker thread. The runtime's own memory of method tokens works per method object and let 17,000 repeated requests through on one start; RimWorld Loading Optimizer remembers them per module and method (plain methods only; generic ones are left to the runtime). It also lists the type and method tokens Harmony asked for, in the order they were asked (`harmony-tokens.txt`, about 4 MB), and at the next start a worker thread lets the runtime make them in that same order, so the loading threads find them ready. An entry of a mod file that changed since is skipped. On a list with 1,553 mods the loading threads spent 0.2 s instead of 2.6 s on making tokens, and the step that writes the new bodies of 14,800 patches took 10.9 s instead of 13.1 s (one start each; the second one on a slower machine). Same error lines, same setting, and the same check: both tokens must point at the same method.
- "Build Harmony replacements at the first call": the replacements that are still waiting at the main menu are built there, at most 6 ms per frame, and building pauses while a game loads. Before, they were all built at their first call, which for most of them is while a map loads, so the map was ready no sooner than without the test. `RLO_LAZY_IDLE_MS` sets the time per frame for a measurement; 0 switches it off.
- Background JIT profile: records one profile per loading phase and one more per 500 static constructors, instead of a single profile for the whole start. The runtime keeps at most 16,384 records per profile, so the single profile held only the first 14,400 or so of about 105,000 methods compiled during a start with 1,553 mods. The profiles in a row held about 55,000, none of them at the limit. They are the files `startup-<phase>-<n>.jitprofile` in `RimWorldLoadingOptimizer` in the save data folder, about twenty and 3 to 4 MB together; the old `startup.jitprofile` is removed. To know the loading phase, the patch on `DeepProfiler.Start` that only the startup report used is now installed for this as well, until the main menu. The startup report shows how many profiles and methods were replayed.
- Code checks and call scans read a method's original code through Harmony. Once a method is patched, the game's reflection returns the body that is installed at that moment, which made a check or a scan look at patched code.
- Faster Harmony patching covers the step where Harmony writes the patched body for the game. Harmony 3.0.2 and newer turn every method, field and type of a patch back from Mono.Cecil a second time there, and that second time was not answered from the lookup, which moved the time saved while building a replacement to its installation. Compared with Harmony's own answer for every lookup of one start: 0 differences.
- The cache for `Type.ContainsGenericParameters` and `Type.GetGenericArguments` is no longer installed on RimWorld 1.7. It was made for RimWorld 1.6; on 1.7, starts with and without it took the same time.
- Detailed startup report: the Harmony rebuild timing works with Harmony 3.0.3 and 3.0.4 and times Harmony's new installation step.
- Fixed: when the same assembly is loaded again later (seen with the cross promotion assembly that Achtung!, Reverse Commands and SquadKit each load), the Harmony module cache no longer keeps answering with the first copy; that lookup goes back to Harmony.

## 5.4

### Changed
- Two former tests are on by default: preparing the game's own sounds ahead and preparing PA Dynamic Seed Icons' images ahead. Each keeps its own switch in Mod Settings. "Merge repeated Harmony rebuilds" stays a test and stays off.
- Keeping Missile Girl's rebuilt cache usable is no longer a separate test. It is part of the Missile Girl support, which is off by default like all extra mod support, and is on once that support is switched on.
- Mod Settings: a supported mod with several optimizations (Missile Girl, Lunar, Vehicle Framework) lists them below its own switch once that is on, each with its own switch. All are on when the mod's support is switched on.

### Fixed
- Loading screen: the mod content bar also counts mods whose content loads after the XML, so it always fills. Before, it stopped where early loading stopped, for example at a third on a slow disk.
- Humanoid Alien Races: race mods (Ratkin, Nearmare and others) no longer lose body, head and addon textures. Humanoid Alien Races looks up each race's textures as soon as its own textures are loaded; with "Load sounds and textures during XML loading" that was before the race mods' textures were loaded, so it found none. It now waits until every mod's textures are loaded.

### RimWorld 1.7
- Harmony replacements are built at the first call of the patched method instead of when the patch is applied, for methods whose exact patches were already built on the last start. Most patched methods are never called before the main menu. Patches with a transpiler, and methods known to be called during loading, are built right away as before. The first 200 are compared with Harmony's own build after every game, Harmony or RimWorld Loading Optimizer update. It follows the "Harmony rebuild caches" setting and steps aside when "Merge repeated Harmony rebuilds" is on. The first start after a mod list change builds everything as before. With Harmony 3.0.2 and newer it is a test that is off by default; see 5.5.
- When the game restarts itself (after a mod list change, or with a mod that restarts the game on every start), the restarted game runs the server garbage collector, which collects on several cores. It uses more memory (about 1.6 GB on the Progression packs list) and is only passed on with at least 15 GB of memory. It follows the "Skip the forced memory clean-up" setting.

## 5.3

### Changed
- Loading screen: with Loading Progress, one line "RimWorld Loading Optimizer enabled" at the bottom of its window instead of the green bar; without it, a small panel in the game's window style.
- The log only shows the load time and problems. The per-feature startup report is now the setting "Detailed startup report in log" (off by default).
- Diagnostic environment variables start with `RLO_` (for example `RLO_ALL_OFF`, `RLO_VERIFY`, `RLO_PROFILE`); see the README.
- Research tab layout: the node positions are relaxed per research tab instead of over all tabs at once.
- Thing filters: the loops that remove disallowed things walk only the things still allowed instead of every thing. It steps aside when another mod patches thing filters.
- Thing filters: allowing a whole category adds its things in one step from a set kept per category, instead of one call per thing (11 million calls on the Progression packs list, mostly from recipes whose default ingredient filter allows a top category). It follows the Category cache setting, compares its first 50 results with the game's own code, and leaves a call to the game when a thing was already allowed without its variants or when another mod patches `ThingFilter.SetAllow`.

### Fixed
- RimWorld Loading Optimizer starts its own background work (pre-compiling patched methods, the def XML cache key, the Missile Girl and DDS read-ahead) only after it has installed all its patches. Before, those threads could run a method at the moment it was being patched, which crashed the game in rare cases while the mods were starting.
- When startup goes straight into a game instead of the main menu, the main menu steps now run once that game has loaded: startup-only patches are removed and (1.7) the GC latency mode is set back. Before, they stayed until the main menu was opened.
- Self-checks run again after every RimWorld Loading Optimizer update, not only after a game or mod update. All self-checks run once on the first start with this version.
- The category cache, recipe index, facility link lookup and thing filter loops also step aside when another mod patches the same method later during startup, not only when it was patched before their first use.
- Reading textures ahead: when the self-check of the DDS buffers switches them off, the buffers already read are freed and the remaining files are read into the file cache. Before, read-ahead stopped and up to 768 MB stayed in use until the main menu.
- Measurement: the "off" start no longer turns on the detailed startup report, so both starts log the same amount. A measurement start that goes straight into a game is cancelled instead of leaving every later start switched off.
- The optimizer overlap check no longer removes its own hook while the game is loading; removing it while other threads ran the same method caused a rare crash just before the main menu (seen once on 1.7).

### RimWorld 1.6
- Releasing overridden textures no longer frees a texture when the mod that overrides it has no usable texture at that path.

### RimWorld 1.7
- Works with RimWorld 1.7.5000.
- The patched def XML is cached. On a start with the same mods, files, mod settings and game version, mod XML files are not read and patches are not applied; the saved XML is read on a background thread while the mods start, and Missile Girl's own XML cache stays off on those starts. Patch files are read on background threads while the mods start. The def counts per mod are checked on every start that uses it. Building the cache on the first start cost nothing measurable on the Progression packs list.
- Cached texture atlas pages that the last start used are read and unpacked on worker threads while the main thread prepares the atlases, a few pages ahead.
- Texture atlas pages with DLC or mod textures from asset bundles are now saved in the game's atlas cache and loaded on the next start, instead of being baked again every start. The bundle textures get a cache key from their bundle file (path, size, date and their place in the bundle). On the Progression packs list all 22 pages load from the cache (was 15); peak memory 14.4 instead of 15.9 GB.
- The def XML cache is rebuilt after any change to any mod's settings (all `Mod_*.xml` and HugsLib settings), not only those of mods with their own patch operations, so a changed mod option can never load defs patched with the old value.
- Graphics with appearance variants look up each texture folder once per graphic instead of once per variant.
- Folder lookups in asset bundles use an index of the folders in each bundle.
- Decoding mod sounds ahead is off by default. 1.7.5000 streams .ogg sounds instead of decoding them, and on the Progression packs list starts were faster without it. It can still be switched on in Mod Settings.
- 1.7.5000: Giddy-Up draw offsets work again (a game type moved).
- 1.7.5000: skipping the forced memory clean-up at the end of loading finds the game's new clean-up call.
- The game's built-in Prepatcher support counts as Prepatcher for the Yet another Optimizer check and the log hint about rewritten methods.
- README: an optional Steam launch option for a larger GC budget while loading.
- Melee Animation support is no longer listed, because it never loaded on 1.7.
- Def XML cache: the cache is not kept on mod lists where patch operations run after the patching phase (XML Extensions' def database operations, PostInheritanceOperation), because a start from the cache could not repeat them. Such lists load the normal way on every start.
- Def XML cache: only the first load of a session writes the cache. A reload after a mod error or a language change could store its result under the key of the original mod list.
- Def XML cache: a mod's name is part of the cache key, and the cached document has the same first node as the original. Existing caches are rebuilt once.
- A start that uses the def XML cache is recorded as a warm start in the measurement.
- Decoding mod sounds ahead: a sound the game was waiting for is used instead of being opened a second time.

## 5.2

### Changed
- Speedups no longer depend on lists of known game, Harmony or mod versions, so a game or mod update no longer switches them off. Each speedup checks that what it needs still exists, then either checks the one call it changes or compares its first results with the original code once per new code version (remembered in `verified-code.txt`). Harmony rebuild coalescing and reading Missile Girl's cache on several threads also check that the Harmony or System.Xml methods they build on still make exactly the calls they were written around. Only faster mod assembly loading on 1.6 still needs a known version.
- Extra support for other mods is now off by default; switch on the mods you want in Mod Settings. Choices saved by 5.0 are not carried over.
- Works with the RimWorld 1.7.4981 beta.
- Where another optimizer replaces or rewrites the same method, the speedup steps aside and leaves that method to it.
- Missile Girl's background cache write now follows the Missile Girl setting.
- The mesh upload timing in the startup report also appears when a save is loaded straight away.

### RimWorld 1.6
- Atlas baking: the graphics commands are sent after every atlas, so each atlas's temporary buffers are freed right away instead of when loading ends (peak memory on the Progression packs list 80 → 45 GB on a 24 GB Mac).
- Atlas packing: each texture's place in the atlas is looked up from an index instead of searching the whole texture list. The atlases come out the same.
- Atlas cache: atlases with textures from asset bundles (DLCs and mods that ship bundles) or from the game's built-in resources can now be cached too; before, only atlases made entirely of mod texture files could be. On the Progression packs list 24 of 25 atlases are cached instead of 2, and baking takes 4 s instead of 39 s.
- Mod sounds and textures load while the game reads and patches the XML, as on 1.7. A bar on the loading screen shows the progress.

### Removed
- Linkable Groups support.
- 1.7 mesh staging buffer and its setting.

## 5.1

### Added
- RimWorld 1.7 support. Everything in this list is for 1.7 only; the changes on 1.6 are under "RimWorld 1.6" below.
- Mod sounds and textures load while the game reads and patches the XML, instead of after it. A second bar on the loading screen shows the progress.
- Mod sound files are opened and decoded on a background thread while mod data loads (at most 256 MB extra memory during loading).
- The forced full memory clean-up just before the main menu is skipped; the runtime cleans up as usual while you play.
- Code that mods patched is compiled on spare CPU cores early in the next start, and a background JIT profile lets the runtime compile startup code ahead of time from the second start on.
- Faster Harmony patching: the stored patch list and loaded assembly names are no longer worked out again for every patched method.
- Merge repeated Harmony rebuilds when one mod patches the same method from several classes (test, off by default).
- Overridden textures that can never be shown are not loaded onto the graphics card; if a mod still asks for one, it is loaded the first time it is drawn.
- Cached texture atlas pages reuse one buffer instead of a new 85 MB block per page.
- Missile Girl's cache files are read ahead from disk on a background thread when the mod list is unchanged.
- Missile Girl's XML cache is read on several threads into the def document, without first loading the whole file into one string; the defs come out the same, node for node.
- Giddy-Up 2: rider draw offsets are remembered between starts, keyed on the exact texture content, instead of being read back from the graphics card every start. Giddy-Up's own code still runs.
- Worksites Expanded: its tome-trader check is answered directly while no game is loaded, instead of failing and being caught tens of thousands of times per start.
- Alien Worlds Framework: Worldbuilder preset images from the last start are reused when their source textures are unchanged.
- Vanilla Trading Expanded: while it sorts tradeable items at startup, its own product check and RimWorld's market value recipe check loop over the one recipe that can match from an index, instead of over every recipe for every item. Its own code still runs.
- TD Find Lib: while its startup code runs, the recipe users it reads come from an index of the ThingDef recipe lists, in the same order, instead of a scan of every ThingDef per recipe.
- Faster Harmony patching: generated methods bind their references from an index of loaded assemblies by name, instead of comparing every reference with every loaded assembly (about 3.5 s to 0.1 s with 1,483 mods). The module lookup Harmony does for existing patches uses an index too, and the reflection lookups made while generating a method are answered from RLO's identity map.
- XML: finding the previous sibling of a node starts from the last one found instead of walking from the first child. Adaptive Storage Framework replaces every inherited def under the def root this way, which took about 20 s on cold starts with 1,483 mods and now takes about 0.4 s; the document is identical.
- Graphics memory: while the graphics card's memory budget is used up, small mesh buffers are placed in shared 32 MB blocks until shortly after the main menu, instead of each getting its own allocation from the driver (the frame before the main menu went from about 16 s to 0.1 s with 1,483 mods). Mesh uploads copy through one staging buffer per batch. Both have their own setting.
- Texture atlases: the size and date of every source texture file are read on worker threads before baking; the cache keys are the same.
- Memory: from RimWorld Loading Optimizer's start until the main menu the runtime avoids blocking full memory clean-ups (GC latency mode SustainedLowLatency); it is set back at the main menu.
- Content lookups: textures that are not in any mod are checked against each asset bundle's list of names before the bundle is asked, folder lookups only visit mods that have files under that folder, and texture-index misses no longer scan every mod again.
- Recipe index and category cache: Alpha Implants' warm-up of every ThingDef's recipes is checked once instead of once per ThingDef, and the category cache checks a flat list instead of hashing the category tree.
- Cherry Picker: the part of its startup code that removes the picked defs runs right after its class is initialized instead of while it is still being initialized, where every read of the class's own fields takes a slower path (about 1.6 s to 0.3 s). Same code, same order, nothing else runs in between. If that code ever failed, the error is reported for that call instead of on every later use of Cherry Picker.
- Vehicle Framework: while it builds its pattern materials, each pattern texture is decoded to pixels once instead of six times.
- Loading Progress and Lunar: the speedups for them are checked against their current versions again (the forced memory clean-up at the end of loading is skipped again, about 2.7 s).
- Tests, off by default: keep Missile Girl's rebuilt cache usable after a rebuild (it deletes its own mod list file and keeps stale hashes, so the next start is slow again; this works around a Missile Girl issue), and read the game's own sounds and PA Dynamic Seed Icons' images ahead.
- The startup report adds memory clean-ups per loading phase, Harmony rebuild timing, atlas cache misses, mesh upload timing and JIT/GC totals.

### Changed
- On 1.7 the atlas cache and audio streaming switch themselves off: the game now caches baked atlases and loads sounds without the old wait loop itself.

### RimWorld 1.6
- Recipe index: Alpha Implants' warm-up of every ThingDef's recipes is checked once instead of once per ThingDef.
- Category cache and texture lookup index: changes are detected by comparing the category tree and the mods' texture lists directly instead of a hash, so a hash collision can no longer hide a change.
- Content lookups: folder lookups only visit mods that have files under that folder, and texture-index misses no longer scan every mod again.
- Category cache, recipe index and Lunar: the speedups also accept the current versions of the methods they replace.
- Missile Girl verification also compares node kinds, text splits, empty elements and attribute order, not only the XML text.

## 5.0

### Changed
- Extra support for other mods now has one setting per mod (all on by default), so you can switch off the support for a single mod in Mod Settings. Each one relies on that mod's internals, switches itself off when the mod changes, and may need an RLO update after the mod updates.
- Graphics Settings+ and Missile Girl support no longer replace those mods' loaders: their own code runs, and RimWorld Loading Optimizer only hands Graphics Settings+ bytes it read ahead, or lets Missile Girl read its cache straight into the def document.
- Children Wear Anything and Vehicle Framework support only route those mods' texture lookups through RimWorld Loading Optimizer's texture index.
- Category sets now follow the "Category cache" setting.
- The startup report shows one line per feature; feature names say what they act on (for example "vanilla facility link lookup"). (thanks @Jointboy)
- When a speedup is skipped because its target changed, the log says why it can happen (another version of the mod, or another mod such as Performance Fish rewriting the method through Prepatcher) and that nothing is broken. (thanks @Jointboy)
- Times are shown as minutes:seconds, and "cold start" / "warm start" say whether an XML cache was used. (thanks @Jointboy)
- With Hyperdrive, RimWorld Loading Optimizer leaves `LoadModXML` to it, so Hyperdrive's parallel XML loading is no longer switched off. (thanks @Jointboy)
- Image Opt is recognised by its packageId (original and fork). (thanks @Jointboy)
- Warm and cold starts are told apart by whether Missile Girl actually used its XML cache, so a measurement is no longer marked unfair just because fast XML patching made patching quick. (thanks @Jointboy)
- The atlas cache really switches itself off on systems where it cannot work, instead of hashing every texture and throwing the result away on every start.
- More speedups check the original code first (recipe index, category cache, content lookups, Melee Animation, Faster Game Loading, Research Reinvented) and step aside when another mod patches the same method.
- Patches on .NET methods are removed once the main menu opens, and the supported-mods list is logged at that point.

### Added
- Without Graphics Settings+, DDS textures are read into memory on background threads for the game's own loader (texture loading 85 s to 30 s on a 667-mod list, verified identical for 83,778 textures).
- The time to start is also recorded when the game goes straight into a save without showing the main menu. (thanks @Jointboy)
- The measurement history is also saved as a web page, with a button in Mod Settings. (thanks @Jointboy)
- Peak memory and memory at the main menu are recorded on Windows and Linux. (thanks @Jointboy)
- The log says when CombatAI's startup code ran before RimWorld Loading Optimizer could speed it up. (thanks @Jointboy)

### Fixed
- XML Extensions settings that read text from the def XML keep working.

### Removed
- Support for Giddy-Up, Vehicle Framework pattern rotation, TD Find Lib, Vanilla Trading Expanded, KCSG, Adaptive Storage and HugsLib, and the Colony Groups texture repair: these re-implemented parts of those mods' own code.
- Pruning of Missile Girl's stale file hashes. This worked around a problem in Missile Girl; on some mod lists Missile Girl's cache now resets more often.

### Thanks
- Thanks @Jointboy on Discord for the bug reports.

## 4.1.2
- Faster start-up for the code of many popular mods, including Vanilla Trading Expanded, TD Find Lib, Linkable Groups, KCSG, AV Mechanoid Skins and Lunar.
- Faster loading of game definitions.
- Mods start faster when Prepatcher is installed.
- Missile Girl's cache now stays valid after you switch between mod lists, so fewer starts need a full rebuild.
- Works alongside Image Opt (fork), Yet another Optimizer with Prepatcher and WOWGAG's Performance Patch: parts that would overlap with them switch off automatically.
- The loading screen bar now shows how many mods get extra support and which other optimizers are running. The full list is written to the log.
- Fixed: with CombatAI and Colony Groups together, the Colony Groups health overlay could go missing.
- The Mod Settings window now scrolls.
- The texture atlas cache setting now explains that it only works on some systems (it stays empty on most Windows PCs).

## 4.1.0

- Faster start-up with Adaptive Storage, CombatAI and HugsLib.
- Faster setup of the architect menu, item categories and recipes.
- Faster lookups of mod code and mod textures during loading.
- During loading the game spends less time redrawing the loading screen and more on loading itself.
- Fixed: Melee Animation weapon textures stay correct when duplicate textures are released.
- Fixed: the loading screen bar no longer changes the font or colour of other text.
- Frees some extra memory once the main menu is reached.
- The measurement button in Mod Settings now records peak memory correctly on Mac.

## 4.0.5

- Harmony patches from all mods are set up faster.
- Missile Girl's cache now stays valid on very large mod lists.
- A bar on the loading screen shows that the mod is active and what it is doing.

## 4.0.1 to 4.0.3

- Texture read-ahead also works without Graphics Settings+.
- Fixes for Windows: the texture read-ahead keeps up, and the atlas cache switches itself off where it cannot work.
- Protection against mod updates: parts that speed up a specific mod switch themselves off when that mod changes.
- The atlas cache checks every texture before it uses a saved atlas.

## 4.0

- Textures are read from disk ahead of time while the game loads.
- Texture atlases are saved and reused on the next start when nothing changed.
- Faster start-up for Giddy-Up, Vehicle Framework, Children Wear Anything, Research Reinvented: Stepping Stones, Lunar and What's That Mod.
- Faster AI setup and faster lookups of mod code.
- The loading screen stays responsive while definitions load.

## 3.5

- Duplicate textures are only released from mods without code, so mods that read their own textures keep working.
- More XML patches are handled the fast way.

## 3.4

- Frees the memory the game kept for definition XML after loading.

## 3.2

- Large sound files are streamed, so audio loads faster.
- Faster texture, recipe and category setup.
- A report of the slowest mod start-up code in the log.

## 3.1

- Much faster XML patching.
- Faster recipe setup and faster start-up for some mods.

## 2

- Releases textures that several mods ship under the same path, so only the one the game uses stays in memory.

# RimWorld Loading Optimizer: benchmark

RimWorld Loading Optimizer 5.5.0, measured on 20 November 2026 with one start per scenario, on the mod list in [MODLIST.md](MODLIST.md). "With" had support for seven other mods and the startup report switched on; "without" is the same mod list with every speedup switched off (`RLO_ALL_OFF=1`). A cold start does not use Missile Girl's XML cache, as after a mod list change; a warm start is a normal start.

| Time | Scenario | Platform |
|---|---|---|
| 89.3 s (1:29) | Cold start to the main menu, with RimWorld Loading Optimizer | Mac (Apple M5 Pro, 24 GB), macOS, RimWorld 1.7.5014 with 1,553 mods |
| 246.6 s (4:07) | Cold start to the main menu, without RimWorld Loading Optimizer | Mac (Apple M5 Pro, 24 GB), macOS, RimWorld 1.7.5014 with 1,553 mods |
| 72.6 s (1:13) | Warm start to the main menu, with RimWorld Loading Optimizer | Mac (Apple M5 Pro, 24 GB), macOS, RimWorld 1.7.5014 with 1,553 mods |
| 177.4 s (2:57) | Warm start to the main menu, without RimWorld Loading Optimizer | Mac (Apple M5 Pro, 24 GB), macOS, RimWorld 1.7.5014 with 1,553 mods |
| 165.4 s (2:45) | Cold start to the main menu, with RimWorld Loading Optimizer | Windows PC (AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080), Windows 11, RimWorld 1.7.5014 with 1,553 mods |
| 338.0 s (5:38) | Cold start to the main menu, without RimWorld Loading Optimizer | Windows PC (AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080), Windows 11, RimWorld 1.7.5014 with 1,553 mods |
| 149.6 s (2:30) | Warm start to the main menu, with RimWorld Loading Optimizer | Windows PC (AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080), Windows 11, RimWorld 1.7.5014 with 1,553 mods |
| 304.0 s (5:04) | Warm start to the main menu, without RimWorld Loading Optimizer | Windows PC (AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080), Windows 11, RimWorld 1.7.5014 with 1,553 mods |

## 1.7 cache regression check, 17 December 2026

Compared commit `1011939` with the revised 1.7 DLL, both built in Release with SDK 11.0.100 and .NET 10 reference pack 10.0.15. The revised DLL has SHA-256 `67afda1bb3c19a7af0fcfa23dac1fc8fe8f630fac6e2fdf63bfc15466bc84ca5`. Both versions had RLO enabled. These numbers measure the cost of the changes and cannot be compared directly to the 1,553-mod table.

RimWorld 1.7.5041 rev1065, Harmony 3.0.4.0, Apple M5 Pro, 24 GB, macOS 27.2.1. The eight active entries in order were Harmony, RLO, Core, Royalty, Ideology, Biotech, Anomaly and Odyssey. Default mod settings with startup report enabled. No Missile Girl or third-party patch operations.

| XML state | Previous seconds | Revised seconds | Previous mean | Revised mean | Difference |
|---|---|---|---:|---:|---:|
| Cold | 4.4, 4.9 | 5.6, 4.7 | 4.65 s | 5.15 s | +0.50 s |
| Warm | 4.1, 4.4 | 4.1, 4.5 | 4.25 s | 4.30 s | +0.05 s |

Use an isolated game copy and separate `-savedatafolder=<path>` per build. Prime the game caches, then run windowed with background execution enabled. For each cold start move only the RLO `xmlcache` directory aside. For each warm start retain the preceding cold start's XML. Round one ran revised then previous cold, previous then revised warm. Round two reversed that order. Read time to main menu from `RimWorldLoadingOptimizer/measurements.csv` (0.1 s resolution). The table includes the first two complete rounds. Initial setup launches and the extra cold pair completed before stopping the runner are excluded.

All four cold XML files were byte-identical. Both warm builds loaded 13,488 defs with matching counts. Cold starts spent 0.00 s waiting for the cache reader. Warm waits rose from 0.11/0.13 s to 0.14/0.16 s. In the first revised cold run RLO entered its GC latency setup at 2.2 s versus 1.6 s previously and logged 21 first-start checks versus seven. These differences complicate attribution. Two samples do not establish performance parity, especially for large mod lists or configurations where RLO now leaves XML loading to the game or another cache.

### Automated regressions

Run `dotnet run --project Tests -c Release` with the .NET 8 SDK. The executable links the 1.7 XML cache and patch installation source directly, substitutes the game and Harmony interfaces, and uses temporary files. It exits nonzero on any failed check. In-game verification is separate. With a populated RLO XML cache, `RLO_VERIFY=1` makes the game patch XML normally and compares the resulting document and asset owners with the saved version.

## RimMods memory check on 17 December 2026

RimWorld 1.7.5041 rev1065 on an Apple M5 Pro with 24 GB, macOS 27.2.1, Harmony 3.0.4.0. Each row represents one cold start with the same 1,544 active entries plus Bench Probe. The saved load orders match byte for byte. Load Them Last requested one automatic restart each time. Missile Girl was active so RLO's def XML cache was disabled.

| RimMods run | Automatic server GC settings | Seconds to menu after restart | Peak MB | Menu MB | New error signatures |
|---|---|---:|---:|---:|---:|
| 1797545017092 | Previous defaults, up to 8 heaps | 76.9 | 18,944 | 16,058 | 0 |
| 1797545252969 | Up to 4 heaps | 76.3 | 18,227 | 15,644 | 0 |
| 1797545411875 | 4 heaps plus experimental 32 MiB gen0 request | 76.6 | 17,612 | 15,610 | 1 |

The selected DLL (`00e7cd7b`) is the four-heap build from run 1797545252969. Its log confirmed server GC with four heaps configured. RimMods recorded 717 MB less peak memory and 414 MB less at the menu than in run 1797545017092. Both recorded the same 121 error lines after normalization. The previous build did not log its actual GC mode. The experiment still reported a 200 MiB maximum gen0 budget and RimMods flagged an AudioKernel allocator message. The additional setting was dropped. These single measurements cannot establish the exact effect of heap count.

The original Workshop run 1797544253972 reached the menu in 96.8 s with a 16,076 MB peak and 14,484 MB at the menu. It had no restart and did not load Bench Probe. Its lower peak remains a useful reference, but it does not isolate a DLL change. RimMods menu times above exclude the initial process before a restart. The selected run reached the menu in 89.2 s including the restart. Memory figures come from RimMods result.json.

## 1.7 startup profile, 17 December 2026

RimWorld 1.7.5041, four-heap build `00e7cd7b`, 1,544 entries plus Bench Probe. Both RimMods runs used the same load order, startup report, `RLO_PROFILE=1` and `RLO_CONSTRUCTOR_TIMING=1`. Each had one automatic restart. RLO measures time in the final process. The elapsed column includes the restart.

| RimMods run | Scenario | RLO seconds | Elapsed seconds to menu | XML patching | Static constructors | GC pauses |
|---|---|---:|---:|---:|---:|---:|
| 1797545738259 | Cold, 10 integrations enabled | 77.7 | 90.1 | 9.0 | 22.0 | 5.20 |
| 1797545897262 | Caches retained, 12 enabled | 68.8 | 81.6 | 9.3 | 15.1 | 4.66 |

The first run started without the Giddy-Up offsets file. The second reused 2,515 offsets in 0.49 s after 5.11 s to measure them on the first run. Alien Worlds image processing fell from 1.53 s to 0.58 s. CombatAI and AV Mechanoid Skins support were added for the second run after confirming that 1.7 loaded both assemblies. These two samples cannot isolate the effect of caching.

Both runs were XML misses. The installed Missile Girl build disables Gagarin on 1.7. RLO defers to Missile Girl when its package is present, and the active custom patch operations also preclude safe reuse of the full patched document.

The second run recorded 11,916 MB of allocations across all threads during ApplyPatches. Profile selector compilation and repeated evaluation in FastXPath before considering a bounded cache of compiled expressions. Preserve custom operations and evaluate against the current XML. Harmony recorded 15,068 rebuilds across 9,812 methods, including 11.0 s in detours across threads. Check repeated patches by owner and order before grouping any calls. VehicleInteriorFramework initialization took 1.48 s on the main thread and VehicleHarmony took 1.18 s. Inclusive timings overlap.

RimMods measured a peak of 18,432 MB and 18,355 MB at the menu on the first run, then 15,667 MB and 15,442 MB respectively on the second. Both runs completed with the same 120 normalized error lines and zero new signatures.

## 1.7 P1 changes, 17 December 2026

Build `78cf22e0` on RimWorld 1.7.5041. Both runs used the same 1,544 entries plus Bench Probe, the same 12 integration settings and the same startup profiling options as run 1797545897262. Both loaded XML without a full-document cache. The cold scenario cleared Giddy-Up offsets and retained Alien Worlds images. The previous cold scenario had to encode those images and had two fewer integrations enabled. The warm pair is the closer comparison.

| Run | RLO seconds | Including restart | ApplyPatches seconds / allocated MB | Static constructors seconds / allocated MB | Harmony rebuilds / seconds | GC pauses |
|---|---:|---:|---:|---:|---:|---:|
| Previous warm 1797545897262 | 68.8 | 81.6 | 9.3 / 11,916 | 15.1 / 7,719 | 15,068 / 14.9 | 4.66 |
| Cold 1797546215234 | 75.9 | 88.5 | 9.2 / 10,750 | 20.4 / 9,685 | 15,076 / 14.6 | 5.18 |
| Warm 1797546372566 | 67.8 | 80.4 | 9.5 / 11,493 | 14.4 / 6,767 | 15,068 / 15.0 | 4.47 |

The warm run reached the menu 1.0 s earlier. XML and Harmony showed no measured time improvement. Sharing two RLO game-start hooks and deduplicating removals does not merge third-party patches. Cleanup happens after the menu measurement. Allocation figures include all threads during each phase and differ from resident memory. Single runs do not establish causality.

All 47 regression checks passed. In the .NET 8 test process, 256 direct child scans with preallocated output allocated zero bytes and 16 repeated 64 KiB level hashes allocated 3,328 bytes. The cold run reproduced the previous offset file byte for byte except for its timing header. The warm run reused all 2,515 cacheable measurements.

RimMods recorded 18,264 MB peak and 18,201 MB at the menu cold, then 15,974 MB peak and 15,759 MB at the menu warm. Warm peak rose by 307 MB and menu footprint rose by 317 MB against run 1797545897262. Lower allocation volume did not translate into a lower measured footprint.

RimMods counted 122 error lines cold and 121 warm, flagging one new signature each time. Both included an AudioKernel unknown-pointer message with a different address, also seen before these changes in run 1797545411875. The cold run also repeated the existing research layout limit message during first-start verification. The layout comparison passed.

## 1.7 XPath candidate selection, 18 December 2026

Build `9823d83f` uses the existing index for mandatory leading name equalities joined with `and`. It rechecks the full predicate on each candidate. For queries with predicates or a remaining path, a wildcard or tag covering at least a quarter of a large index (1,024+ entries) can use the original XPath once over the document.

In a separate .NET 8 comparison, the previous and revised selection paths ran against the same 83,000 synthetic elements. Every third element was a ThingDef. The workload contained 65 name and parent checks plus eight substring searches, matching the counts of the two new paths in the game profile. Results were checked against native XPath before timing with warmed indexes. Both versions returned the same 791 matches in document order. Two passes in opposite order took 356 and 332 ms before, 16 and 15 ms after. Current-thread allocations per pass fell from 1,741 to 28 decimal MB. These synthetic timings do not predict total startup time.

The first RimMods attempt (1797598624745) ran without Steam, Workshop mods or RLO. Exclude it. After starting Steam and restoring the Giddy-Up offsets, run 1797598708402 used the previous 1,545-entry order and settings. Steam updated Workshop content and the game rebuilt texture caches. All 22 atlas pages missed. Texture reloading took 260.58 inclusive seconds and XML patching took 10.6 seconds with 36,588 fast XPath hits and 285 fallbacks. The game reached the menu in 351.1 seconds, 371.8 including the restart. RimMods measured 19,251 MB peak and 15,557 MB at menu. No comparable warm timing is available. Check Steam and Workshop availability before launching against a populated benchmark cache.

RimMods counted 133 error lines. Its 92 new signatures use the invalid offline run as reference. Direct comparison with 1797546372566 shows 15 added lines across 10 signatures and three removed lines. These include unresolved Ferny_HoloProjectorBase inheritance, research layout conflicts and a RitualLister exception. A focused selector test verifies the projector edit when the parent is present. The in-game cause remains unresolved.

## 1.7 atlas history and guarded profiling, 18 December 2026

On macOS, with Steam running and the Workshop 1.7 DLL matching the local build, use `python3 -I Tools/benchmark17.py --check` for preflight only. Run `python3 -I Tools/benchmark17.py` to queue a single warm menu profile. The default executable is `../RimMods/target/release/rimmods-mcp`. Use `--runner PATH` for another location. The launcher reads the current 1.7 ModsConfig and existing Workshop RLO settings. Startup profiling is enabled in the benchmark copy only.

The launcher checks the current user's Steam process, the local Workshop DLL, mod list and RimMods queue. It cannot guarantee Steam API initialization or prevent an offline launch outside this script. If Workshop mods are unavailable, RLO itself cannot run to protect the cache. Avoid starting the game against the benchmark data folder in that state.

Build `f58a2c6b` keeps up to 32 keyed pages from the preceding boot for one additional sweep. Only this boot's keys are written to the next history file. The game retains control of source pack cleanup and key validation. The tests exercise switching back, expiration, malformed files, empty sets, the retention limit, failed bakes, cold prefetch hints and Steam preflight. Run `dotnet run --project Tests -c Release` and `python3 -I Tests/test_benchmark17.py`.

Both menu profiles used the same 1,544 entries plus Bench Probe, retained texture caches, four configured server heaps, one automatic restart and no full XML cache.

| RimMods run | RLO seconds | Including restart | Atlas phase | Prefetched | Peak MB | Menu MB | Error lines |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1797599373821 | 83.7 | 98.9 | 5.1 s | 0/0 | 15,805 | 15,805 | 137 |
| 1797599540643 | 73.2 | 86.5 | 3.4 s | 26/26 | 15,708 | 15,539 | 135 |

Both runs hit all 22 atlas pages reported by the game. The first started with an empty read-ahead list. The second served all 26 keyed requests ahead with 61 ms of main-thread waiting. Both sweeps recorded the same 26 keys. These are consecutive runs of the same DLL. Other phases and first-run checks also differed, so the 10.5 s difference cannot be attributed to atlas changes. Switching lists and a cold bake were tested in the regression suite only.

RimMods flagged four new signatures in the first profile (two duplicate package IDs, AudioKernel and a dev hotkey exception). The second flagged one AudioKernel pointer variant. After normalizing the pointer address, no additional error lines appeared versus the first run. No atlas hook failures were logged. All 66 C# checks and three launcher tests passed.

## 1.7 research layout and broad XML queries, 18 December 2026

Candidate `e0742f4b` uses temporary row and column bitsets to locate possible overlaps in the original order. The first launch compared the coordinates of 2,315 projects in 43 tabs with the game and passed. Both algorithms encounter the existing 201-pass limit. The layout timer excludes the separate vanilla verification pass. The C# suite includes comparisons with exhaustive scans after moves at the 64-bit word boundaries and tests for live XML edits, multiple branches, namespaces, boolean predicates and negation.

In an isolated .NET 8 check, 480 of 12,000 synthetic ThingDefs had a race child. After warm-up, 30 searches for one of two body types took 195 ms with the child check disabled and 7 ms with it enabled. Current-thread allocations fell from 417.51 to 16.64 decimal MB. Both returned the same nodes in the same order as native XPath. The synthetic timing does not measure total game startup.

| Warm RimMods profile | RLO seconds | With restart | Research layout | XML patching | Peak MB | Menu MB | Error lines |
|---|---:|---:|---:|---:|---:|---:|---:|
| Previous 1797599540643 | 73.2 | 86.5 | 0.95 | 8.5 | 15,708 | 15,539 | 135 |
| Candidate 1797600130860 | 76.3 | 94.0 | 0.06 | 9.2 | 16,617 | 16,454 | 135 |
| Candidate 1797600294948 | 72.4 | 87.9 | 0.06 | 9.5 | 15,974 | 15,815 | 134 |

All used the same 1,544 entries plus Bench Probe and retained texture caches. Both candidate runs skipped 1,060,371 XML evaluations, hit all 22 atlas pages and had zero new error signatures. The second run allocated less across all threads during XML patching (9,172 versus 9,705 MB), but the process footprint rose. The measurements do not establish a causal memory regression or an overall speedup. Neither run met the 60-second and memory targets. The installed and distribution DLLs were restored to `f58a2c6b`. Both experiments now require `RLO_EXPERIMENTAL_NEIGHBORS=1`.

## 1.7 Un-Limited Reborn, Hospitality and facilities, 18 December 2026

Two RimMods startup profiles used candidate `72a5c81d` with all three changes active. Both used the same load order as the earlier reference, 1,544 entries plus Bench Probe. All 22 atlas pages hit the cache. XML was processed from scratch. RLO time starts after the automatic restart. Memory is the process footprint sampled by RimMods.

| Run | RLO seconds | Including restart | Un-Limited startup | Facility lookup | Peak MB | Menu MB | Error lines |
|---|---:|---:|---:|---:|---:|---:|---:|
| Reference 1797599540643 | 73.2 | 86.5 | 3.38 | 0.66 | 15,708 | 15,539 | 135 |
| Candidate 1797601059160 | 85.8 | 110.4 | 3.13 | 0.68 | 15,462 | 15,265 | 135 |
| Candidate 1797601238088 | 83.7 | 98.4 | 4.09 | 0.65 | 15,769 | 15,588 | 134 |

Both runs reached the menu with zero new error signatures. Un-Limited Reborn skipped building 13,559 of 13,662 XML trees and initialized 178 editable targets each time. Hospitality narrowed 243 loops and skipped 9,252,420 checks, with 79 full scans. The facility index passed the initial 20 comparisons with the game. Changes invalidated three builds in each run, leaving 28 indexed lookups and 272 direct scans.

The earlier reference is a single observation. XML patching also varied from 8.5 seconds to 10.7 and 11.8 seconds. These results cannot isolate individual effects. Both launches were slower and the second exceeded reference peak memory by 61 MB. The installed and distribution DLLs were restored to `f58a2c6b`. The source now gates each experiment separately, off by default. The switch changes were build-tested after the two profiles.

## 1.7 Un-Limited Reborn read-ahead and parallel facility search, 23 December 2026

These replace two of the experiments of 18 December. Un-Limited Reborn's def files are checked on one background thread during the static constructors. The facility index is gone: the original search runs in eight ordered parts on up to four threads. The first five runs used the same DLL, `de3b8000`, with the facility search active. Only the Un-Limited Reborn support was switched on or off.

| Run | Un-Limited support | RLO seconds | Un-Limited startup | Facility lookup | Peak MB | Error lines |
|---|---|---:|---:|---:|---:|---:|
| 1798035175105 | on | 65.3 | 0.83 | 0.15 | 15,769 | 126 |
| 1798035314181 | off | 70.2 | 3.30 | 0.20 | 15,974 | 126 |
| 1798035457275 | on | 70.9 | not listed | 0.18 | 15,462 | 126 |
| 1798035602576 | off | 77.6 | not listed | 0.19 | 15,257 | 126 |

A first run with `RLO_VERIFY=1` (1798034811439) compared every facility search and every skipped file with the original: no differences. Un-Limited Reborn initialized 178 editable targets in all five runs. The background thread needed 2.8 s in the first run of the table, and the main thread then spent 0.03 s on files.

The facility lookup took 0.65 to 0.77 s in the profiles of 18 December.

The support then moved from a development switch to Mod Settings. A last pair used that build, `b4a8951e`, in the opposite order. Its facility times include the first-start comparison in the first run.

| Run | Un-Limited support | RLO seconds | Un-Limited startup | Facility lookup | Peak MB | Error lines |
|---|---|---:|---:|---:|---:|---:|
| 1798035823646 | off | 75.6 | 3.15 | 0.30 | 16,428 | 127 |
| 1798035973983 | on | 78.8 | 1.10 | 0.24 | 15,564 | 126 |

The Un-Limited Reborn step was 2.1 to 2.5 s shorter in both pairs where it was listed. The time to the menu does not prove a gain: it averaged 71.7 s with the support (65.3, 70.9, 78.8) and 74.5 s without (70.2, 77.6, 75.6), and in every pair the first run was the faster one. Mods were updated between 18 and 23 December, so the menu times of those dates do not compare.

## 1.7 CombatAI scan ahead and Harmony installation parts, 23 December 2026

Build `c0b01ffa`, three consecutive runs with the same settings and `RLO_PROFILE=1`. A background thread fills the type table of the CombatAI label scan ahead of time. The profile now splits Harmony installations into parts, summed over all threads.

| Run | RLO seconds | CombatAI scan | On the worker | Replacing bodies | Compiling | Peak MB | Error lines |
|---|---:|---:|---:|---:|---:|---:|---:|
| 1798037242652 | 76.8 | 0.04 | 0.80 | 6.67 | 2.62 | 16,384 | 127 |
| 1798037395142 | 74.8 | 0.05 | 0.75 | 7.61 | 2.61 | 15,872 | 126 |
| 1798037546821 | 85.8 | 0.04 | 0.89 | not listed | not listed | 15,257 | 126 |

The scan took 0.75 to 0.88 s before this change, with the same result: 110,915 types, 110,912 skipped, four patches moved to the main thread. There was no reference run with the change off, so these runs do not prove a shorter time to the menu. The last part of the startup report is missing from the third log; the game window was probably not visible, and that part is written when the main menu is first drawn. A later run with `RLO_VERIFY=1` (1798039560756) found no differences in the scan.

## 1.7 own setup time, 23 December 2026

`RLO_PROFILE=1` now lists the time, JIT and Harmony patches of every step in RimWorld Loading Optimizer's own constructor. Seconds in the restarted process:

| Build | Runs | Constructor | Of which Harmony | Rest | Methods scanned |
|---|---:|---:|---:|---:|---:|
| Before | 1 | 3.52 | 1.03 | 2.49 | 35,873 |
| Skip assemblies without the XPath methods in their reference table | 2 | 3.47, 3.30 | 1.66, 1.01 | 1.81, 2.29 | 16,809 |
| Also read the assembly names once | 3 | 2.94, 3.07, 2.67 | 1.03, 1.03, 1.63 | 1.92, 2.05, 1.04 | 16,809 |
| Also search the code for the exact reference token (`fe4566f8`) | 2 | 2.65, 2.92 | 1.49, 2.13 | 1.16, 0.80 | 1,306 |

All builds accelerated the same 67 methods. A run of the last build with `RLO_VERIFY=1` (1798041317028) scanned all 35,873 methods and found none that the token search missed. macOS was calculating storage use in the background and 15.7 GB of swap was in use, so the same build reached the menu anywhere from 85 to 125 s. These runs say nothing about the time to the menu.

## 6.0.0: 1.7 loading and memory, 25 December 2026

RimWorld 1.7.5041, 1,579 mods, Apple M5 Pro, 24 GB, macOS 27.2.1. One start per row, with a separate copy of the game that has all mods in its own `Mods` folder. Steam was closed and the display was off. The startup report and the extra support for fifteen other mods (off by default) were switched on in Mod Settings. Every row is a second or later start with that DLL, so caches were filled. "Memory" is the physical footprint that macOS reports 25 s after the main menu; "highest" is the footprint's peak over the whole start.

| Start | Main menu | GC pauses | Memory | Highest | Error lines |
|---|---:|---:|---:|---:|---:|
| 6.0.0 with the start file | 33.0 s | 2.8 s | 7.3 GB | 9.9 GB | 134 |
| 6.0.0 without the start file | 45.0 s | 13.2 s | 5.6 GB | 8.5 GB | 134 |
| 6.0.0, every speedup off (`RLO_ALL_OFF=1`) | 202.2 s | 29.8 s | 14.2 GB | 17.1 GB | 156 |
| 5.5.0 as released | 90.8 s | not logged | 15.3 GB | 15.3 GB | 140 |

Times move with whatever else the Mac does. Other starts of the same day with every speedup off took 171 to 220 s, 5.5.0 took 87.7 and 96.0 s, and builds of that day with the start file took 32 to 41 s. With the start file, memory at the main menu was between 5.9 and 7.3 GB. The rows with every speedup off, 5.5.0 and the first starts below were measured earlier that morning, before two small last fixes that do not affect these starts. All four starts log the same 77 different error messages; the counts differ only in stack trace lines.

### The first start

A new save folder, so the game had to convert every texture for its own texture cache and bake every atlas. The start file was in place. One start each.

| Mods | Start | Main menu | Highest |
|---:|---|---:|---:|
| 1,579 | 6.0.0 | 134.9 s | 20.0 GB |
| 1,579 | 6.0.0, without converting textures ahead | 297.4 s | 19.4 GB |
| 1,579 | 5.5.0 as released | 303.3 s | 22.1 GB |
| 1,579 | Every speedup off | 401.8 s | 21.5 GB |
| 321 | 6.0.0 | 24.3 s | 11.8 GB |
| 321 | 5.5.0 as released | 65.6 s | 17.0 GB |
| 321 | Every speedup off | 76.4 s | 18.3 GB |

"Highest" in this table is the peak resident size that the start itself logs, not the footprint. 84,757 textures were converted ahead on the large list. With 321 mods and `RLO_VERIFY=1`, all 25,970 stored textures were compared byte for byte with what the game makes itself: 0 differences.

### Checks of the same build

- `RLO_VERIFY=1`: 0 mismatches in every part, among them 38,495 searches from the patch journal, 5,544,483 searches in the content path lists, 799 textures from asset bundles and the databases of 82,207 defs. That start took 567 s.
- The same steps with every speedup on and off: record all textures at the main menu, start a map, 3,000 ticks, change 5,536 bills and 402 storage settings, save, load, 1,500 ticks, back to the main menu, record all textures again. Both runs loaded the same save. The comparisons below were made with an earlier build of the same day; the steps were repeated with this build and the speedups on, and finished without new errors.
  - Item filters of all recipes and buildings: 24,273 lines, no differences, before and after playing.
  - 98,307 of 98,353 textures show the same picture. 26 of the others are atlas pages, whose names change with every start; compared by content they are identical. 19 are menu pictures, which were compared separately at full size: all 39 are identical, at the first main menu and again after playing. One is the font page of the engine. Another 4,591 textures are only in memory with every speedup off; with the speedups on, they are loaded when something asks for them.
  - The map, buildings and colonists look the same. Grass, walking colonists and the angle of loose rocks differ, and differ just as much between two starts with every speedup off.
- 18 ways in which mods change textures after the main menu (copy, partial copy, change pixels, raw data, compress, PNG, release, mipmaps) give the same picture with the speedups on and off. One difference: `isReadable` can stay true after `Apply(…, true)`.

- The .NET runtime's background compiler aborted the game when one of its profile files (`startup-*.jitprofile`) had flipped bits, and did so again at the next start. The release build checks these files first; see the changelog.

### Windows

RimWorld 1.7.5041 through Steam, 1,580 mods, AMD Ryzen 7 5800X3D, 32 GB, GeForce RTX 5080, Windows 11. One start per row. Times and memory as logged by the mod itself.

| Start | Extra support for other mods | Main menu | GC pauses | Memory | Highest |
|---|---|---:|---:|---:|---:|
| 6.0.0 with the start file (server GC, 4 heaps) | 15 mods | 75.5 s | 6.7 s | 6.5 GB | 11.8 GB |
| 6.0.0 without the start file | 15 mods | 107.3 s | 15.6 s | 8.3 GB | 14.3 GB |
| 6.0.0 with the start file | off, as installed | 97.2 s | 12.0 s | 6.3 GB | 15.7 GB |
| 6.0.0 without the start file | off, as installed | 125.6 s | 23.8 s | 5.6 GB | 14.6 GB |
| 6.0.0, every speedup off (`RLO_ALL_OFF=1`) | off | 328.8 s | 27.6 s | 7.1 GB | 17.3 GB |
| 6.0.0, first start | off, as installed | 228.4 s | 17.3 s | 10.9 GB | 20.6 GB |

The 107.3 s start was also the first with the extra support switched on, so it still had to fill caches. The rows come from two test builds of the same day. Other starts without the start file and without the extra support took 135.9 and 141.6 s. Both rows with the start file log the same 83 kinds of error as the row with every speedup off. With only the official expansions the menu appears after 10.0 s with the start file and 10.2 s without.

Checks on this PC with the release build and the same mod list: two rounds of 15,000 ticks with saving and loading, a hard kill while loading, and flipped bits in every profile file (official expansions only) gave no crash. A dump of 129,978 lines with the fields of all defs has no differences from two starts with every speedup off, except for fields that also differ between those two starts. The dump was made after the postponed work at the main menu was done; that work waits while a dialog, such as a mod's news window, covers the menu.

Linux has not been tested with this build.

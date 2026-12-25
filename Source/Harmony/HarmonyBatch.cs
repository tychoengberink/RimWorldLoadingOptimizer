#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Verse;

namespace RimWorldLoadingOptimizer
{
    public static class HarmonyBatch
    {
        public const string Feature = "Harmony replacements in batches";
        private const string StageAssembly = "RimWorldLoadingOptimizer.Stage";
        private const string InstallCalls = "RuntimeILPatching.GetTarget:1,RuntimeILPatching.Rebuild:3,MethodBodyUpdater.PrepareMethodBody:2,RuntimeILPatching.PrepareVariants:2";

        private const string ReverseOwners = "Harmony.MethodBodyPatching.ReverseOwners.v1";
        private const string PersistentState = "Harmony.Infix.PersistentState.v1";

        private struct Earlier
        {
            public object Active;
            public object Fault;
            public bool Detached;
            public byte[] State;
        }

        private sealed class Waiting
        {
            public object Target;
            public MethodBase Original;
            public Assembly Assembly;
            public object Latest;
            public readonly List<Earlier> Before = new List<Earlier>(1);
            public Exception Failure;
        }

        private sealed class Scope
        {
            public Scope Parent;
            public Assembly Assembly;
            public bool Off;
            public bool Unpatching;
            public Exception Failure;
            public Dictionary<MethodBase, Waiting> Methods = new Dictionary<MethodBase, Waiting>();
        }

        private sealed class Paused
        {
            public Scope Scope;
        }

        [ThreadStatic] private static Scope scope;
        [ThreadStatic] private static Earlier earlier;
        [ThreadStatic] private static bool queued;

        private static readonly HashSet<string> refused = new HashSet<string>();
        private static readonly HashSet<string> provenBefore = new HashSet<string>();
        private static readonly HashSet<string> patchedBy = new HashSet<string>();
        private static readonly ConcurrentDictionary<object, Waiting> notCompiledYet = new ConcurrentDictionary<object, Waiting>();
        private static Dictionary<MethodBase, byte[]> state;
        private static object transformer, locker;
        private static FieldInfo original, active, offered, applied, fault, detached, broken, rebasing, inputChanged;
        private static Func<object, MethodBase[], Exception[]> rebuild;
        private static MethodInfo rebuildOne;
        private static Action<MethodBase> prepare;
        private static Func<string> status;
        private static bool installed;
        private static int batches, methods, superseded, takenOver, largest, failures, early;
        private static long replaceTicks, prepareTicks;
        private static BlockingCollection<Waiting> behind;
        private static readonly List<Thread> compilers = new List<Thread>();
        private static int compiledBehind, outdated;

        private static string RefusedFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "harmony-batch-off.txt");

        private static string ProvenFile => Path.Combine(GenFilePaths.SaveDataFolderPath, "RimWorldLoadingOptimizer", "harmony-batch-proven.txt");

        public static void Install(Harmony harmony)
        {
            var host = AccessTools.TypeByName("HarmonyMod.RuntimeILPatching");
            var target = host?.GetNestedType("Target", BindingFlags.NonPublic);
            var stage = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == StageAssembly)?.GetType("RimWorldLoadingOptimizer.BatchStage");
            var bodies = typeof(Harmony).Assembly.GetType("HarmonyLib.MethodBodyPatching");
            var shared = typeof(Harmony).Assembly.GetType("HarmonyLib.HarmonySharedState");
            var install = host == null ? null : AccessTools.DeclaredMethod(host, "Install");
            rebuildOne = host == null ? null : AccessTools.DeclaredMethod(host, "Rebuild");
            FieldInfo F(string name) => target?.GetField(name, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            original = F("Original");
            active = F("Active");
            offered = F("Offered");
            applied = F("Applied");
            fault = F("Fault");
            detached = F("Detached");
            broken = F("Broken");
            rebasing = F("Rebasing");
            inputChanged = F("InputChanged");
            transformer = host == null ? null : AccessTools.DeclaredField(host, "transformer")?.GetValue(null);
            locker = bodies == null ? null : AccessTools.Property(bodies, "ProtocolLock")?.GetValue(null);
            state = shared == null ? null : AccessTools.Field(shared, "state")?.GetValue(null) as Dictionary<MethodBase, byte[]>;
            var scopes = new[]
            {
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.PatchAll), new[] { typeof(Assembly) }),
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.PatchAllUncategorized), new[] { typeof(Assembly) }),
                AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.PatchCategory), new[] { typeof(Assembly), typeof(string) }),
                AccessTools.DeclaredMethod(typeof(PatchClassProcessor), nameof(PatchClassProcessor.Patch)),
            };
            var functions = typeof(Harmony).Assembly.GetType("HarmonyLib.PatchFunctions");
            var immediate = new[]
            {
                functions == null ? null : AccessTools.DeclaredMethod(functions, "ReversePatch", new[] { typeof(HarmonyMethod), typeof(MethodBase), typeof(MethodInfo) }),
                AccessTools.DeclaredMethod(typeof(PatchProcessor), nameof(PatchProcessor.Unpatch), new[] { typeof(HarmonyPatchType), typeof(string) }),
                AccessTools.DeclaredMethod(typeof(PatchProcessor), nameof(PatchProcessor.Unpatch), new[] { typeof(MethodInfo) }),
                AccessTools.DeclaredMethod(typeof(PatchClassProcessor), nameof(PatchClassProcessor.Unpatch)),
            };
            if (new object[] { install, rebuildOne, original, active, offered, applied, fault, detached, broken, rebasing, inputChanged, transformer, locker, state, stage?.GetMethod("Rebuild"), stage?.GetMethod("Prepare") }.Any(x => x == null) || scopes.Concat(immediate).Any(m => m == null))
            {
                VersionCheck.Skip(Feature, stage == null ? $"{StageAssembly}.dll is missing or older" : "a Harmony method it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, install, code => Counts(code) == InstallCalls, "installs a replacement the way this speedup was built around"))
            {
                return;
            }
            rebuild = (Func<object, MethodBase[], Exception[]>)Delegate.CreateDelegate(typeof(Func<object, MethodBase[], Exception[]>), stage.GetMethod("Rebuild"));
            prepare = (Action<MethodBase>)Delegate.CreateDelegate(typeof(Action<MethodBase>), stage.GetMethod("Prepare"));
            var statusMethod = AccessTools.TypeByName("HarmonyMod.RuntimeILProvider")?.GetMethod("GetStatus");
            status = statusMethod == null ? null : (Func<string>)Delegate.CreateDelegate(typeof(Func<string>), statusMethod);
            if (File.Exists(RefusedFile))
            {
                refused.UnionWith(File.ReadAllLines(RefusedFile));
            }
            HarmonyMethod H(string name, int priority) => new HarmonyMethod(typeof(HarmonyBatch), name) { priority = priority };
            harmony.InstallPatch(install, transpiler: H(nameof(InstallTranspiler), Priority.Last));
            foreach (var method in scopes)
            {
                var processor = method.DeclaringType == typeof(PatchClassProcessor);
                harmony.InstallPatch(method, prefix: H(processor ? nameof(EnterClass) : nameof(Enter), Priority.First),
                    finalizer: H(processor ? nameof(LeaveClass) : nameof(Leave), Priority.Last));
            }
            foreach (var method in immediate)
            {
                harmony.InstallPatch(method, prefix: H(nameof(Suspend), Priority.First), finalizer: H(nameof(Resume), Priority.Last));
            }
            var unpatchCategory = AccessTools.DeclaredMethod(typeof(Harmony), nameof(Harmony.UnpatchCategory), new[] { typeof(Assembly), typeof(string) });
            if (unpatchCategory != null)
            {
                harmony.InstallPatch(unpatchCategory, prefix: H(nameof(EnterUnpatch), Priority.First), finalizer: H(nameof(Leave), Priority.Last));
            }
            installed = true;
            var proven = !DevSwitches.NoCompileBehind && File.Exists(ProvenFile) ? File.ReadAllLines(ProvenFile) : Array.Empty<string>();
            if (proven.Length > 0 && proven[0] == ModClassProgress.ModList())
            {
                provenBefore.UnionWith(proven);
                behind = new BlockingCollection<Waiting>();
                for (var i = 0; i < Math.Clamp(Environment.ProcessorCount / 4, 1, 4); i++)
                {
                    var compiler = new Thread(CompileBehind) { IsBackground = true, Name = "RLO patch compiler" };
                    compilers.Add(compiler);
                    compiler.Start(behind);
                }
            }
            MainMenu.Then(Finish);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        private static string Counts(List<CodeInstruction> code) =>
            string.Join(",", VersionCheck.Called(code).Where(m => m != null && (m.DeclaringType?.Name == "RuntimeILPatching" || m.DeclaringType?.Name == "MethodBodyUpdater"))
                .Select(m => $"{m.DeclaringType.Name}.{m.Name}").Where(n => InstallCalls.Contains(n + ":")).GroupBy(n => n).Select(g => $"{g.Key}:{g.Count()}"));

        public static IEnumerable<CodeInstruction> InstallTranspiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
        {
            int rebuilds = 0, prepares = 0;
            foreach (var instruction in instructions)
            {
                var called = instruction.opcode == OpCodes.Call ? instruction.operand as MethodInfo : null;
                if (called?.Name == "GetTarget")
                {
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Dup);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(HarmonyBatch), nameof(Remember)));
                    continue;
                }
                if (called?.Name == "Rebuild" && called.DeclaringType.Name == "RuntimeILPatching" && ++rebuilds == 2)
                {
                    var types = called.GetParameters().Select(p => generator.DeclareLocal(p.ParameterType)).ToArray();
                    var done = generator.DefineLabel();
                    yield return new CodeInstruction(OpCodes.Stloc, types[1]).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(OpCodes.Stloc, types[0]);
                    yield return new CodeInstruction(OpCodes.Ldloc, types[0]);
                    yield return new CodeInstruction(OpCodes.Ldloc, types[1]);
                    yield return new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(HarmonyBatch), nameof(Queue)));
                    yield return new CodeInstruction(OpCodes.Brtrue, done);
                    yield return new CodeInstruction(OpCodes.Ldloc, types[0]);
                    yield return new CodeInstruction(OpCodes.Ldloc, types[1]);
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Nop).WithLabels(done);
                    continue;
                }
                if (called?.Name == "PrepareMethodBody" && ++prepares == 1)
                {
                    instruction.operand = AccessTools.Method(typeof(HarmonyBatch), nameof(PrepareUnlessQueued));
                }
                yield return instruction;
            }
        }

        [Hook]
        public static void Enter(Assembly assembly, out bool __state)
        {
            Open(assembly);
            __state = true;
        }

        [Hook]
        public static void EnterUnpatch(Assembly assembly, out bool __state)
        {
            Enter(assembly, out __state);
            scope.Unpatching = true;
        }

        [Hook]
        public static void EnterClass(Type ___containerType, Dictionary<Type, MethodInfo> ___auxilaryMethods, out object __state)
        {
            __state = null;
            var cleansUp = ___auxilaryMethods != null && ___auxilaryMethods.ContainsKey(typeof(HarmonyCleanup));
            if (scope == null)
            {
                if (!cleansUp)
                {
                    Open(___containerType.Assembly);
                    __state = scope;
                }
                return;
            }
            if (___auxilaryMethods != null && ___auxilaryMethods.Count > 0)
            {
                early++;
                Flush(scope);
                if (scope.Failure != null)
                {
                    throw scope.Failure;
                }
            }
            if (cleansUp)
            {
                __state = new Paused { Scope = scope };
                scope = null;
            }
        }

        [Hook]
        public static Exception Leave(bool __state, Exception __exception) => __state ? Close(__exception) : __exception;

        [Hook]
        public static Exception LeaveClass(object __state, Exception __exception)
        {
            if (__state is Paused paused)
            {
                scope = paused.Scope;
                return __exception;
            }
            return __state != null ? Close(__exception) : __exception;
        }

        [Hook]
        public static void Suspend(out object __state)
        {
            __state = scope;
            if (scope?.Unpatching != true)
            {
                scope = null;
            }
        }

        [Hook]
        public static void Resume(object __state) => scope = (Scope)__state;

        private static void Open(Assembly assembly)
        {
            if (scope != null)
            {
                Flush(scope);
            }
            scope = new Scope { Parent = scope, Assembly = assembly, Off = refused.Contains(Name(assembly)) };
        }

        private static Exception Close(Exception exception)
        {
            var current = scope;
            if (current == null)
            {
                return exception;
            }
            scope = null;
            try
            {
                Flush(current);
            }
            finally
            {
                scope = current.Parent;
            }
            return exception ?? current.Failure;
        }

        public static void Run(Assembly assembly, Action install)
        {
            if (!installed)
            {
                install();
                return;
            }
            Open(assembly);
            Exception failure = null;
            try
            {
                install();
            }
            finally
            {
                failure = Close(null);
            }
            if (failure != null)
            {
                throw failure;
            }
        }

        public static void Remember(object target)
        {
            queued = false;
            if (scope != null)
            {
                earlier = new Earlier { Active = active.GetValue(target), Fault = fault.GetValue(target), Detached = (bool)detached.GetValue(target) };
            }
        }

        public static bool Queue(object target, object generation)
        {
            var current = scope;
            if (current == null || current.Off || Harmony.DEBUG || (bool)rebasing.GetValue(target))
            {
                return false;
            }
            var method = (MethodBase)original.GetValue(target);
            if (method.IsGenericMethod || method.ContainsGenericParameters || method.DeclaringType != null && method.DeclaringType.IsGenericType
                || (AppDomain.CurrentDomain.GetData(ReverseOwners) as Dictionary<MethodBase, object>)?.ContainsKey(method) == true
                || ((AppDomain.CurrentDomain.GetData(PersistentState) as object[])?[7] as Dictionary<MethodBase, MethodBase>)?.ContainsKey(method) == true)
            {
                return false;
            }
            lock (state)
            {
                state.TryGetValue(method, out earlier.State);
            }
            if (current.Methods.TryGetValue(method, out var entry) && entry.Latest == earlier.Active)
            {
                superseded++;
            }
            else
            {
                current.Methods[method] = entry = new Waiting { Target = target, Original = method, Assembly = current.Assembly };
                if (earlier.Active != null && notCompiledYet.TryGetValue(earlier.Active, out var under))
                {
                    entry.Before.AddRange(under.Before);
                }
            }
            entry.Before.Add(earlier);
            entry.Latest = generation;
            earlier = default;
            queued = true;
            return true;
        }

        public static void PrepareUnlessQueued(MethodBase method)
        {
            if (!queued)
            {
                prepare(method);
            }
        }

        private static void Flush(Scope current)
        {
            if (current.Methods.Count == 0)
            {
                return;
            }
            var pending = current.Methods;
            current.Methods = new Dictionary<MethodBase, Waiting>();
            var start = Stopwatch.GetTimestamp();
            Waiting[] waiting;
            var nested = Monitor.IsEntered(locker);
            lock (locker)
            {
                waiting = pending.Values.Where(Ours).ToArray();
                foreach (var entry in waiting)
                {
                    offered.SetValue(entry.Target, null);
                }
                Exception[] results = null;
                try
                {
                    results = rebuild(transformer, waiting.Select(w => w.Original).ToArray());
                }
                catch (Exception e)
                {
                    RLOLog.Detail($"{Feature}: the runtime refused a batch of {waiting.Length} methods ({e.GetType().Name}: {e.Message}); each one is installed on its own");
                }
                for (var i = 0; i < waiting.Length; i++)
                {
                    var target = waiting[i].Target;
                    if (results == null)
                    {
                        waiting[i].Failure = Rebuild(target, waiting[i].Latest);
                    }
                    else if (results[i] != null)
                    {
                        waiting[i].Failure = results[i];
                    }
                    else if (offered.GetValue(target) != waiting[i].Latest || !(bool)applied.GetValue(target))
                    {
                        waiting[i].Failure = new InvalidOperationException("Harmony's runtime stage did not accept this generation: " + waiting[i].Original, fault.GetValue(target) as Exception);
                    }
                }
            }
            var replaced = Stopwatch.GetTimestamp();
            var by = Name(current.Assembly);
            var queue = provenBefore.Contains(by) ? behind : null;
            if (queue != null)
            {
                foreach (var entry in waiting.Where(w => w.Failure == null))
                {
                    try
                    {
                        notCompiledYet[entry.Latest] = entry;
                        queue.Add(entry);
                    }
                    catch (InvalidOperationException)
                    {
                        notCompiledYet.TryRemove(entry.Latest, out _);
                        Compile(entry);
                    }
                }
            }
            else if (nested || waiting.Length < 8)
            {
                foreach (var entry in waiting)
                {
                    Compile(entry);
                }
            }
            else
            {
                Parallel.ForEach(waiting, new ParallelOptions { MaxDegreeOfParallelism = Math.Min(4, Environment.ProcessorCount) }, Compile);
            }
            lock (locker)
            {
                replaceTicks += replaced - start;
                prepareTicks += Stopwatch.GetTimestamp() - replaced;
                batches++;
                patchedBy.Add(by);
                methods += waiting.Length;
                takenOver += pending.Count - waiting.Length;
                largest = Math.Max(largest, waiting.Length);
                foreach (var entry in waiting)
                {
                    if (!Ours(entry))
                    {
                        continue;
                    }
                    if (entry.Failure == null)
                    {
                        detached.SetValue(entry.Target, false);
                        fault.SetValue(entry.Target, null);
                        continue;
                    }
                    failures++;
                    Undo(entry);
                    if (current.Failure == null)
                    {
                        current.Failure = (Exception)Activator.CreateInstance(typeof(HarmonyException), BindingFlags.Instance | BindingFlags.NonPublic, null,
                            new object[] { "Patching exception in method " + entry.Original.FullDescription(), entry.Failure }, null);
                        Refuse(current.Assembly);
                    }
                }
            }
        }

        private static bool Ours(Waiting entry) => active.GetValue(entry.Target) == entry.Latest;

        private static void Compile(Waiting entry)
        {
            if (entry.Failure != null)
            {
                return;
            }
            try
            {
                prepare(entry.Original);
            }
            catch (Exception e)
            {
                entry.Failure = e;
            }
        }

        private static void CompileBehind(object queue)
        {
            foreach (var entry in ((BlockingCollection<Waiting>)queue).GetConsumingEnumerable())
            {
                if (!Ours(entry))
                {
                    notCompiledYet.TryRemove(entry.Latest, out _);
                    Interlocked.Increment(ref outdated);
                    continue;
                }
                Compile(entry);
                notCompiledYet.TryRemove(entry.Latest, out _);
                if (entry.Failure == null)
                {
                    Interlocked.Increment(ref compiledBehind);
                    continue;
                }
                lock (locker)
                {
                    if (Ours(entry))
                    {
                        failures++;
                        Undo(entry);
                        RLOLog.Error($"{Feature}: the patches of {Name(entry.Assembly)} on {entry.Original.FullDescription()} could not be compiled and are left out: {entry.Failure}");
                        Refuse(entry.Assembly);
                    }
                }
            }
        }

        private static void Finish()
        {
            var queue = behind;
            behind = null;
            queue?.CompleteAdding();
            Task.Run(WriteProven);
        }

        internal static bool Compiling => compilers.Exists(compiler => compiler.IsAlive);

        private static void WriteProven()
        {
            compilers.ForEach(compiler => compiler.Join());
            try
            {
                if (failures == 0)
                {
                    lock (locker)
                    {
                        File.WriteAllLines(ProvenFile, patchedBy.Prepend(ModClassProgress.ModList()));
                    }
                }
                else
                {
                    File.Delete(ProvenFile);
                }
            }
            catch (Exception e)
            {
                RLOLog.Detail($"{Feature}: could not remember that every patch compiled ({e.Message}); the next start waits for the compiler");
            }
        }

        private static Exception Rebuild(object target, object generation)
        {
            try
            {
                rebuildOne.Invoke(null, new[] { target, generation });
                return null;
            }
            catch (TargetInvocationException e)
            {
                return e.InnerException;
            }
        }

        private static void Undo(Waiting entry)
        {
            if ((bool)inputChanged.GetValue(entry.Target))
            {
                detached.SetValue(entry.Target, true);
                Restore(entry.Original, entry.Before[0].State);
                return;
            }
            Exception failure = null;
            for (var i = entry.Before.Count - 1; i >= 0; i--)
            {
                var before = entry.Before[i];
                active.SetValue(entry.Target, before.Active);
                failure = Rebuild(entry.Target, before.Active);
                if (failure == null)
                {
                    try
                    {
                        prepare(entry.Original);
                    }
                    catch (Exception e)
                    {
                        failure = e;
                    }
                }
                Restore(entry.Original, before.State);
                if (failure == null)
                {
                    fault.SetValue(entry.Target, before.Fault);
                    detached.SetValue(entry.Target, before.Detached);
                    return;
                }
            }
            broken.SetValue(entry.Target, true);
            fault.SetValue(entry.Target, failure);
            RLOLog.Error($"{Feature}: could not put {entry.Original.FullDescription()} back after a failed patch: {failure}");
        }

        private static void Restore(MethodBase method, byte[] bytes)
        {
            lock (state)
            {
                if (bytes == null)
                {
                    state.Remove(method);
                }
                else
                {
                    state[method] = bytes;
                }
            }
        }

        private static string Name(Assembly assembly) => $"{assembly.GetName().Name} {assembly.ManifestModule.ModuleVersionId:N}";

        private static void Refuse(Assembly assembly)
        {
            var name = Name(assembly);
            RLOLog.Detail($"{Feature}: a patch of {name} failed; its patches are installed one by one from the next start on, as Harmony does");
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(RefusedFile));
                File.AppendAllText(RefusedFile, name + Environment.NewLine);
            }
            catch (Exception)
            {
            }
        }

        private static string Stats() =>
            $"{Feature}: {methods} methods replaced in {batches} batches (largest {largest}, {early} batches closed early for a patch class with its own Prepare, TargetMethod or Cleanup), {superseded} replacements skipped because a later patch in the same batch replaced them, {takenOver} installed by someone else first; "
            + $"replacing {StartupPhaseFixes.Seconds(replaceTicks):F2} s, compiling {StartupPhaseFixes.Seconds(prepareTicks):F2} s, {Volatile.Read(ref compiledBehind)} compiled in the background and {Volatile.Read(ref outdated)} not at all because a later mod patched the method again, {failures} failed, {refused.Count} assemblies left to Harmony; state: {status?.Invoke()}";
    }
}
#endif

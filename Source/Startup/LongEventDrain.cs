#if RW17
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;
using Verse;
using ThreadState = System.Threading.ThreadState;

namespace RimWorldLoadingOptimizer
{
    public static class LongEventDrain
    {
        public const string Feature = "long events before the main menu";
        private static readonly string[] KnownOwners = { "ilyvion.loadingprogress", "LoadInBackgroundMod" };
        private const float AsyncWaitSeconds = 0.05f;

        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static readonly List<string> started = new List<string>();
        private static MethodInfo update;
        private static FieldInfo currentEvent, eventThread, eventQueue, enumerator, level, textKey, action;
        private static bool stepping, stopped, checkedPatches, interfaceSettled;
        private static int steps, frames, handedBack;
        private static object lastEvent;
        private static Queue<object> expected;

        public static int Frame => Time.frameCount + steps;

        public static void Install(Harmony harmony)
        {
            if (DevSwitches.NoEventDrain && !DevSwitches.Verify)
            {
                return;
            }
            update = AccessTools.DeclaredMethod(typeof(LongEventHandler), nameof(LongEventHandler.LongEventsUpdate));
            var asynchronous = AccessTools.DeclaredMethod(typeof(LongEventHandler), "UpdateCurrentAsynchronousEvent");
            var wait = AccessTools.PropertyGetter(typeof(LongEventHandler), nameof(LongEventHandler.ShouldWaitForEvent));
            currentEvent = AccessTools.DeclaredField(typeof(LongEventHandler), "currentEvent");
            eventThread = AccessTools.DeclaredField(typeof(LongEventHandler), "eventThread");
            eventQueue = AccessTools.DeclaredField(typeof(LongEventHandler), "eventQueue");
            var queued = currentEvent?.FieldType;
            enumerator = AccessTools.DeclaredField(queued, "eventActionEnumerator");
            level = AccessTools.DeclaredField(queued, "levelToLoad");
            textKey = AccessTools.DeclaredField(queued, "eventTextKey");
            action = AccessTools.DeclaredField(queued, "eventAction");
            if (new object[] { asynchronous, wait, eventThread, eventQueue, enumerator, level, textKey, action }.Any(m => m == null))
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, update, code => VersionCheck.CallsExactly(code,
                    "LongEventHandler.UpdateCurrentEnumeratorEvent,LongEventHandler.UpdateCurrentAsynchronousEvent,LongEventHandler.UpdateCurrentSynchronousEvent,Queue`1.get_Count,Queue`1.Dequeue,Translator.Translate,TaggedString.op_Implicit"), "runs one step of the current event and takes the next one from the queue")
                || !VersionCheck.Pattern(Feature, asynchronous, code => VersionCheck.Calls(code, AccessTools.PropertyGetter(typeof(Thread), nameof(Thread.IsAlive))) == 1, "waits for the thread of the event")
                || !VersionCheck.Pattern(Feature, AccessTools.DeclaredMethod(typeof(Root), nameof(Root.Update)), code => VersionCheck.Calls(code, update) == 1 && VersionCheck.Calls(code, wait) == 1, "skips the rest of the frame while an event runs"))
            {
                return;
            }
            harmony.InstallPatch(update, postfix: new HarmonyMethod(typeof(LongEventDrain), nameof(Postfix)) { priority = Priority.Last });
            MainMenu.UnpatchAfterStartup(update);
            MainMenu.Then(OnMainMenu);
        }

        public static void Postfix(ref bool sceneChanged)
        {
            if (stopped || MainMenu.Reached || !PlayDataLoader.Loaded || Find.UIRoot == null)
            {
                return;
            }
            if (DevSwitches.Verify)
            {
                Record();
            }
            if (!interfaceSettled)
            {
                interfaceSettled = true;
                return;
            }
            if (stepping || DevSwitches.NoEventDrain || sceneChanged || !LongEventHandler.ShouldWaitForEvent || PatchedByOthers())
            {
                return;
            }
            stepping = true;
            var before = steps;
            try
            {
                var end = After(DevSwitches.StartupFrameSeconds);
                while (!sceneChanged && Stopwatch.GetTimestamp() < end && CanStep())
                {
                    steps++;
                    LongEventHandler.LongEventsUpdate(out sceneChanged);
                }
            }
            finally
            {
                stepping = false;
                if (steps > before)
                {
                    frames++;
                }
            }
        }

        private static bool CanStep()
        {
            var current = currentEvent.GetValue(null);
            return current != null && Current.Game == null && LongEventHandler.ShouldWaitForEvent
                && enumerator.GetValue(current) == null && string.IsNullOrEmpty((string)level.GetValue(current))
                && (!(eventThread.GetValue(null) is Thread thread) || Ended(thread));
        }

        internal static bool Ended(Thread thread)
        {
            var end = After(AsyncWaitSeconds);
            while (!thread.Join(1))
            {
                if (Stopwatch.GetTimestamp() >= end || (thread.ThreadState & ThreadState.WaitSleepJoin) != 0)
                {
                    handedBack++;
                    return false;
                }
            }
            return true;
        }

        private static long After(float seconds) => Stopwatch.GetTimestamp() + (long)(seconds * Stopwatch.Frequency);

        private static bool PatchedByOthers()
        {
            if (!checkedPatches)
            {
                checkedPatches = true;
                var others = Harmony.GetPatchInfo(update)?.Owners.Where(o => o != RLOMod.HarmonyId && !KnownOwners.Any(k => o.StartsWith(k, StringComparison.OrdinalIgnoreCase))).ToArray();
                if (others?.Length > 0)
                {
                    stopped = true;
                    RLOLog.Detail($"{Feature}: one step per frame as usual, {string.Join(", ", others)} also patches {VersionCheck.Where(update)}");
                }
            }
            return stopped;
        }

        private static void Record()
        {
            var current = currentEvent.GetValue(null);
            if (expected == null)
            {
                expected = new Queue<object>(((IEnumerable)eventQueue.GetValue(null)).Cast<object>());
                if (current != null)
                {
                    expected = new Queue<object>(expected.Prepend(current));
                }
            }
            if (current == null || ReferenceEquals(current, lastEvent))
            {
                return;
            }
            lastEvent = current;
            var method = (action.GetValue(current) as Action)?.Method;
            var name = $"{textKey.GetValue(current) ?? "-"} {(method == null ? enumerator.GetValue(current)?.GetType().FullName : VersionCheck.Where(method))}";
            started.Add(name);
            if (expected.Contains(current) && !ReferenceEquals(expected.Dequeue(), current))
            {
                mismatches.Report($"{name} started before an event that was queued earlier");
            }
        }

        private static void OnMainMenu()
        {
            if (DevSwitches.Verify && !stopped)
            {
                var lost = expected?.Except(((IEnumerable)eventQueue.GetValue(null)).Cast<object>()).Count() ?? 0;
                if (lost > 0)
                {
                    mismatches.Report($"{lost} queued events were gone from the queue at the main menu without having started");
                }
                RLOLog.Detail($"{Feature}: {started.Count} events in this order, {mismatches}:\n{string.Join("\n", started)}");
            }
            RLOLog.Detail(DevSwitches.NoEventDrain
                ? $"{Feature}: one step per frame, RLO_NO_EVENT_DRAIN=1"
                : $"{Feature}: {steps} steps done within {frames} frames instead of one per frame; {handedBack} times a frame was drawn while an event was still busy on its own thread");
            expected = null;
            lastEvent = null;
        }
    }
}
#endif

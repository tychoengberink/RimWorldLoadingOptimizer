using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using Verse;

namespace RimWorldLoadingOptimizer
{
    [Hook]
    public static class MainMenu
    {
        private static readonly List<Action> actions = new List<Action>();
        private static readonly List<MethodBase> startupOnly = new List<MethodBase>();
        private static Harmony harmony;

        public static bool Reached { get; private set; }

#if RW17
        public static void Install(Harmony h) => PatchInstallation.Run(() => InstallCore(h));

        private static void InstallCore(Harmony h)
#else
        public static void Install(Harmony h)
#endif
        {
            harmony = h;
            harmony.InstallPatch(AccessTools.Method(typeof(MainMenuDrawer), nameof(MainMenuDrawer.MainMenuOnGUI)),
                prefix: new HarmonyMethod(typeof(MainMenu), nameof(Prefix)) { priority = Priority.First });
            var gameStart = new HarmonyMethod(typeof(MainMenu), nameof(GameStart));
            harmony.InstallPatch(AccessTools.Method(typeof(SavedGameLoaderNow), nameof(SavedGameLoaderNow.LoadGameFromSaveFileNow)), prefix: gameStart);
            harmony.InstallPatch(AccessTools.Method(typeof(Game), nameof(Game.InitNewGame)), prefix: gameStart);
        }

#if RW17
        internal static event Action GameStarting;
        internal static event Action Frame;
        internal static int FrameTasks => Frame?.GetInvocationList().Length ?? 0;
#endif
        public static void GameStart()
        {
            if (!Reached)
            {
                LongEventHandler.ExecuteWhenFinished(Prefix);
            }
#if RW17
            GameStarting?.Invoke();
#endif
        }

        public static void Then(Action action)
        {
            lock (actions)
            {
                actions.Add(action);
            }
        }

        public static void UnpatchAfterStartup(MethodBase method)
        {
            if (method != null)
            {
#if RW17
                // Unpatch removes all our hooks for this method in a single rebuild.
                if (startupOnly.Contains(method)) return;
#endif
                startupOnly.Add(method);
            }
        }

#if RW17
        internal static void KeepPatched(MethodBase method) => startupOnly.Remove(method);
#endif

        public static void Prefix()
        {
            Action[] pending;
            lock (actions)
            {
                if (Reached)
                {
#if RW17
                    if (UnityEngine.Event.current.type == UnityEngine.EventType.Repaint)
                    {
                        Frame?.Invoke();
                    }
#endif
                    return;
                }
                Reached = true;
                pending = actions.ToArray();
            }
            foreach (var action in pending)
            {
                try
                {
                    action();
                }
                catch (Exception e)
                {
                    RLOLog.Warning($"main menu step failed: {e}");
                }
            }
            if (DevSwitches.KeepStartupPatches)
            {
                return;
            }
            foreach (var method in startupOnly)
            {
                Unpatch(method);
            }
        }

        internal static void Unpatch(MethodBase method)
        {
            try
            {
                harmony.Unpatch(method, HarmonyPatchType.All, harmony.Id);
            }
            catch (Exception e)
            {
                RLOLog.Warning($"could not remove the startup patch on {method.DeclaringType?.FullName}.{method.Name}: {e.Message}");
            }
        }
    }
}

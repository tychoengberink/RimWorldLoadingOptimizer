using System;
using System.IO;
using System.Linq;
using System.Threading;
using Verse;
using Waylith.Utils;

namespace RimWorldLoadingOptimizer
{
    internal static class EarlyListings
    {
        private static readonly string[] folders = { "Textures/", "Sounds/", "Strings/", "AssetBundles/" };

        public static void List(long deadline)
        {
            var mods = LoadedModManager.RunningModsListForReading;
            var next = -1;
            var lastSeen = Environment.TickCount64;
            for (var i = 0; i < Math.Clamp(Environment.ProcessorCount / 3, 1, 6); i++)
            {
                new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            var index = Interlocked.Increment(ref next);
                            while (index >= mods.Count)
                            {
                                if (Environment.TickCount64 > (mods.Count == 0 ? deadline : Volatile.Read(ref lastSeen) + 1000))
                                {
                                    return;
                                }
                                Thread.Sleep(2);
                            }
                            Volatile.Write(ref lastSeen, Environment.TickCount64);
                            foreach (var folder in mods[index].foldersToLoadDescendingOrder.SelectMany(f => folders.Select(c => Path.Combine(f, c))))
                            {
                                _ = ResourceFiles.EnumerateFiles(folder, true).Count();
                            }
                        }
                    }
                    catch (Exception)
                    {
                    }
                }) { IsBackground = true, Name = "RLO early listing" }.Start();
            }
        }
    }
}

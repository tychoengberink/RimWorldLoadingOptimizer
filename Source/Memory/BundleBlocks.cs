#if RW17
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AssetsTools.NET;
using AssetsTools.NET.Extra;
using HarmonyLib;
using UnityEngine;

namespace RimWorldLoadingOptimizer
{
    internal static class BundleBlocks
    {
        private static FieldInfo reader, gate, opened, sibling, blocks, order;

        internal static bool Ready()
        {
            reader = AccessTools.DeclaredField(typeof(AssetBundle), "_reader");
            var type = reader?.FieldType;
            gate = type == null ? null : AccessTools.DeclaredField(type, "_sync");
            opened = type == null ? null : AccessTools.DeclaredField(type, "_bundle");
            sibling = type == null ? null : AccessTools.DeclaredField(type, "_linuxSibling");
            blocks = AccessTools.DeclaredField(typeof(LZ4BlockStream), "decompressedBlockMap");
            order = AccessTools.DeclaredField(typeof(LZ4BlockStream), "decompressedBlockQueue");
            if (gate != null && opened?.FieldType == typeof(BundleFileInstance) && sibling?.FieldType == type
                && blocks?.FieldType == typeof(Dictionary<int, MemoryStream>) && order?.FieldType == typeof(Queue<int>))
            {
                return true;
            }
            VersionCheck.Skip(MemoryRelease.Feature, "asset bundles are read in a different way; their unpacked blocks stay in memory");
            return false;
        }

        internal static string Release()
        {
            var count = 0;
            var bytes = 0L;
            foreach (var bundle in AssetBundle.GetAllLoadedAssetBundles())
            {
                for (var current = reader.GetValue(bundle); current != null; current = sibling.GetValue(current))
                {
                    lock (gate.GetValue(current))
                    {
                        if (((BundleFileInstance)opened.GetValue(current))?.file.DataReader?.BaseStream is not LZ4BlockStream stream || !stream.BaseStream.CanRead)
                        {
                            continue;
                        }
                        var cached = (Dictionary<int, MemoryStream>)blocks.GetValue(stream);
                        var queue = (Queue<int>)order.GetValue(stream);
                        count += cached.Count;
                        bytes += cached.Values.Sum(block => block.Length);
                        cached.Clear();
                        queue.Clear();
                    }
                }
            }
            return $"{count}, {bytes >> 20} MB";
        }
    }
}
#endif

#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using AssetsTools.NET.Texture;
using HarmonyLib;
using Verse;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using CoreTexture = Waylith.Rendering.Texture2D;
using BundleFormat = AssetsTools.NET.Texture.TextureFormat;
using Texture2D = UnityEngine.Texture2D;

namespace RimWorldLoadingOptimizer
{
    public static class TextureConversion
    {
        public const string Feature = "Convert new textures on several threads";
        private const int BlocksPerPart = 1024;
        private const int BytesPerCopy = 1 << 20;

        private delegate byte[] DecodeOriginal(byte[] data, BundleFormat format, int width, int height, bool bgra, ISwizzler swizzler);
        internal delegate void FlipBlock(Span<byte> block, int rows);
        internal delegate void FlipBlockAt(byte[] data, int offset, int rows);

        internal static FlipBlock flipBc7;
        internal static FlipBlockAt flipBc1, flipBc4;
        private delegate bool WriteCache(string path, in LoadedTextureData data, bool premultiplied);
        private delegate bool ReadCache(string path, bool premultiplied, out LoadedTextureData data);

        private const int LongestWaitMs = 15000;

        private sealed class QueuedWrite
        {
            public volatile bool Finished;
        }

        private static readonly ConcurrentDictionary<string, QueuedWrite> Ahead = new ConcurrentDictionary<string, QueuedWrite>(StringComparer.Ordinal);
        private static readonly ConditionalWeakTable<byte[][], QueuedWrite> Queued = new ConditionalWeakTable<byte[][], QueuedWrite>();
        private static BundlePixelsOnDemand.ConvertLevels convert;
        private static WriteCache write;
        private static ReadCache readCache;
        private static object writeGate;
        private static volatile bool stopped;
        private static SelfCheck flipCheck, decodeCheck, aheadCheck;
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static readonly ParallelOptions Threads = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 2) };
        private static int flipped, decoded, compared, ahead, waited;
        private static long flippedBytes, decodedBytes, flipTicks, decodeTicks;

        public static void Install(Harmony harmony)
        {
            var levels = AccessTools.TypeByName("UnityStubs.Internal.AssetBundleTextures");
            var flip = AccessTools.Method(levels, "FlipNative", new[] { typeof(byte[]), typeof(LoadedTextureFormat), typeof(int), typeof(int) });
            var decode = AccessTools.Method(levels, "Decode", new[] { typeof(byte[]), typeof(BundleFormat), typeof(int), typeof(int), typeof(bool) });
            var bc1 = AccessTools.Method(levels, "FlipBc1Block", new[] { typeof(byte[]), typeof(int), typeof(int) });
            var bc4 = AccessTools.Method(levels, "FlipBc4Block", new[] { typeof(byte[]), typeof(int), typeof(int) });
            var bc7 = AccessTools.Method(AccessTools.TypeByName("UnityStubs.Internal.Bc7BlockFlip"), "FlipRows", new[] { typeof(Span<byte>), typeof(int) });
            var original = AccessTools.Method(typeof(TextureFile), nameof(TextureFile.DecodeManagedData));
            var load = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.LoadRawTextureData), new[] { typeof(IntPtr), typeof(int) });
            if (flip == null || decode == null || bc1 == null || bc4 == null || bc7 == null || original == null || load == null)
            {
                VersionCheck.Skip(Feature, "a method it needs no longer exists");
                return;
            }
            flipBc1 = (FlipBlockAt)Delegate.CreateDelegate(typeof(FlipBlockAt), bc1);
            flipBc4 = (FlipBlockAt)Delegate.CreateDelegate(typeof(FlipBlockAt), bc4);
            flipBc7 = (FlipBlock)Delegate.CreateDelegate(typeof(FlipBlock), bc7);
            flipCheck = new SelfCheck(Feature + ", row order", VersionCheck.Code(flip, bc1, bc4, bc7), 30);
            decodeCheck = new SelfCheck(Feature + ", unpacking", VersionCheck.Code(decode, original), 10);
            var self = typeof(TextureConversion);
            harmony.InstallPatch(flip, prefix: new HarmonyMethod(self, nameof(FlipPrefix)), postfix: new HarmonyMethod(self, nameof(FlipPostfix)));
            if (VersionCheck.Pattern(Feature, decode, c => VersionCheck.Calls(c, original) == 1, "unpacks once"))
            {
                harmony.InstallPatch(decode, transpiler: new HarmonyMethod(self, nameof(DecodeTranspiler)));
            }
            harmony.InstallPatch(load, prefix: new HarmonyMethod(self, nameof(LoadPrefix)));
            InstallAhead(harmony, levels);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        private static void InstallAhead(Harmony harmony, Type levels)
        {
            var toLevels = AccessTools.Method(levels, "ConvertUnityLevels");
            var fromCache = AccessTools.Method(typeof(GpuTextureService), "TryLoadTextureFromCacheDirect");
            var toCache = AccessTools.Method(typeof(GpuTextureService), "TryWriteTextureCache");
            var store = AccessTools.TypeByName("Waylith.Rendering.TextureCacheStore");
            var gate = AccessTools.Field(store, "WriteGate");
            var later = AccessTools.Method(store, "StoreLater");
            var storeNow = AccessTools.Method(store, "Store");
            var process = AccessTools.Method(typeof(AssetPrefetcher), "Process");
            var load = AccessTools.Method(typeof(CoreTexture), nameof(CoreTexture.LoadFromTextureCache));
            var persist = AccessTools.Method(typeof(CoreTexture), nameof(CoreTexture.PersistToTextureCache));
            var raw = AccessTools.Method(typeof(Texture2D), nameof(Texture2D.LoadRawTextureData), new[] { typeof(byte[]) });
            var tryLoad = AccessTools.Method(typeof(ModDdsLoader), nameof(ModDdsLoader.TryLoadDds));
            var create = AccessTools.Method(typeof(ModDdsLoader), "CreateTexture");
            var read = AccessTools.Method(typeof(ModDdsLoader), nameof(ModDdsLoader.ReadDds));
            if (toLevels == null || fromCache == null || toCache == null || gate == null || later == null || storeNow == null || process == null || load == null || persist == null
                || raw == null || tryLoad == null || create == null || read == null)
            {
                VersionCheck.Skip(Feature + ", ahead", "a method or field it needs no longer exists");
                return;
            }
            convert = (BundlePixelsOnDemand.ConvertLevels)Delegate.CreateDelegate(typeof(BundlePixelsOnDemand.ConvertLevels), toLevels);
            write = (WriteCache)Delegate.CreateDelegate(typeof(WriteCache), toCache);
            readCache = (ReadCache)Delegate.CreateDelegate(typeof(ReadCache), fromCache);
            writeGate = gate.GetValue(null);
            aheadCheck = new SelfCheck(Feature + ", ahead", VersionCheck.Code(toLevels, fromCache, toCache, later, storeNow, process, load, persist, raw, tryLoad, create, read), 30);
            var self = typeof(TextureConversion);
            harmony.InstallPatch(storeNow, postfix: new HarmonyMethod(self, nameof(StorePostfix)));
            harmony.InstallPatch(fromCache, postfix: new HarmonyMethod(self, nameof(FromCachePostfix)));
            harmony.InstallPatch(load, prefix: new HarmonyMethod(self, nameof(LoadCachedPrefix)), postfix: new HarmonyMethod(self, nameof(LoadCachedPostfix)));
            harmony.InstallPatch(persist, prefix: new HarmonyMethod(self, nameof(PersistPrefix)));
            MainMenu.Then(Ahead.Clear);
        }

        public static void FromCachePostfix(string sourcePath, bool premultiplied, bool __result)
        {
            if (__result || premultiplied || stopped || aheadCheck.IsOff || !TextureResidency.OnDemand || !GpuTextureService.TextureCacheWrites
                || Thread.CurrentThread.Name != "AssetPrefetch" || !sourcePath.EndsWith(".dds", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            try
            {
                var file = new FileInfo(sourcePath);
                var stamp = (file.Length, file.LastWriteTimeUtc.Ticks);
                var raw = ModDdsLoader.ReadDds(sourcePath, out var width, out var height, out var format, out var mips);
                if (width <= 0 || height <= 0 || mips > TexturePixelData.CalculateMipCount(width, height))
                {
                    return;
                }
                var kept = mips;
                var pixels = convert(raw, (BundleFormat)format, width, height, ref kept, out var loaded);
                if (pixels == null || kept != mips)
                {
                    return;
                }
                var queued = new QueuedWrite();
                Queued.AddOrUpdate(pixels, queued);
                if (write(sourcePath, new LoadedTextureData(width, height, mips, loaded, pixels, false, stamp), false))
                {
                    Interlocked.Increment(ref ahead);
                    Ahead[sourcePath] = queued;
                }
            }
            catch (Exception)
            {
            }
        }

        public static void StorePostfix(byte[][] levels)
        {
            if (Queued.TryGetValue(levels, out var queued))
            {
                queued.Finished = true;
            }
        }

        private static bool Comparing => DevSwitches.Verify || aheadCheck.IsChecking || aheadCheck.IsOff;

        public static bool LoadCachedPrefix(string filePath) => Ahead.IsEmpty || !Comparing || !Ahead.ContainsKey(Path.GetFullPath(filePath));

        public static void LoadCachedPostfix(string filePath, ref CoreTexture __result)
        {
            if (Ahead.IsEmpty)
            {
                return;
            }
            var path = Path.GetFullPath(filePath);
            if (Comparing || !Ahead.TryRemove(path, out var queued) || __result != null || !Written(path, queued))
            {
                return;
            }
            __result = CoreTexture.LoadFromTextureCache(filePath);
        }

        private static bool Written(string path, QueuedWrite queued)
        {
            var started = Environment.TickCount64;
            if (!queued.Finished)
            {
                waited++;
            }
            while (!queued.Finished)
            {
                if (stopped || Environment.TickCount64 - started > LongestWaitMs)
                {
                    stopped = true;
                    return false;
                }
                lock (writeGate)
                {
                    Monitor.Wait(writeGate, 10);
                }
            }
            if (GpuTextureService.TryDescribeTexture(path, false, out _))
            {
                return true;
            }
            stopped = true;
            return false;
        }

        public static void PersistPrefix(CoreTexture __instance, string filePath)
        {
            var path = Path.GetFullPath(filePath);
            if (!Comparing || !Ahead.TryRemove(path, out var queued) || !Written(path, queued))
            {
                return;
            }
            var expected = __instance.GetLoadedTextureData();
            var same = readCache(path, false, out var stored) && stored.Width == expected.Width && stored.Height == expected.Height && stored.MipCount == expected.MipCount
                && stored.Format == expected.Format && stored.Opaque == expected.Opaque && stored.Swizzle.Equals(expected.Swizzle) && stored.Levels.Length == expected.Levels.Length
                && stored.Levels.Zip(expected.Levels, (a, b) => a.AsSpan().SequenceEqual(b)).All(equal => equal);
            Report(aheadCheck, same, $"{path} stored ahead");
        }

        public static bool FlipPrefix(byte[] level, LoadedTextureFormat format, int w, int h, ref byte[] __state)
        {
            if (flipCheck.IsOff || !CanFlip(level, format, w, h))
            {
                return true;
            }
            if (DevSwitches.Verify || flipCheck.IsChecking)
            {
                __state = (byte[])level.Clone();
                Flip(__state, format, w, h);
                return true;
            }
            var started = Stopwatch.GetTimestamp();
            Flip(level, format, w, h);
            Interlocked.Add(ref flipTicks, Stopwatch.GetTimestamp() - started);
            Interlocked.Increment(ref flipped);
            Interlocked.Add(ref flippedBytes, level.Length);
            return false;
        }

        public static void FlipPostfix(byte[] level, LoadedTextureFormat format, int w, int h, byte[] __state)
        {
            if (__state != null)
            {
                Report(flipCheck, __state.AsSpan().SequenceEqual(level), $"{format} {w}x{h} rows");
            }
        }

        private static void Report(SelfCheck check, bool same, string what)
        {
            Interlocked.Increment(ref compared);
            check.Report(same, what);
            if (!same)
            {
                mismatches.Report(what);
            }
        }

        internal static int BlockBytes(LoadedTextureFormat format)
        {
            switch (format)
            {
                case LoadedTextureFormat.Dxt1:
                case LoadedTextureFormat.Bc4:
                    return 8;
                case LoadedTextureFormat.Dxt5:
                case LoadedTextureFormat.Bc5:
                case LoadedTextureFormat.Bc7:
                    return 16;
                default:
                    return 0;
            }
        }

        internal static bool CanFlip(byte[] level, LoadedTextureFormat format, int width, int height)
        {
            var size = BlockBytes(format);
            var blocks = (long)((width + 3) / 4) * ((height + 3) / 4);
            return size != 0 && height >= 4 && blocks >= 2 * BlocksPerPart && level != null && level.Length == blocks * size;
        }

        internal static void Flip(byte[] level, LoadedTextureFormat format, int width, int height)
        {
            var size = BlockBytes(format);
            var row = (width + 3) / 4 * size;
            var rows = (height + 3) / 4;
            var perPart = Math.Max(1, BlocksPerPart * size / row);
            var half = (rows + 1) / 2;
            Parallel.For(0, (half + perPart - 1) / perPart, Threads, part =>
            {
                var spare = new byte[row];
                for (var top = part * perPart; top < Math.Min(half, (part + 1) * perPart); top++)
                {
                    var bottom = rows - 1 - top;
                    if (top != bottom)
                    {
                        Buffer.BlockCopy(level, top * row, spare, 0, row);
                        Buffer.BlockCopy(level, bottom * row, level, top * row, row);
                        Buffer.BlockCopy(spare, 0, level, bottom * row, row);
                        FlipBlocks(level, format, size, bottom * row, row);
                    }
                    FlipBlocks(level, format, size, top * row, row);
                }
            });
        }

        private static void FlipBlocks(byte[] level, LoadedTextureFormat format, int size, int start, int length)
        {
            for (var i = start; i < start + length; i += size)
            {
                switch (format)
                {
                    case LoadedTextureFormat.Dxt1:
                        flipBc1(level, i, 4);
                        break;
                    case LoadedTextureFormat.Bc4:
                        flipBc4(level, i, 4);
                        break;
                    case LoadedTextureFormat.Dxt5:
                        flipBc4(level, i, 4);
                        flipBc1(level, i + 8, 4);
                        break;
                    case LoadedTextureFormat.Bc5:
                        flipBc4(level, i, 4);
                        flipBc4(level, i + 8, 4);
                        break;
                    case LoadedTextureFormat.Bc7:
                        flipBc7(level.AsSpan(i, size), 4);
                        break;
                }
            }
        }

        public static IEnumerable<CodeInstruction> DecodeTranspiler(IEnumerable<CodeInstruction> code) =>
            IlScan.Replace(code, AccessTools.Method(typeof(TextureFile), nameof(TextureFile.DecodeManagedData)), AccessTools.Method(typeof(TextureConversion), nameof(Decode)));

        public static byte[] Decode(byte[] data, BundleFormat format, int width, int height, bool bgra, ISwizzler swizzler)
        {
            DecodeOriginal original = TextureFile.DecodeManagedData;
            if (decodeCheck.IsOff || swizzler != null || !CanDecode(data, format, width, height))
            {
                return original(data, format, width, height, bgra, swizzler);
            }
            if (DevSwitches.Verify || decodeCheck.IsChecking)
            {
                var expected = original(data, format, width, height, bgra, null);
                Report(decodeCheck, expected != null && expected.AsSpan().SequenceEqual(DecodeParts(data, format, width, height, bgra)), $"{format} {width}x{height} pixels");
                return expected;
            }
            var started = Stopwatch.GetTimestamp();
            var result = DecodeParts(data, format, width, height, bgra);
            Interlocked.Add(ref decodeTicks, Stopwatch.GetTimestamp() - started);
            Interlocked.Increment(ref decoded);
            Interlocked.Add(ref decodedBytes, data.Length);
            return result ?? original(data, format, width, height, bgra, null);
        }

        private static int BlockBytes(BundleFormat format) =>
            format == BundleFormat.DXT1 || format == BundleFormat.BC4 ? 8
            : format == BundleFormat.DXT5 || format == BundleFormat.BC5 || format == BundleFormat.BC7 ? 16 : 0;

        internal static bool CanDecode(byte[] data, BundleFormat format, int width, int height)
        {
            var size = BlockBytes(format);
            var blocks = (long)(width / 4) * (height / 4);
            return size != 0 && (width & 3) == 0 && (height & 3) == 0 && blocks >= 2 * BlocksPerPart && blocks * 64 < int.MaxValue
                && data != null && data.Length >= blocks * size;
        }

        internal static byte[] DecodeParts(byte[] data, BundleFormat format, int width, int height, bool bgra)
        {
            var row = width / 4 * BlockBytes(format);
            var rows = height / 4;
            var perPart = Math.Max(1, BlocksPerPart / (width / 4));
            var result = GC.AllocateUninitializedArray<byte>(width * height * 4);
            var failed = 0;
            Parallel.For(0, (rows + perPart - 1) / perPart, Threads, part =>
            {
                var first = part * perPart;
                var count = Math.Min(perPart, rows - first);
                var pixels = TextureFile.DecodeManagedData(data.AsSpan(first * row, count * row).ToArray(), format, width, count * 4, bgra);
                if (pixels == null || pixels.Length != width * count * 16)
                {
                    Volatile.Write(ref failed, 1);
                    return;
                }
                Buffer.BlockCopy(pixels, 0, result, first * width * 16, pixels.Length);
            });
            return failed == 0 ? result : null;
        }

        public static bool LoadPrefix(Texture2D __instance, IntPtr data, int size)
        {
            if (data == IntPtr.Zero || size < 2 * BytesPerCopy)
            {
                return true;
            }
            var copy = GC.AllocateUninitializedArray<byte>(size);
            Parallel.For(0, (size + BytesPerCopy - 1) / BytesPerCopy, Threads, part =>
            {
                var start = part * BytesPerCopy;
                Marshal.Copy(data + start, copy, start, Math.Min(BytesPerCopy, size - start));
            });
            __instance.LoadRawTextureData(copy);
            return false;
        }

        private static string Stats() =>
            $"{Feature}: {ahead:n0} textures put in the game's cache ahead, waited for {waited:n0}, {flipped:n0} levels turned ({flippedBytes >> 20:n0} MB, {flipTicks / (double)Stopwatch.Frequency:F2} s), {decoded:n0} levels unpacked ({decodedBytes >> 20:n0} MB, {decodeTicks / (double)Stopwatch.Frequency:F2} s), {compared:n0} compared with the original code, {mismatches}";
    }
}
#endif

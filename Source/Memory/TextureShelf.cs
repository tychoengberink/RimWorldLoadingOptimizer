#if RW17
using System;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using K4os.Compression.LZ4;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using CoreTexture = Waylith.Rendering.Texture2D;
using Texture2D = UnityEngine.Texture2D;

namespace RimWorldLoadingOptimizer
{
    public static class TextureShelf
    {
        private const long Smallest = 64 << 10;

        private static AccessTools.FieldRef<Texture2D, byte[]> rawView;
        private static FieldInfo pendingBuild;
        private static readonly MismatchLog mismatches = new MismatchLog("Packed texture copies");
        private static int serial, reads;

        internal sealed class Packed : StoredPixels
        {
            private readonly LoadedTextureData shape;
            private readonly byte[][] levels;

            public Packed(LoadedTextureData data)
            {
                shape = data with { Levels = null };
                levels = data.Levels.Select(level => LZ4Pickler.Pickle(level)).ToArray();
            }

            public long Size => levels.Sum(level => level.LongLength);

            public override bool TryRead(out LoadedTextureData data)
            {
                Interlocked.Increment(ref reads);
                data = shape with { Levels = levels.Select(level => LZ4Pickler.Unpickle(level)).ToArray() };
                return true;
            }
        }

        public static bool Ready(Harmony harmony)
        {
            var field = AccessTools.Field(typeof(Texture2D), "_rawView");
            pendingBuild = AccessTools.Field(typeof(CoreTexture), "PendingBuild");
            if (field?.FieldType != typeof(byte[]) || pendingBuild == null || !StoredTextures.Install(harmony, MemoryRelease.Feature))
            {
                return false;
            }
            rawView = AccessTools.FieldRefAccess<Texture2D, byte[]>(field);
            StartupPhaseFixes.Reports.Add(() => $"packed texture copies: {reads} unpacked again" + (DevSwitches.Verify ? $", {mismatches}" : ""));
            return true;
        }

        private static long Size(TexturePixelData pixels) => pixels.Levels.Sum(level => (long)(level?.Length ?? 0));

        private static bool Fits(Texture2D texture) =>
            texture.CoreTexture is { SourcePath: null, CacheKey: null, CpuData: { HasData: true, Depth: 1, Dirty: false } pixels } core
            && rawView(texture) == null && pendingBuild.GetValue(core) == null && !StoredTextures.WrittenByGpu(core)
            && pixels.Levels.Length == core.MipCount && pixels.MipCount == core.MipCount && pixels.Levels.All(level => level != null) && Size(pixels) >= Smallest;

        public static string Release()
        {
            var textures = UnityEngine.Resources.FindObjectsOfTypeAll<Texture2D>().Where(Fits).Select(texture => texture.CoreTexture).Distinct().ToArray();
            var packed = new Packed[textures.Length];
            Parallel.For(0, textures.Length, i => packed[i] = new Packed(textures[i].CpuData.ToLoadedTextureData()));
            long before = 0, after = 0;
            var count = 0;
            for (var i = 0; i < textures.Length; i++)
            {
                var pixels = textures[i].CpuData;
                var size = Size(pixels);
                if (packed[i].Size > size / 2 || pixels.Dirty || DevSwitches.Verify && !Same(textures[i], packed[i]))
                {
                    continue;
                }
                StoredTextures.Add(textures[i], string.Concat("packed:", (++serial).ToString()), packed[i]);
                pixels.ReleaseTracked();
                pixels.Release();
                before += size;
                after += packed[i].Size;
                count++;
            }
            return $"{count} of {textures.Length}, {before >> 20} -> {after >> 20} MB";
        }

        private static bool Same(CoreTexture texture, Packed packed)
        {
            var expected = texture.CpuData.ToLoadedTextureData();
            var same = packed.TryRead(out var data) && data with { Levels = null } == expected with { Levels = null } && data.Levels.Length == expected.Levels.Length
                && Enumerable.Range(0, data.Levels.Length).All(i => data.Levels[i].AsSpan().SequenceEqual(expected.Levels[i]));
            if (!same)
            {
                mismatches.Report($"{texture.Name} {texture.width}x{texture.height}");
            }
            return same;
        }
    }
}
#endif

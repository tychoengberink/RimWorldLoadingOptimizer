#if RW17
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AssetsTools.NET.Extra;
using AssetsTools.NET.Texture;
using HarmonyLib;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using BundleFormat = AssetsTools.NET.Texture.TextureFormat;
using CoreTexture = Waylith.Rendering.Texture2D;
using Texture2D = UnityEngine.Texture2D;

namespace RimWorldLoadingOptimizer
{
    public static class BundlePixelsOnDemand
    {
        public const string Feature = "Bundle texture pixels on demand";
        private const int Smallest = 16384;
        private const int RetryAfterMs = 5000;

        internal delegate byte[][] ConvertLevels(byte[] data, BundleFormat format, int width, int height, ref int mips, out LoadedTextureFormat loaded);
        private delegate Texture2D CreateNow(TextureFile file, byte[] data, string bundle);
        private delegate bool MapNative(BundleFormat format, out LoadedTextureFormat loaded, out UnityEngine.TextureFormat unity);
        private delegate bool Decodes(LoadedTextureFormat format, int height, int mips);
        private delegate bool LevelSize(BundleFormat format, int width, int height, out int size);

        private static readonly byte[] Later = new byte[1];
        private static readonly ConditionalWeakTable<AssetsManager, object> KeptOpen = new ConditionalWeakTable<AssetsManager, object>();

        internal static ConvertLevels convert;
        private static CreateNow createNow;
        private static MapNative mapNative;
        private static Decodes decodes;
        private static LevelSize levelSize;
        private static FieldInfo filePath, sync, manager;
        private static MethodInfo fill, create, unload;
        private static AccessTools.FieldRef<UnityEngine.Texture, bool> importedUnreadable;
        [ThreadStatic] private static Pixels next;
        private static readonly MismatchLog mismatches = new MismatchLog(Feature);
        private static int made, reads, failures;
        private static long madeBytes, readBytes;

        internal sealed class Pixels : StoredPixels
        {
            public AssetsFileInstance File;
            public TextureFile.StreamingInfo Stream;
            public BundleFormat Format;
            public LoadedTextureFormat Loaded;
            public int Width, Height, Mips;
            public object Gate;
            public string Name;
            private long retryAt;

            public override bool TryRead(out LoadedTextureData data)
            {
                data = default;
                if (Environment.TickCount64 < Volatile.Read(ref retryAt))
                {
                    return false;
                }
                try
                {
                    byte[] raw;
                    lock (Gate)
                    {
                        raw = new TextureFile { m_StreamData = Stream }.FillPictureData(File);
                    }
                    var mips = Mips;
                    LoadedTextureFormat loaded = default;
                    var levels = raw == null ? null : convert(raw, Format, Width, Height, ref mips, out loaded);
                    if (levels != null && mips == Mips && loaded == Loaded)
                    {
                        data = new LoadedTextureData(Width, Height, mips, Loaded, levels);
                        Interlocked.Increment(ref reads);
                        Interlocked.Add(ref readBytes, raw.Length);
                        return true;
                    }
                }
                catch (Exception e)
                {
                    RLOLog.Detail($"{Feature}: {Name}: {e.GetType().Name}: {e.Message}");
                }
                Volatile.Write(ref retryAt, Environment.TickCount64 + RetryAfterMs);
                Interlocked.Increment(ref failures);
                return false;
            }
        }

        internal static bool Bind()
        {
            var textures = AccessTools.TypeByName("UnityStubs.Internal.AssetBundleTextures");
            var reader = AccessTools.TypeByName("UnityStubs.Internal.AssetBundleReader");
            if (textures == null || reader == null)
            {
                return false;
            }
            create = AccessTools.Method(textures, "Create");
            fill = AccessTools.Method(typeof(TextureFile), nameof(TextureFile.FillPictureData), new[] { typeof(AssetsFileInstance) });
            unload = AccessTools.Method(typeof(AssetsManager), nameof(AssetsManager.UnloadAll));
            convert = AccessTools.MethodDelegate<ConvertLevels>(AccessTools.Method(textures, "ConvertUnityLevels"));
            createNow = AccessTools.MethodDelegate<CreateNow>(create);
            mapNative = AccessTools.MethodDelegate<MapNative>(AccessTools.Method(textures, "TryMapNative"));
            decodes = AccessTools.MethodDelegate<Decodes>(AccessTools.Method(textures, "NeedsDecode"));
            levelSize = AccessTools.MethodDelegate<LevelSize>(AccessTools.Method(textures, "TryLevelSize"));
            importedUnreadable = AccessTools.FieldRefAccess<UnityEngine.Texture, bool>("ImportedUnreadable");
            filePath = AccessTools.Field(reader, "_filePath");
            sync = AccessTools.Field(reader, "_sync");
            manager = AccessTools.Field(reader, "_manager");
            return fill != null && unload != null && filePath != null && sync != null && manager != null;
        }

        public static void Install(Harmony harmony)
        {
            var reader = AccessTools.TypeByName("UnityStubs.Internal.AssetBundleReader");
            var build = reader == null ? null : AccessTools.Method(reader, "BuildTexture");
            var dispose = reader == null ? null : AccessTools.Method(reader, "Dispose");
            bool bound;
            try
            {
                bound = Bind();
            }
            catch (Exception)
            {
                bound = false;
            }
            if (!bound)
            {
                VersionCheck.Skip(Feature, "a method or field it needs no longer exists");
                return;
            }
            if (!VersionCheck.Pattern(Feature, build, c => VersionCheck.Calls(c, fill) == 1 && VersionCheck.Calls(c, create) == 1, "reads and creates a texture once")
                || !VersionCheck.Pattern(Feature, dispose, c => VersionCheck.Calls(c, unload) == 1, "closes its files once")
                || !StoredTextures.Install(harmony, Feature))
            {
                return;
            }
            var self = typeof(BundlePixelsOnDemand);
            harmony.InstallPatch(dispose, transpiler: new HarmonyMethod(self, nameof(DisposeTranspiler)));
            harmony.InstallPatch(build, transpiler: new HarmonyMethod(self, nameof(BuildTranspiler)));
            MainMenu.Then(StoredTextures.ReleaseReadLevels);
            StartupPhaseFixes.Reports.Add(Stats);
        }

        public static IEnumerable<CodeInstruction> BuildTranspiler(IEnumerable<CodeInstruction> code)
        {
            foreach (var instruction in IlScan.Replace(code, create, AccessTools.Method(typeof(BundlePixelsOnDemand), nameof(CreateLater))))
            {
                if (instruction.Calls(fill))
                {
                    yield return CodeInstruction.LoadArgument(0).MoveLabelsFrom(instruction);
                    yield return CodeInstruction.Call(typeof(BundlePixelsOnDemand), nameof(FillLater));
                }
                else
                {
                    yield return instruction;
                }
            }
        }

        public static IEnumerable<CodeInstruction> DisposeTranspiler(IEnumerable<CodeInstruction> code) =>
            IlScan.Replace(code, unload, AccessTools.Method(typeof(BundlePixelsOnDemand), nameof(UnloadUnlessUsed)));

        public static void UnloadUnlessUsed(AssetsManager files, bool classData)
        {
            if (!KeptOpen.TryGetValue(files, out _))
            {
                files.UnloadAll(classData);
            }
        }

        public static byte[] FillLater(TextureFile file, AssetsFileInstance instance, object reader)
        {
            next = filePath.GetValue(reader) == null ? null : Describe(file, instance, sync.GetValue(reader));
            if (next == null)
            {
                return file.FillPictureData(instance);
            }
            KeptOpen.GetValue((AssetsManager)manager.GetValue(reader), _ => new object());
            return Later;
        }

        internal static Pixels Describe(TextureFile file, AssetsFileInstance instance, object gate)
        {
            var stream = file.m_StreamData;
            var format = (BundleFormat)file.m_TextureFormat;
            if (file.m_Width <= 0 || file.m_Height <= 0 || stream.size < Smallest || string.IsNullOrEmpty(stream.path) || file.pictureData?.Length > 0 || instance.parentBundle == null)
            {
                return null;
            }
            var native = mapNative(format, out var loaded, out _);
            if ((!native && format != BundleFormat.RGB24) || BundleHelper.GetDirInfo(instance.parentBundle.file, Path.GetFileName(stream.path)) == null)
            {
                return null;
            }
            var mips = 0;
            long left = stream.size;
            while (mips < Math.Max(1, file.m_MipCount) && levelSize(format, Math.Max(1, file.m_Width >> mips), Math.Max(1, file.m_Height >> mips), out var size) && size <= left)
            {
                left -= size;
                mips++;
            }
            if (mips != Math.Max(1, file.m_MipCount))
            {
                return null;
            }
            return new Pixels
            {
                File = instance,
                Stream = stream,
                Format = format,
                Loaded = native && !decodes(loaded, file.m_Height, mips) ? loaded : LoadedTextureFormat.Rgba32,
                Width = file.m_Width,
                Height = file.m_Height,
                Mips = mips,
                Gate = gate,
                Name = file.m_Name
            };
        }

        public static Texture2D CreateLater(TextureFile file, byte[] data, string bundle)
        {
            if (!ReferenceEquals(data, Later))
            {
                return createNow(file, data, bundle);
            }
            var pixels = next;
            next = null;
            var texture = new Texture2D(pixels.Width, pixels.Height, (UnityEngine.TextureFormat)pixels.Loaded, pixels.Mips, false, true);
            importedUnreadable(texture) = !file.m_IsReadable;
            pixels.Readable = file.m_IsReadable;
            StoredTextures.Add(texture.CoreTexture, string.Concat("bundle:", bundle, "/", file.m_Name), pixels);
            made++;
            madeBytes += pixels.Stream.size;
            if (DevSwitches.Verify)
            {
                Compare(file, pixels, texture, bundle);
            }
            return texture;
        }

        private static void Compare(TextureFile file, Pixels pixels, Texture2D texture, string bundle)
        {
            var expected = createNow(file, file.FillPictureData(pixels.File), bundle);
            var levels = expected.CoreTexture.CpuData.Levels;
            if (!pixels.TryRead(out var data) || data.Format != expected.CoreTexture.CpuData.Format || data.Format != texture.CoreTexture.CpuData.Format
                || expected.width != texture.width || expected.height != texture.height || expected.mipmapCount != texture.mipmapCount || expected.isReadable != texture.isReadable
                || data.Levels.Length != levels.Length || Enumerable.Range(0, levels.Length).Any(i => !data.Levels[i].AsSpan().SequenceEqual(levels[i])))
            {
                mismatches.Report($"{bundle}/{file.m_Name}");
            }
            UnityEngine.Object.Destroy(expected);
        }

        private static string Stats() =>
            $"bundle texture pixels on demand: {made} textures made without their pixels ({madeBytes / 1048576} MB in the bundles), {reads} reads since ({readBytes / 1048576} MB), {failures} failed" + (DevSwitches.Verify ? $", {mismatches}" : "");
    }
}
#endif

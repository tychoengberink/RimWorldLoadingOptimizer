#if RW17
using System;
using System.Runtime.CompilerServices;
using HarmonyLib;
using LudeonTK;
using Waylith.Graphics.Textures;
using Waylith.Rendering;
using CoreTexture = Waylith.Rendering.Texture2D;
using Texture2D = UnityEngine.Texture2D;

namespace RimWorldLoadingOptimizer
{
    internal abstract class StoredPixels
    {
        public WeakReference<CoreTexture> Texture;
        public bool Readable = true;
        public abstract bool TryRead(out LoadedTextureData data);
    }

    internal static class StoredTextures
    {
        private static readonly ConditionalWeakTable<string, StoredPixels> ByKey = new ConditionalWeakTable<string, StoredPixels>();
        private static readonly ConditionalWeakTable<CoreTexture, object> ChangedInMemory = new ConditionalWeakTable<CoreTexture, object>();
        private static Func<GpuTextureAllocation, long> lastWrite;
        private static Action<GpuTextureAllocation, long> setLastWrite;
        private static bool? installed;

        private sealed class Source : ITextureCacheSource
        {
            private readonly LoadedTextureData data;
            public Source(LoadedTextureData data) => this.data = data;
            public int Width => data.Width;
            public int Height => data.Height;
            public int MipCount => data.MipCount;
            public LoadedTextureFormat Format => data.Format;
            public bool Opaque => false;
            public TextureSwizzle Swizzle => data.Swizzle;
            public int LevelLength(int level) => data.Levels[level].Length;
            public void ReadLevel(int level, Span<byte> destination) => data.Levels[level].CopyTo(destination);
            public bool TryReadAll(out LoadedTextureData loaded)
            {
                loaded = data;
                return true;
            }
            public void Dispose()
            {
            }
        }

        public static bool Install(Harmony harmony, string feature)
        {
            if (installed == null)
            {
                PatchInstallation.Run(() => installed = Patch(harmony));
            }
            if (installed == false)
            {
                VersionCheck.Skip(feature, "a texture method it needs no longer exists");
            }
            return installed.Value;
        }

        private static bool Patch(Harmony harmony)
        {
            var open = AccessTools.Method(typeof(GpuTextureService), "TryOpenKeyedTextureCache");
            var valid = AccessTools.Method(typeof(GpuTextureService), "HasValidKeyedTextureCache");
            var upload = AccessTools.Method(typeof(CoreTexture), "UploadLevels");
            var target = AccessTools.Method(typeof(UnityEngine.Graphics), "TryGetGpuTexture");
            var moved = AccessTools.Method(typeof(GpuTextureAllocation), "InheritUse");
            var compress = AccessTools.Method(typeof(Texture2D), "Compress", new[] { typeof(bool) });
            lastWrite = AccessTools.DeclaredPropertyGetter(typeof(GpuTextureAllocation), "LastWriteFrame")?.CreateDelegate<Func<GpuTextureAllocation, long>>();
            setLastWrite = AccessTools.DeclaredPropertySetter(typeof(GpuTextureAllocation), "LastWriteFrame")?.CreateDelegate<Action<GpuTextureAllocation, long>>();
            if (open == null || valid == null || upload == null || target == null || moved == null || compress == null || lastWrite == null || setLastWrite == null)
            {
                return false;
            }
            var self = typeof(StoredTextures);
            harmony.InstallPatch(open, prefix: new HarmonyMethod(self, nameof(OpenPrefix)));
            harmony.InstallPatch(valid, prefix: new HarmonyMethod(self, nameof(ValidPrefix)));
            harmony.InstallPatch(upload, prefix: new HarmonyMethod(self, nameof(UploadPrefix)));
            harmony.InstallPatch(target, prefix: new HarmonyMethod(self, nameof(CopyTargetPrefix)));
            harmony.InstallPatch(moved, postfix: new HarmonyMethod(self, nameof(MovedPostfix)));
            harmony.InstallPatch(AccessTools.Method(typeof(GenTexture), nameof(GenTexture.GenerateMipmaps)), prefix: new HarmonyMethod(self, nameof(MipmapsPrefix)), postfix: new HarmonyMethod(self, nameof(MipmapsPostfix)));
            harmony.InstallPatch(compress, prefix: new HarmonyMethod(self, nameof(CompressPrefix)));
            return true;
        }

        public static void Add(CoreTexture texture, string key, StoredPixels pixels)
        {
            pixels.Texture = new WeakReference<CoreTexture>(texture);
            ByKey.Add(key, pixels);
            texture.CacheKey = key;
        }

        internal static bool WrittenByGpu(CoreTexture texture) => texture.GpuResource is { } gpu && lastWrite(gpu) >= 0;

        internal static bool CanComeBack(CoreTexture texture) => !WrittenByGpu(texture)
            && (texture.CacheKey != null || texture.SourcePath != null && !ChangedInMemory.TryGetValue(texture, out _));

        private static bool Ours(CoreTexture texture) => texture?.CacheKey != null && ByKey.TryGetValue(texture.CacheKey, out _);

        public static bool OpenPrefix(string cacheKey, ref ITextureCacheSource source, ref bool __result)
        {
            if (cacheKey == null || !ByKey.TryGetValue(cacheKey, out var pixels))
            {
                return true;
            }
            __result = pixels.TryRead(out var data);
            source = __result ? new Source(data) : null;
            return false;
        }

        public static bool ValidPrefix(string cacheKey, ref bool __result)
        {
            if (cacheKey == null || !ByKey.TryGetValue(cacheKey, out var pixels))
            {
                return true;
            }
            __result = !pixels.Texture.TryGetTarget(out var texture) || !WrittenByGpu(texture);
            return false;
        }

        public static void UploadPrefix(CoreTexture __instance, TextureLevelFill fill)
        {
            if (fill != null || !__instance.CpuData.Dirty)
            {
                return;
            }
            if (Ours(__instance))
            {
                __instance.CacheKey = null;
            }
            else if (__instance.SourcePath != null)
            {
                ChangedInMemory.AddOrUpdate(__instance, null);
            }
        }

        public static void CopyTargetPrefix(UnityEngine.Texture texture, bool forSource)
        {
            if (!forSource && texture is Texture2D { GpuTexture: null } target)
            {
                target.EnsureGpuResident();
            }
        }

        public static void MovedPostfix(GpuTextureAllocation __instance, GpuTextureAllocation from)
        {
            if (lastWrite(from) >= 0)
            {
                setLastWrite(__instance, lastWrite(from));
            }
        }

        public static void MipmapsPrefix(Texture2D baseTexture)
        {
            if (baseTexture?.GpuTexture == null)
            {
                baseTexture?.EnsureGpuResident();
            }
        }

        public static void MipmapsPostfix(Texture2D baseTexture) => baseTexture?.GpuTexture?.MarkWritten();

        public static void CompressPrefix(Texture2D __instance)
        {
            if (Ours(__instance.CoreTexture))
            {
                __instance.CoreTexture.EnsureCpuData();
            }
        }

        public static void ReleaseReadLevels()
        {
            foreach (var pair in ByKey)
            {
                if (!pair.Value.Readable && pair.Value.Texture.TryGetTarget(out var texture) && ReferenceEquals(texture.CacheKey, pair.Key) && texture.CpuData is { HasData: true, Dirty: false } levels)
                {
                    levels.ReleaseTracked();
                    levels.Release();
                }
            }
        }
    }
}
#endif

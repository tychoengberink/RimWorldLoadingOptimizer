#if RW17
using System;
using System.Security.Cryptography;
using System.Threading;
using Waylith.Graphics.Textures;

namespace RimWorldLoadingOptimizer
{
    public static partial class GiddyUpOffsets
    {
        private static byte[] levelBuffer;

        internal static string LevelDigest(ITextureCacheSource file, int length)
        {
            // Keep at most one scratch level during startup. Nested reads need their own buffer.
            var buffer = Interlocked.Exchange(ref levelBuffer, null);
            var reuse = length <= 4 * 1024 * 1024;
            if (reuse && (buffer == null || buffer.Length < length)) buffer = new byte[length];
            var level = reuse ? buffer.AsSpan(0, length) : new byte[length].AsSpan();
            file.ReadLevel(0, level);
            var digest = Convert.ToHexString(SHA256.HashData(level));
            if (!MainMenu.Reached) Interlocked.CompareExchange(ref levelBuffer, buffer, null);
            return digest;
        }
    }
}
#endif

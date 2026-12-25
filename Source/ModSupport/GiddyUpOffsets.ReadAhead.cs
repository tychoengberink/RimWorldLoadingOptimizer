#if RW17
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Waylith.Rendering;

namespace RimWorldLoadingOptimizer
{
    public static partial class GiddyUpOffsets
    {
        internal sealed record Level(LoadedTextureFormat Format, TextureSwizzle Swizzle, int Width, int Height, int MipCount, bool Opaque, string Digest);

        private static readonly ConcurrentDictionary<(string path, bool premultiplied), Lazy<Level>> ahead = new ConcurrentDictionary<(string, bool), Lazy<Level>>();
        private static int servedAhead;

        private static void MeasureAhead(IEnumerable<(string path, bool premultiplied)> known)
        {
            var queue = new List<Lazy<Level>>();
            foreach (var file in known)
            {
                queue.Add(ahead[file] = new Lazy<Level>(() => Measure(file.path, file.premultiplied)));
            }
            new Thread(() =>
            {
                foreach (var level in queue)
                {
                    try
                    {
                        _ = level.Value;
                    }
                    catch (Exception)
                    {
                    }
                }
            }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "RLO Giddy-Up read-ahead" }.Start();
        }

        private static Level Measured(string path, bool premultiplied)
        {
            var level = ahead.GetOrAdd((path, premultiplied), file => new Lazy<Level>(() => Measure(file.path, file.premultiplied)));
            servedAhead += level.IsValueCreated ? 1 : 0;
            return level.Value ?? Measure(path, premultiplied);
        }

        private static Level Measure(string path, bool premultiplied)
        {
            if (!open(path, premultiplied, out var file))
            {
                return null;
            }
            using (file)
            {
                var length = file.MipCount > 0 ? file.LevelLength(0) : 0;
                return length > 0 ? new Level(file.Format, file.Swizzle, file.Width, file.Height, file.MipCount, file.Opaque, LevelDigest(file, length)) : null;
            }
        }
    }
}
#endif

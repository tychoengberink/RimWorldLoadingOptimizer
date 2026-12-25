#if RW17
using System;
using System.Numerics;

namespace RimWorldLoadingOptimizer
{
    // One bit per project, in the same order as the original nested loop.
    // Quantization only excludes impossible collisions. The caller still checks exact distances.
    internal sealed class ResearchNeighbors
    {
        private const int Columns = 128, Rows = 28;
        private readonly int words;
        private readonly ulong[] columns, rows;

        internal ResearchNeighbors(int count)
        {
            words = (count + 63) / 64;
            columns = new ulong[(Columns + 2) * words];
            rows = new ulong[(Rows + 2) * words];
        }

        // Outliers share the end bins. Empty guard bins keep the neighbor reads in range.
        private static int Column(float x) => 1 + (int)Math.Clamp(x * 2, 0, Columns - 1);
        private static int Row(float y) => 1 + (int)Math.Clamp(y * 4, 0, Rows - 1);

        internal void Add(int i, float x, float y)
        {
            columns[Column(x) * words + (i >> 6)] |= 1UL << i;
            rows[Row(y) * words + (i >> 6)] |= 1UL << i;
        }

        internal void Remove(int i, float x, float y)
        {
            columns[Column(x) * words + (i >> 6)] &= ~(1UL << i);
            rows[Row(y) * words + (i >> 6)] &= ~(1UL << i);
        }

        internal int Next(int start, float x, float y)
        {
            var col = Column(x) * words;
            var row = Row(y) * words;
            var mask = ulong.MaxValue << start;
            for (var w = start >> 6; w < words; w++)
            {
                var c = col + w;
                var r = row + w;
                var near = mask & (columns[c - words] | columns[c] | columns[c + words])
                                & (rows[r - words] | rows[r] | rows[r + words]);
                if (near != 0) return (w << 6) + BitOperations.TrailingZeroCount(near);
                mask = ulong.MaxValue;
            }
            return int.MaxValue;
        }
    }
}
#endif

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>What worldgen planned for one column of a river.</summary>
    public struct Reach
    {
        public bool Present;
        /// <summary>Speed level from the slope (and gorges, steps and lake mouths), before shallows and seasons.</summary>
        public RiverTier Tier;
        /// <summary>A marked fishing pool: always slow.</summary>
        public bool Pool;
        /// <summary>The river's planned width at this column (blocks).</summary>
        public int Width;
        /// <summary>The river's flow: springs upstream (the volume that sets strength).</summary>
        public int Volume;
    }

    /// <summary>
    /// The per-chunk river map (0.8.0): one entry per river column, written by worldgen into the chunk column's mod data
    /// ("rivercurrents:reach"). Speed rules read it so a river keeps its slope-set speed after worldgen, and the Water
    /// Wheel mod can read the volume. Entry: map index (10 bits) | tier (2) | pool (1) | width (8) | volume (9).
    /// </summary>
    public static class ReachMap
    {
        public const string Key = "rivercurrents:reach";
        const int Present = 1 << 30;

        public static int Pack(int mapIndex, RiverTier tier, bool pool, int width, int volume)
        {
            int t = tier == RiverTier.Still ? (int)RiverTier.Slow : (int)tier;
            return (mapIndex & 1023) | (t << 10) | ((pool ? 1 : 0) << 12) | (GameMath.Clamp(width, 0, 255) << 13) | (GameMath.Clamp(volume, 0, 511) << 21);
        }

        public static Reach Unpack(int e)
        {
            if ((e & Present) == 0) return default;
            return new Reach
            {
                Present = true,
                Tier = (RiverTier)((e >> 10) & 3),
                Pool = ((e >> 12) & 1) != 0,
                Width = (e >> 13) & 255,
                Volume = (e >> 21) & 511
            };
        }

        public static byte[] ToBytes(List<int> entries)
        {
            var b = new byte[entries.Count * 4];
            Buffer.BlockCopy(entries.ToArray(), 0, b, 0, b.Length);
            return b;
        }

        // Decoded maps by chunk column: 1024 entries, 0 = no river planned there. Worldgen data never changes after the
        // chunk is made, so the cache only needs a size cap.
        static readonly ConcurrentDictionary<long, int[]> cache = new ConcurrentDictionary<long, int[]>(KeyComparer.Instance);
        static readonly int[] Empty = new int[0];

        public static void Clear() => cache.Clear();

        public static Reach At(IBlockAccessor ba, BlockPos pos)
        {
            const int cs = GlobalConstants.ChunkSize;
            int cx = pos.X / cs, cz = pos.Z / cs;
            long key = ((long)cx << 32) ^ (uint)cz;
            if (!cache.TryGetValue(key, out int[] map))
            {
                var mc = ba.GetMapChunk(cx, cz);
                if (mc == null) return default;   // not loaded: don't remember "nothing"
                map = Empty;
                byte[] b = mc.GetModdata(Key);
                if (b != null && b.Length >= 4)
                {
                    map = new int[cs * cs];
                    var a = new int[b.Length / 4];
                    Buffer.BlockCopy(b, 0, a, 0, a.Length * 4);
                    foreach (int e in a) map[e & 1023] = e | Present;
                }
                if (cache.Count > 8192) cache.Clear();
                cache[key] = map;
            }
            if (map.Length == 0) return default;
            return Unpack(map[(pos.Z % cs) * cs + pos.X % cs]);
        }
    }
}

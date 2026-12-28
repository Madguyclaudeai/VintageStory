using System;
using System.Collections.Generic;
using OverhaulCore.Routing;
using TerrainOverhaul.Valleys;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// How high groundwater stands. It follows the land, but flatter: it starts from the lowest ground around, climbs a third
    /// of the way up to the land's average height, and lies deeper the drier the climate. So it is close to the surface in
    /// wet lowlands, deep under mountains and deserts, and comes out at the foot of hills.
    /// It depends only on the planned land and the seed, so every chunk agrees.
    /// </summary>
    public class WaterTable
    {
        const int Cell = 128;
        /// <summary>The land's lowest ground is looked for this many cells away.</summary>
        const int LowReach = 2;
        /// <summary>How far the water climbs under higher land.</summary>
        const float Climb = 0.35f;

        struct Around { public float Low, Mean; }

        readonly IRoutingTerrain terrain;
        readonly TerrainOverhaulConfig config;
        readonly NormalizedSimplexNoise depthNoise;
        readonly Dictionary<long, float> heights = new Dictionary<long, float>(PlaceKeys.Comparer);
        readonly Dictionary<long, Around> cells = new Dictionary<long, Around>(PlaceKeys.Comparer);
        readonly object sync = new object();

        public WaterTable(IRoutingTerrain terrain, TerrainOverhaulConfig config, long seed)
        {
            this.terrain = terrain;
            this.config = config;
            depthNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 700.0, 0.5, seed + 51220);
        }

        /// <summary>
        /// Height of the groundwater, before any lake or river nearby raises it. It may lie above the ground; there the
        /// ground is wet, but only springs and lakes show water.
        /// </summary>
        public float Natural(int x, int z)
        {
            double gx = x / (double)Cell, gz = z / (double)Cell;
            int i = (int)Math.Floor(gx), j = (int)Math.Floor(gz);
            float fx = (float)(gx - i), fz = (float)(gz - j);
            Around a, b, c, d;
            lock (sync) { a = At(i, j); b = At(i + 1, j); c = At(i, j + 1); d = At(i + 1, j + 1); }
            float low = GameMath.BiLerp(a.Low, b.Low, c.Low, d.Low, fx, fz), mean = GameMath.BiLerp(a.Mean, b.Mean, c.Mean, d.Mean, fx, fz);
            return low + Climb * (mean - low) - Depth(x, z);
        }

        /// <summary>How far the climate keeps the water below the land: 2 blocks in rain forest, some 30 in deserts.</summary>
        float Depth(int x, int z)
        {
            float hot = ValleyClimate.Smooth(-5, 20, terrain.Temperature(x, z));
            // 1 is a climate that keeps lakes filled by rain alone.
            float wet = terrain.Rain(x, z) / (Math.Max(0.05f, config.LakeRainfall) * 255 * (0.55f + 0.45f * hot));
            float dry = GameMath.Clamp(1.1f - wet, 0, 1);
            return 2 + 34 * dry * dry * (0.4f + 1.2f * (float)depthNoise.Noise(x, z)) + 5 * dry;
        }

        Around At(int i, int j)
        {
            long key = RiverPlanner.Key(i, j);
            if (cells.TryGetValue(key, out var a)) return a;
            float low = float.MaxValue, mean = 0;
            for (int dj = -LowReach; dj <= LowReach; dj++)
                for (int di = -LowReach; di <= LowReach; di++)
                {
                    float h = Ground(i + di, j + dj);
                    low = Math.Min(low, h);
                    if (Math.Abs(di) <= 1 && Math.Abs(dj) <= 1) mean += h * (2 - Math.Abs(di)) * (2 - Math.Abs(dj));
                }
            a = new Around { Low = low, Mean = mean / 16 };
            if (cells.Count > 100000) cells.Clear();
            return cells[key] = a;
        }

        float Ground(int i, int j)
        {
            long key = RiverPlanner.Key(i, j);
            if (heights.TryGetValue(key, out float h)) return h;
            if (heights.Count > 200000) heights.Clear();
            return heights[key] = Math.Max(terrain.SeaLevel, terrain.Height(Math.Max(0, i * Cell), Math.Max(0, j * Cell)));
        }
    }
}

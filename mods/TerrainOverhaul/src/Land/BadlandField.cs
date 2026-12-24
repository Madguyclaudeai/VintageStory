using System;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Badlands: soft layered rock in dry country, cut into a dense net of sharp ridges and gullies with flat pans between.
    /// Here and there a flat piece of the old surface is left on top.
    /// It depends only on position and seed, so the river planner sees it too.
    /// </summary>
    public class BadlandField : IGroundShaper
    {
        readonly RangeMap ranges;
        readonly LandNoise bend, ridges, ribs, tall, dip;
        readonly SlopeStripes stripes;
        readonly uint[] beds = new uint[64];
        readonly int sea;
        readonly float height, scale;

        /// <summary>What is left of the game's highest hills in badlands.</summary>
        const float LowHills = 7;

        public BadlandField(RangeMap ranges, long seed, int sea, int mapSizeY)
        {
            this.ranges = ranges;
            this.sea = sea;
            height = mapSizeY * 0.955f - sea;
            // Higher badlands are wider too, or their slopes would become walls.
            scale = Math.Max(1, (float)Math.Pow(height / 135, 0.7));
            bend = new LandNoise(seed, 341); ridges = new LandNoise(seed, 342); ribs = new LandNoise(seed, 343);
            stripes = new SlopeStripes(new LandNoise(seed, 344)); tall = new LandNoise(seed, 345); dip = new LandNoise(seed, 346);
            for (int i = 0; i < beds.Length; i++) beds[i] = dip.Hash(i, 977);
        }

        public float Shape(int x, int z, float ground)
        {
            float near = Smooth(0.05f, 0.4f, ranges.At(x, z).Badland);
            if (near <= 0) return ground;
            float own = ground - (sea + 4);
            if (own > 0) own += (LowHills * (1 - (float)Math.Exp(-own / 45)) - own) * near;
            return sea + 4 + own + Rise(x, z, out _);
        }

        /// <summary>How far the ridges stand above the pans here; 0 outside badlands.</summary>
        /// <param name="cap">True on the flat remains of the old surface.</param>
        public float Rise(int x, int z, out bool cap)
        {
            cap = false;
            float near = Smooth(0.2f, 0.75f, ranges.At(x, z).Badland);
            if (near <= 0) return 0;
            float full = height * (0.23f + 0.08f * tall.Fbm(x / 1700.0, z / 1700.0, 2)) * near;
            const float d = 3;
            float h = Hills(x, z);
            float gx = (Hills(x + d, z) - h) * full / d, gz = (Hills(x, z + d) - h) * full / d;
            h *= full;
            // Ribs and gullies straight down every slope, then finer ones down the sides of those.
            float cell = 46 * scale, amp = 8;
            for (int o = 0; o < 2; o++)
            {
                float slope = (float)Math.Sqrt(gx * gx + gz * gz);
                if (slope < 0.02f) break;
                stripes.At(x / (double)cell, z / (double)cell, -gz / slope, gx / slope, o, out float cos, out float sin);
                // A sharp crest and a sharp gully instead of a round wave.
                float tent = 0.6366f * (float)Math.Asin(Math.Clamp(cos, -1, 1));
                float a = amp * Smooth(0.05f, 0.5f, slope);
                h += a * (tent - 0.2f);
                float push = -Math.Sign(sin) * a * 4 * 1.25f / cell, ax = gx / slope;
                gx += push * (-gz / slope);
                gz += push * ax;
                cell *= 0.42f; amp *= 0.42f;
            }
            cap = h > full;
            return Math.Clamp(h, 0, full);
        }

        /// <summary>The hills without their gullies: 0 in the pans, 1 and more where the old surface is left.</summary>
        float Hills(double x, double z)
        {
            x /= scale; z /= scale;
            double bx = x + 22 * bend.Fbm(x / 80, z / 80, 2), bz = z + 22 * bend.Fbm(x / 80 + 70, z / 80 + 70, 2);
            float a = ridges.Ridge(bx / 190, bz / 190, 0.02f), b = ribs.Ridge(bx / 84, bz / 84, 0.02f);
            float m = 0.75f * a + 0.42f * b * (0.35f + 0.65f * a);
            float t = (m - 0.33f) / 0.67f;
            return t <= 0 ? 0 : t < 0.15f ? t * t / 0.3f : t - 0.075f;
        }

        /// <summary>
        /// Which layer of rock shows at a height: 0, 1 or 2. The same layers run level through all badlands, a few blocks
        /// thick, and dip gently.
        /// </summary>
        public int Bed(int x, int y, int z)
        {
            float level = y - sea + 200 + 7 * dip.Fbm(x / 700.0, z / 700.0, 2);
            // Beds are 2 to 6 blocks: each pair of slots of 4 is split at its own height.
            int slot = (int)Math.Floor(level / 8);
            uint h = beds[slot & 63];
            float split = 2 + (h & 15) / 15f * 4;
            bool upper = level - slot * 8 >= split;
            uint pick = (upper ? h >> 8 : h >> 16) % 10;
            // Lower halves are mostly red, upper halves mostly pale, so that bands alternate.
            return upper ? (pick < 7 ? 1 : 2) : (pick < 8 ? 0 : 2);
        }

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

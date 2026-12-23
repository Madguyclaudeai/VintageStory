using System;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// The mountains themselves: raises the game's gentle ground into ranges. Three things add up. Crest lines in three sizes
    /// make massifs, ridges and spurs. Gullies then run down every slope and branch as they go, the way running water cuts
    /// them. Young ranges are high and sharp, old ones low and rounded.
    /// It depends only on position and seed, so the river planner sees the finished mountains before any chunk exists.
    /// </summary>
    public class MountainField : IGroundShaper
    {
        readonly RangeMap ranges;
        readonly LandNoise warp, massif, ridge, spur, peaks, gully, rough;
        readonly int sea;
        readonly float height, scale;

        /// <param name="mapSizeY">World height; mountains use what it allows.</param>
        /// <param name="strength">Setting: 1 is the full height.</param>
        public MountainField(RangeMap ranges, long seed, int sea, int mapSizeY, float strength)
        {
            this.ranges = ranges;
            this.sea = sea;
            // The highest peaks end a little under the world's ceiling.
            height = (mapSizeY * 0.93f - sea - 6) * strength;
            scale = Math.Max(1, height / 125f);
            warp = new LandNoise(seed, 311); massif = new LandNoise(seed, 312); ridge = new LandNoise(seed, 313);
            spur = new LandNoise(seed, 314); peaks = new LandNoise(seed, 315); gully = new LandNoise(seed, 316); rough = new LandNoise(seed, 317);
        }

        /// <summary>How mountainous a spot is, 0 to 1; half or more is inside a range.</summary>
        public RangeMap.Spot Range(double x, double z) => ranges.At(x, z);

        /// <summary>Height the land gets here instead of <paramref name="ground"/>.</summary>
        public float Shape(int x, int z, float ground)
        {
            var range = ranges.At(x, z);
            if (range.Strength < 0.12f) return ground;
            float rise = Rise(range);

            const float d = 3;
            var c = Place(x, z, rise, range.Age);
            float h = Crests(c, 0, 0);
            float gx = (Crests(c, d, 0) - h) / d, gz = (Crests(c, 0, d) - h) / d;
            h += Gullies(x, z, gx, gz, range.Age);

            // The game's own hills fade under the mountains, so the two don't fight.
            float own = ground - (sea + 6);
            float calm = 1 - 0.7f * Smooth(0.05f, 0.45f, rise);
            h = own * calm + Math.Max(0, h);
            // The highest peaks round off under the world's ceiling instead of being cut flat by it.
            float soft = height * 0.8f, room = height - soft;
            if (h > soft) h = soft + room * (1 - (float)Math.Exp((soft - h) / room));
            return sea + 6 + h;
        }

        /// <summary>0 outside ranges, 0.25 around their edge, 1 in their heart.</summary>
        static float Rise(in RangeMap.Spot r)
        {
            float t = Math.Clamp((r.Strength - 0.12f) / 0.78f, 0, 1);
            return t * t * (1.6f - 0.6f * t);
        }

        /// <summary>What changes slowly around a spot, so that the slope can be measured without working it out three times.</summary>
        struct Setting
        {
            public double X, Z;
            public float Round, High;
        }

        Setting Place(double x, double z, float rise, float age)
        {
            double px = x / scale, pz = z / scale;
            // Some stretches of a range stand higher than others, with passes between.
            float swell = 0.90f + 0.30f * peaks.Fbm(px / 2300, pz / 2300, 2);
            return new Setting
            {
                X = px + 90 * warp.Fbm(px / 520, pz / 520, 3), Z = pz + 90 * warp.Fbm(px / 520 + 60, pz / 520 + 60, 3),
                Round = 0.05f + 0.18f * age,
                High = height * rise * swell * (1 - 0.42f * age)
            };
        }

        float Crests(in Setting s, float dx, float dz)
        {
            double x = s.X + dx / scale, z = s.Z + dz / scale;
            float a = massif.Ridge(x / 760, z / 760, s.Round);
            float b = ridge.Ridge(x / 340, z / 340, s.Round);
            float c = spur.Ridge(x / 155, z / 155, s.Round * 1.4f);
            // High ground gets the ridges and spurs; basins between massifs stay open.
            float m = 0.55f * a * (0.25f + 0.75f * a) + 0.33f * b * (0.25f + 0.75f * a) + 0.14f * c * (0.2f + 0.8f * a * b);
            return s.High * (0.02f + 1.05f * m);
        }

        /// <summary>
        /// Gullies and ribs that run straight down the slope. Each octave lays stripes along the slope found so far, in patches
        /// blended by distance; the next, finer octave follows the slope those stripes make, so gullies branch into bigger ones.
        /// </summary>
        float Gullies(double x, double z, float gx, float gz, float age)
        {
            float sum = 0, cell = 120 * scale, amp = 12f * scale * (1 - 0.45f * age);
            for (int o = 0; o < 3; o++)
            {
                float slope = (float)Math.Sqrt(gx * gx + gz * gz);
                if (slope < 1e-4f) break;
                float steep = Smooth(0.04f, 0.45f, slope);
                Stripes(x / cell, z / cell, -gz / slope, gx / slope, o, out float cos, out float sin);
                // Rounded ribs with narrower gullies between them.
                float a = amp * steep;
                sum += a * (cos - 0.15f);
                float push = -sin * a * StripeTurn / cell;
                gx += push * (-gz / slope);
                gz += push * (gx / slope);
                cell *= 0.5f; amp *= 0.42f;
            }
            return sum + rough.Fbm(x / 13, z / 13, 2) * 1.3f * Smooth(0.25f, 0.9f, (float)Math.Sqrt(gx * gx + gz * gz)) * (1 - 0.5f * age);
        }

        const float StripeTurn = 2 * (float)Math.PI * 1.25f;

        /// <summary>A wave across the direction (<paramref name="ax"/>, <paramref name="az"/>), stitched together from patches with their own phase.</summary>
        void Stripes(double x, double z, float ax, float az, int octave, out float cos, out float sin)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            float c = 0, s = 0, all = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    uint h = gully.Hash(ix + i + octave * 7919, iz + j - octave * 104729);
                    float dx = (float)(x - (ix + i + (h & 255) / 255f)), dz = (float)(z - (iz + j + ((h >> 8) & 255) / 255f));
                    float w = 1.2f - (dx * dx + dz * dz);
                    if (w <= 0) continue;
                    w *= w; w *= w;
                    float phase = (dx * ax + dz * az) * StripeTurn;
                    c += w * (float)Math.Cos(phase); s += w * (float)Math.Sin(phase);
                    all += w;
                }
            if (all < 1e-6f) { cos = 1; sin = 0; return; }
            c /= all; s /= all;
            // Where patches disagree the wave gets weak; bring it back most of the way.
            float len = (float)Math.Sqrt(c * c + s * s);
            float k = 1 / Math.Max(0.35f, len);
            cos = c * k; sin = s * k;
        }

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

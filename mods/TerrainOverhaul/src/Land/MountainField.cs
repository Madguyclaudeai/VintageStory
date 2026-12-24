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
        /// <summary>Height of the lowlands around a range above the sea.</summary>
        const float Foot = 4;
        /// <summary>What is left of the game's highest hills beside and under a range.</summary>
        const float LowHills = 8;

        /// <param name="mapSizeY">World height; mountains use what it allows.</param>
        /// <param name="strength">Setting: 1 is the full height.</param>
        public MountainField(RangeMap ranges, long seed, int sea, int mapSizeY, float strength)
        {
            this.ranges = ranges;
            this.sea = sea;
            // The highest peaks end a little under the world's ceiling.
            height = (mapSizeY * 0.955f - sea - Foot) * strength;
            scale = Math.Max(1, height / 108f);
            warp = new LandNoise(seed, 311); massif = new LandNoise(seed, 312); ridge = new LandNoise(seed, 313);
            spur = new LandNoise(seed, 314); peaks = new LandNoise(seed, 315); gully = new LandNoise(seed, 316); rough = new LandNoise(seed, 317);
        }

        /// <summary>How mountainous a spot is, 0 to 1; half or more is inside a range.</summary>
        public RangeMap.Spot Range(double x, double z) => ranges.At(x, z);

        /// <summary>Height the land gets here instead of <paramref name="ground"/>.</summary>
        public float Shape(int x, int z, float ground)
        {
            var range = ranges.At(x, z);
            float near = Smooth(0.02f, 0.30f, range.Strength);
            if (near <= 0) return ground;

            // The land around a range lies low, so that the mountains stand over it: the game's own hills shrink toward the
            // foot, and in places the foot sags into a basin. Ground that is already low stays as it is.
            float own = ground - (sea + Foot);
            if (own > 0) own += (LowHills * (1 - (float)Math.Exp(-own / 45)) - own) * near;
            float sag = Smooth(0.08f, 0.24f, range.Strength) * (1 - Smooth(0.34f, 0.48f, range.Strength));
            if (sag > 0) own -= 16 * sag * Smooth(0.18f, 0.5f, peaks.Fbm(x / 900.0 + 300, z / 900.0, 2));

            float rise = Rise(range), h = 0;
            if (rise > 0)
            {
                const float d = 10;
                var c = Place(x, z, rise, range.Age);
                h = Crests(c, 0, 0);
                float e = Crests(c, d, 0), w = Crests(c, -d, 0), n = Crests(c, 0, -d), o = Crests(c, 0, d);
                float gx = (e - w) / (2 * d), gz = (o - n) / (2 * d), slope = Length(gx, gz) + 1e-3f;
                // How much the direction of the slope turns per block, from the second derivatives of the crests.
                float xx = (e + w - 2 * h) / (d * d), zz = (o + n - 2 * h) / (d * d), xz = (Crests(c, d, d) - e - o + h) / (d * d);
                float turn = Length(xz * gx - xx * gz, zz * gx - xz * gz) / (slope * slope);
                h = Math.Max(0, h + Gullies(x, z, gx, gz, turn, range.Age) * Math.Min(1, rise * 6));
            }
            h += own;
            // The highest peaks round off under the world's ceiling instead of being cut flat by it.
            float soft = height * 0.78f, room = height - soft;
            if (h > soft) h = soft + room * (1 - (float)Math.Exp((soft - h) / room));
            return sea + Foot + h;
        }

        /// <summary>0 outside ranges, about a third at their edge, 1 soon after: a short foot, then mountains.</summary>
        static float Rise(in RangeMap.Spot r) => (float)Math.Pow(Smooth(0.30f, 0.76f, r.Strength), 1.3);

        /// <summary>What changes slowly around a spot, so that the slope can be measured without working it out three times.</summary>
        struct Setting
        {
            public double X, Z;
            public float Round, High, Break;
        }

        Setting Place(double x, double z, float rise, float age)
        {
            double px = x / scale, pz = z / scale;
            // Some stretches of a range stand higher than others, with passes between.
            float swell = 0.92f + 0.22f * peaks.Fbm(px / 2300, pz / 2300, 2);
            return new Setting
            {
                // The wide bend pulls the crest lines out of the even net they would otherwise make.
                X = px + 90 * warp.Fbm(px / 520, pz / 520, 3) + 420 * warp.Fbm(px / 1900 + 120, pz / 1900, 2),
                Z = pz + 90 * warp.Fbm(px / 520 + 60, pz / 520 + 60, 3) + 420 * warp.Fbm(px / 1900, pz / 1900 + 120, 2),
                Round = 0.05f + 0.18f * age,
                High = height * rise * swell * (1 - 0.42f * age),
                Break = 0.46f - 0.24f * age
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
            // Valleys between the crests go down close to the foot.
            m *= m * (1.35f - 0.35f * m);
            // Lower hills stand between the massifs, with valleys among them, so a wide range has no large flat bowls.
            m += 0.24f * (1 - a) * b * b * (0.45f + 0.55f * c);
            // Left alone a crest line is level along its whole length. This breaks it into peaks with passes between them.
            return s.High * (0.01f + 1.45f * m) * (1 - s.Break * (1 - Summit(x / 230, z / 230)));
        }

        /// <summary>1 at the summit of a peak, falling evenly to 0 between peaks. Peaks sit about one unit apart.</summary>
        float Summit(double x, double z)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            // The nearest summits are blended, so the passes are saddles and not creases.
            float sum = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    uint h = peaks.Hash(ix + i, iz + j);
                    float dx = (float)(x - (ix + i + 0.15 + 0.7 * (h & 255) / 255)), dz = (float)(z - (iz + j + 0.15 + 0.7 * ((h >> 8) & 255) / 255));
                    float near = 1 - (float)Math.Sqrt(dx * dx + dz * dz + 0.004f) / 0.95f;
                    if (near <= 0) continue;
                    // Some summits are lower than others.
                    near *= 0.7f + 0.3f * ((h >> 16) & 255) / 255f;
                    near *= near; sum += near * near * near;
                }
            return Math.Min(1, (float)Math.Pow(sum, 1 / 6.0));
        }

        /// <summary>
        /// Gullies and ribs that run straight down the slope. Each octave lays stripes along the slope found so far, in patches
        /// blended by distance; the next, finer octave follows the slope those stripes make, so gullies branch into bigger ones.
        /// </summary>
        /// <param name="turn">
        /// How much the direction of the slope turns per block. Stripes follow that direction, so where it turns fast they
        /// would swing from rib to gully within a few blocks and leave a wall. They fade out there, wide ones first.
        /// </param>
        float Gullies(double x, double z, float gx, float gz, float turn, float age)
        {
            float sum = 0, cell = 120 * scale, amp = 17f * scale * (1 - 0.45f * age);
            for (int o = 0; o < 3; o++)
            {
                float slope = (float)Math.Sqrt(gx * gx + gz * gz);
                if (slope < 1e-4f) break;
                float steep = Smooth(0.05f, 0.65f, slope);
                Stripes(x / cell, z / cell, -gz / slope, gx / slope, o, out float cos, out float sin);
                // Rounded ribs with narrower gullies between them.
                float bent = turn * cell / 8, a = amp * steep / (1 + bent * bent);
                sum += a * (cos - 0.15f);
                float push = -0.4f * sin * a * StripeTurn / cell;
                float ax = gx / slope;
                gx += push * (-gz / slope);
                gz += push * ax;
                // These stripes turn the slope too.
                turn = (turn * slope + 0.4f * a * StripeTurn * StripeTurn / (cell * cell)) / (Length(gx, gz) + 1e-3f);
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

        static float Length(float x, float z) => (float)Math.Sqrt(x * x + z * z);

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

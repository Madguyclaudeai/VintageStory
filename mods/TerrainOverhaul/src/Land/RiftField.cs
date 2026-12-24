using System;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Rift valleys: long gashes where the land pulled apart. The land bulges up on both sides and then falls to a broad low
    /// floor over cliffs that follow the faults. One side falls in a single high wall, the other in two steps with a bench
    /// between, and the sides change over along the rift. Basins in the floor hold long lakes where water reaches them.
    /// It depends only on position and seed, so the river planner sees it too.
    /// </summary>
    public class RiftField : IGroundShaper
    {
        readonly RangeMap ranges;
        readonly LandNoise walls, detail, tall, basins, sides, roll;
        readonly SlopeStripes ribs;
        readonly int sea;
        readonly float height;

        /// <summary>Distance over which the raised land beside a rift falls back to its surroundings.</summary>
        const float Shoulder = 1500;

        public RiftField(RangeMap ranges, long seed, int sea, int mapSizeY)
        {
            this.ranges = ranges;
            this.sea = sea;
            height = mapSizeY * 0.955f - sea;
            walls = new LandNoise(seed, 351); detail = new LandNoise(seed, 352); tall = new LandNoise(seed, 353);
            basins = new LandNoise(seed, 354); sides = new LandNoise(seed, 355); roll = new LandNoise(seed, 356);
            ribs = new SlopeStripes(new LandNoise(seed, 357));
        }

        public float Shape(int x, int z, float ground)
        {
            var spot = ranges.At(x, z);
            if (spot.Rift <= 0.01f) return ground;
            float d = ranges.RiftDistance(x, z, out float ax, out float az), half = 330 + 0.5f * height + 90 * walls.Fbm(x / 2600.0, z / 2600.0, 2);
            float far = Math.Abs(d) - half;
            if (far >= Shoulder) return ground;

            float open = Smooth(0, 0.8f, spot.Rift);
            // Faults don't run straight: they jump and leave ramps.
            far += 46 * walls.Fbm(x / 420.0 + 30, z / 420.0, 2) + 26 * detail.Fbm(x / 95.0, z / 95.0, 3);
            // Ravines run back into the walls here and there.
            float ravine = walls.Ridge(x / 560.0 - 40, z / 560.0, 0.04f);
            ravine *= ravine; far -= 110 * ravine * ravine * ravine * Smooth(0.3f * half, half, Math.Abs(d));

            // 1 where this side is the single high wall, 0 where it falls in two steps.
            float lead = Smooth(-0.22f, 0.22f, sides.Fbm(x / 3800.0, z / 3800.0, 1) * Math.Sign(d) + 0.1f * sides.At(x / 900.0 + 60, z / 900.0));
            float full = height * (0.27f + 0.09f * tall.Fbm(x / 3000.0, z / 3000.0, 2)) * open;
            float first = 0.5f + 0.5f * lead, bench = 130 + 40 * walls.At(x / 700.0 - 80, z / 700.0);

            // Ribs down the walls, so they aren't smooth ramps.
            float rib = 0;
            if (far > -40 && far < bench + 90)
            {
                ribs.At(x / 64.0, z / 64.0, -az, ax, 0, out float wide, out _);
                ribs.At(x / 27.0, z / 27.0, -az, ax, 1, out float fine, out _);
                // Strong in places and faint in others, or they would look like the teeth of a saw.
                float strong = Smooth(-0.35f, 0.5f, detail.Fbm(x / 210.0 + 70, z / 210.0, 2));
                rib = 9 * strong * (wide - 0.2f) + 3.5f * (1.2f - strong) * fine;
            }
            float wall = Wall(far + rib, full * first, spot.Dry) + Wall(far - bench + rib, full * (1 - first), spot.Dry);
            // Benches and shoulders lean away from the rift.
            if (far > 0) wall *= 1 - Smooth(-150, Shoulder, far);

            // The floor: nearly level, with long basins.
            float inside = Smooth(30, -60, far) * open;
            float own = ground - (sea + 4), near = Smooth(Shoulder * 0.6f, 0, far) * open;
            if (own > 0) own += (10 * (1 - (float)Math.Exp(-own / 45)) - own) * near;
            if (inside > 0)
            {
                float deep = Smooth(0.02f, 0.45f, basins.Fbm(x / 1500.0, z / 1500.0, 2)) * Smooth(-10, -0.45f * half, far);
                float floor = 1 + 0.25f * Math.Max(0, own) + 3 * roll.Fbm(x / 170.0, z / 170.0, 3) - 30 * deep;
                own += (floor - own) * inside;
            }
            return sea + 4 + own + wall;
        }

        /// <summary>A wall that starts at its foot, <paramref name="d"/> = 0, and rises outward.</summary>
        static float Wall(float d, float full, float dry)
        {
            if (full < 1 || d <= -0.6f * full) return 0;
            float wide = full * (0.95f - 0.5f * dry) + 4;
            // Rubble at the foot, then the wall with a rounded top edge in wet land.
            float t = Math.Clamp(d / wide, 0, 1), face = t + (t * t * (3 - 2 * t) - t) * (1 - dry);
            float foot = 0.18f * full, talus = foot * (float)Math.Pow(Math.Clamp(1 + d / (0.6f * full), 0, 1), 1.6);
            return d < 0 ? talus : foot + (full - foot) * face;
        }

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

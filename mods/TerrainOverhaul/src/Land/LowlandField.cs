using System;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// The ordinary land between the big shapes. About a third becomes open plains: long low swells, now and then a wide
    /// hollow. About a third becomes rolling hills: rounded, evenly spaced, with dales between. The rest stays as the game
    /// makes it. Works on the game's ground before any other shape.
    /// It depends only on position and seed, so the river planner sees it too.
    /// </summary>
    public class LowlandField : IGroundShaper
    {
        readonly RangeMap ranges;
        readonly LandNoise swell, ripple, hollow, bend, hills, knolls, tall;
        readonly int sea;
        readonly float size;

        public LowlandField(RangeMap ranges, long seed, int sea, int mapSizeY)
        {
            this.ranges = ranges;
            this.sea = sea;
            // Hills grow with the world, but far less than mountains.
            size = (float)Math.Pow(Math.Max(1, (mapSizeY * 0.955f - sea) / 135), 0.4);
            swell = new LandNoise(seed, 361); ripple = new LandNoise(seed, 362); hollow = new LandNoise(seed, 363);
            bend = new LandNoise(seed, 364); hills = new LandNoise(seed, 365); knolls = new LandNoise(seed, 366); tall = new LandNoise(seed, 367);
        }

        public float Shape(int x, int z, float ground)
        {
            var spot = ranges.At(x, z);
            float changed = spot.Plain + spot.Hill;
            if (changed <= 0.004f) return ground;
            float own = ground - (sea + 4), h = own * (1 - changed);
            if (spot.Plain > 0) h += spot.Plain * Plain(x, z, own);
            if (spot.Hill > 0) h += spot.Hill * Hill(x, z, own);
            return sea + 4 + h;
        }

        float Plain(double x, double z, float own)
        {
            float h = 5 + 6 * swell.Fbm(x / 900, z / 900, 2) + 1.6f * ripple.Fbm(x / 170, z / 170, 3);
            // A trace of the game's own ground keeps small surprises.
            h += 4 * (float)Math.Tanh(own / 60);
            return h - 17 * Smooth(0.42f, 0.7f, hollow.Fbm(x / 620, z / 620, 2));
        }

        float Hill(double x, double z, float own)
        {
            double bx = x + 60 * bend.Fbm(x / 330, z / 330, 2), bz = z + 60 * bend.Fbm(x / 330 + 50, z / 330 + 50, 2);
            // From about 0 in the dales to 1 on the hills, flattening out at both ends.
            float a = Smooth(-0.62f, 0.72f, hills.At(bx / 300, bz / 300)), b = Smooth(-0.7f, 0.8f, knolls.At(bx / 135, bz / 135));
            float high = size * (33 + 15 * tall.Fbm(x / 1600, z / 1600, 2));
            return 1 + high * a * (0.72f + 0.28f * b) + 5 * b * (1 - a) + 1.2f * ripple.Fbm(x / 60, z / 60, 2) + 4 * (float)Math.Tanh(own / 60);
        }

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

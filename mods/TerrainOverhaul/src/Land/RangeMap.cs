using OverhaulCore.Routing;
using System;
using System.Collections.Concurrent;
using OverhaulCore.Planet;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Where mountain ranges stand and how strong they are, 0 to 1 (a half is the edge of a range). With a planned planet the
    /// ranges come from its plates; without one they are long winding belts on about a quarter of the land, away from the sea.
    /// Read every 128 blocks and blended smoothly between, so the plan's coarse cells never show.
    /// </summary>
    public class RangeMap
    {
        public struct Spot
        {
            /// <summary>0 no mountains, a half the edge of a range, 1 its heart.</summary>
            public float Strength;
            /// <summary>0 young, high and sharp; 1 old, low and rounded.</summary>
            public float Age;
            /// <summary>0 no plateaus, a half at their edge, 1 their heart. 0 in mountain ranges.</summary>
            public float Table;
            /// <summary>1 in dry country, where rock stands bare; 0 in wet.</summary>
            public float Dry;
            /// <summary>0 no badlands to 1 their heart. Only in dry country, outside ranges and plateaus.</summary>
            public float Badland;
            /// <summary>0 no rift valley to 1 fully open, wherever <see cref="RiftDistance"/> is small enough to matter.</summary>
            public float Rift;
            /// <summary>Shares of open plains and of rolling hills in the ordinary land; the rest is the game's own.</summary>
            public float Plain, Hill;
        }

        const int Step = 128, Tile = 16;

        readonly Func<IPlanet> planet;
        readonly Func<double, double, float> quiet;
        readonly LandNoise belts, along, ages, tables, badlands, rifts, kinds;
        readonly ConcurrentDictionary<long, Spot[]> tiles = new ConcurrentDictionary<long, Spot[]>(PlaceKeys.Comparer);

        /// <param name="planet">Looked up on use: it only exists once world generation is set up.</param>
        /// <param name="quiet">0 where the land must be left alone (near story places) to 1 elsewhere; may be null.</param>
        public RangeMap(Func<IPlanet> planet, Func<double, double, float> quiet, long seed)
        {
            this.planet = planet;
            this.quiet = quiet;
            belts = new LandNoise(seed, 301);
            along = new LandNoise(seed, 302);
            ages = new LandNoise(seed, 303);
            tables = new LandNoise(seed, 304);
            badlands = new LandNoise(seed, 305);
            rifts = new LandNoise(seed, 306);
            kinds = new LandNoise(seed, 307);
        }

        /// <summary>False in worlds without rift valleys, whose other land must not make room for them.</summary>
        public bool HasRifts { get; init; }

        public Spot At(double x, double z)
        {
            double gx = x / Step, gz = z / Step;
            int ix = (int)Math.Floor(gx), iz = (int)Math.Floor(gz);
            float fx = (float)(gx - ix), fz = (float)(gz - iz);
            Span<float> wx = stackalloc float[4], wz = stackalloc float[4];
            Spline(fx, wx); Spline(fz, wz);
            var s = new Spot();
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    var n = Node(ix + i - 1, iz + j - 1);
                    float w = wx[i] * wz[j];
                    s.Strength += n.Strength * w;
                    s.Age += n.Age * w;
                    s.Table += n.Table * w;
                    s.Dry += n.Dry * w;
                    s.Badland += n.Badland * w;
                    s.Rift += n.Rift * w;
                    s.Plain += n.Plain * w;
                    s.Hill += n.Hill * w;
                }
            return s;
        }

        static void Spline(float t, Span<float> w)
        {
            float v = 1 - t;
            w[0] = v * v * v / 6;
            w[1] = (3 * t * t * t - 6 * t * t + 4) / 6;
            w[2] = (3 * v * v * v - 6 * v * v + 4) / 6;
            w[3] = t * t * t / 6;
        }

        Spot Node(int i, int j)
        {
            int ti = i >> 4, tj = j >> 4;
            long key = ((long)ti << 32) ^ (uint)tj;
            if (!tiles.TryGetValue(key, out var tile))
            {
                if (tiles.Count > 4000) tiles.Clear();
                tile = new Spot[Tile * Tile];
                for (int b = 0; b < Tile; b++)
                    for (int a = 0; a < Tile; a++) tile[b * Tile + a] = Read((ti * Tile + a) * (double)Step, (tj * Tile + b) * (double)Step);
                tiles[key] = tile;
            }
            return tile[(j & 15) * Tile + (i & 15)];
        }

        Spot Read(double x, double z)
        {
            var p = planet();
            var s = new Spot { Age = Smooth(-0.25f, 0.35f, ages.Fbm(x / 14000, z / 14000, 2)) };
            if (p == null) return s;
            float inland, rain;
            if (p.IsPlanned)
            {
                var here = p.At(x, z);
                if (!here.IsLand) return s;
                s.Strength = here.Mountain;
                s.Age = here.RangeAge;
                inland = Smooth(300, 1800, here.Shore);
                rain = here.Rain;
            }
            else
            {
                inland = Inland(p, x, z, out rain);
                s.Strength = Belts(inland, x, z);
                inland = Smooth(0.5f, 0.98f, inland);
            }
            s.Dry = Smooth(0.42f, 0.28f, rain);
            // Plateaus take about a tenth of all land, and a sixth of dry country.
            float level = tables.Fbm(x / 6500, z / 6500, 2) + 0.16f * s.Dry;
            s.Table = Smooth(0.02f, 0.62f, level) * inland * (1 - Smooth(0.06f, 0.30f, s.Strength));
            if (HasRifts) s.Rift = Smooth(0.10f, 0.46f, rifts.Fbm(x / 15000 + 500, z / 15000, 2)) * inland * (1 - Smooth(0.06f, 0.30f, s.Strength));
            if (s.Rift > 0)
            {
                float d = Math.Abs(RiftDistance(x, z, out _, out _));
                if (d > RiftReach) s.Rift = 0;
                // Rifts cut through plateaus.
                else s.Table *= 1 - s.Rift * Smooth(RiftReach, RiftReach - 700, d);
            }
            if (s.Dry > 0)
                s.Badland = Smooth(0.10f, 0.34f, badlands.Fbm(x / 4300, z / 4300, 2)) * s.Dry * inland * (1 - Smooth(0.10f, 0.35f, s.Table)) * (1 - Smooth(0.06f, 0.30f, s.Strength)) * (1 - Smooth(0, 0.3f, s.Rift));
            float kind = kinds.Fbm(x / 4600, z / 4600, 2) - 0.08f * s.Dry;
            s.Plain = Smooth(-0.08f, -0.20f, kind) * inland;
            s.Hill = Smooth(0.10f, 0.22f, kind) * inland;
            if (quiet != null)
            {
                float calm = quiet(x, z);
                s.Strength *= calm;
                s.Table *= calm;
                s.Badland *= calm;
                s.Rift *= calm;
                s.Plain *= calm;
                s.Hill *= calm;
            }
            return s;
        }

        readonly ConcurrentDictionary<long, (float land, float rain)> land = new ConcurrentDictionary<long, (float, float)>(PlaceKeys.Comparer);
        const int LandStep = 512;

        /// <summary>
        /// 0 at sea to 1 inland, and the rainfall there. The game's own maps only answer land or sea and are slow to ask, so they are read on a wide
        /// grid and blended.
        /// </summary>
        float Inland(IPlanet p, double x, double z, out float rain)
        {
            double gx = x / LandStep, gz = z / LandStep;
            int ix = (int)Math.Floor(gx), iz = (int)Math.Floor(gz);
            Span<float> wx = stackalloc float[4], wz = stackalloc float[4];
            Spline((float)(gx - ix), wx); Spline((float)(gz - iz), wz);
            float sum = 0;
            rain = 0;
            for (int j = 0; j < 4; j++)
                for (int i = 0; i < 4; i++)
                {
                    long key = RiverPlanner.Key(ix + i - 1, iz + j - 1);
                    if (!land.TryGetValue(key, out var spot))
                    {
                        var here = p.At((ix + i - 1) * (double)LandStep, (iz + j - 1) * (double)LandStep);
                        land[key] = spot = (here.IsLand ? 1 : 0, here.Rain);
                    }
                    float w = wx[i] * wz[j];
                    sum += w * spot.land;
                    rain += w * spot.rain;
                }
            return sum;
        }

        const double RiftScale = 24000;
        /// <summary>Beyond this many blocks from its middle line a rift changes nothing.</summary>
        const float RiftReach = 2700;

        /// <summary>
        /// Blocks to the nearest rift line, negative on one side of it. The lines are where a very wide noise passes through
        /// zero, so they run on for tens of thousands of blocks in gentle bends. World Layout's own rifts aren't used: they
        /// lie at sea, because its continents have already drifted apart along them.
        /// </summary>
        /// <param name="ax">The direction across the rift, one block long.</param>
        public float RiftDistance(double x, double z, out float ax, out float az)
        {
            const double d = 60;
            float n = RiftLine(x, z), gx = (float)((RiftLine(x + d, z) - n) / d), gz = (float)((RiftLine(x, z + d) - n) / d);
            float slope = (float)Math.Sqrt(gx * gx + gz * gz) + 1e-9f;
            ax = gx / slope; az = gz / slope;
            // Where the noise is nearly flat there is no line worth the name.
            return n / slope + Math.Sign(n) * 6000 * Smooth(0.9f, 0.4f, slope * (float)RiftScale);
        }

        float RiftLine(double x, double z) => rifts.At(x / RiftScale, z / RiftScale) + 0.02f * rifts.At(x / 3400 + 900, z / 3400);

        /// <summary>Ranges for worlds without a plan.</summary>
        float Belts(float inland, double x, double z)
        {
            float bx = along.Fbm(x / 2500, z / 2500, 2) * 700, bz = along.Fbm(x / 2500 + 40, z / 2500 + 40, 2) * 700;
            float crest = 1 - Math.Abs(belts.At((x + bx) / 7000, (z + bz) / 7000)) * 1.55f;
            float m = crest + 0.22f * along.Fbm(x / 5000 - 70, z / 5000, 2);
            // 0.80 cuts off about a quarter of the land.
            float v = m < 0.80f ? 0.5f * Smooth(0.52f, 0.80f, m) : 0.5f + 0.5f * Smooth(0.72f, 1.06f, m) - 0.5f * Smooth(0.72f, 1.06f, 0.80f) * (1 - Smooth(0.80f, 0.95f, m));
            return v * Smooth(0.35f, 0.95f, inland);
        }

        public static float Smooth(float from, float to, float x)
        {
            float t = Math.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}

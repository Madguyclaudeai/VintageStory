using System;
using System.Collections.Concurrent;
using OverhaulCore.Planet;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Salt lakes: wide shallow basins in dry country, well away from the sea. The rivers around end in them, as they would
    /// in the sea, instead of cutting through to the coast. The water dries up and leaves its salt behind, so the lake is
    /// salty and lies in a flat pan.
    /// It depends only on position and seed, so the river planner sees it too.
    /// </summary>
    public class SaltLakeField : IGroundShaper
    {
        /// <summary>At most one lake per square of this size.</summary>
        const int Cell = 5000;
        /// <summary>How far the land around leans toward the pan.</summary>
        const float Lean = 520;
        const float MostRadius = 210, Reach = MostRadius * PanSize + Lean + 80;
        /// <summary>The pan is this much wider than the lake.</summary>
        const float PanSize = 1.7f;

        class Lake
        {
            public float X, Z, Radius, Stretch, Cos, Sin;
        }

        readonly RangeMap ranges;
        readonly Func<IPlanet> planet;
        readonly LandNoise places, shore, bed, crust;
        readonly int sea;
        readonly ConcurrentDictionary<long, Lake> cells = new ConcurrentDictionary<long, Lake>(PlaceKeys.Comparer);

        public SaltLakeField(RangeMap ranges, Func<IPlanet> planet, long seed, int sea)
        {
            this.ranges = ranges;
            this.planet = planet;
            this.sea = sea;
            places = new LandNoise(seed, 371); shore = new LandNoise(seed, 372); bed = new LandNoise(seed, 373); crust = new LandNoise(seed, 374);
        }

        float Hash01(int i, int j, int salt) => (places.Hash(i * 31 + salt * 7919, j * 17 - salt * 104729) & 0xffffff) / (float)0x1000000;

        Lake InCell(int i, int j)
        {
            long key = RiverPlanner.Key(i, j);
            if (cells.TryGetValue(key, out var lake)) return lake;
            // A few tries to find a spot in the square that suits.
            for (int k = 0; k < 12 && lake == null; k++)
            {
                float x = (i + 0.2f + 0.6f * Hash01(i, j, k * 3 + 1)) * Cell, z = (j + 0.2f + 0.6f * Hash01(i, j, k * 3 + 2)) * Cell;
                if (!Suits(x, z)) continue;
                double turn = Hash01(i, j, 40) * Math.PI;
                lake = new Lake
                {
                    X = x, Z = z, Radius = 90 + (MostRadius - 90) * Hash01(i, j, 41), Stretch = 1 + 0.7f * Hash01(i, j, 42),
                    Cos = (float)Math.Cos(turn), Sin = (float)Math.Sin(turn)
                };
            }
            if (cells.Count > 50000) cells.Clear();
            return cells[key] = lake;
        }

        /// <summary>Dry, inland, and free of ranges, plateaus, badlands and rifts.</summary>
        bool Suits(float x, float z)
        {
            var p = planet();
            if (p == null || x < 0 || z < 0) return false;
            var here = p.At(x, z);
            if (!here.IsLand || here.Temperature < 2 || here.Rain > 0.42f) return false;
            // The game's own climate changes over shorter distances than a planned planet's, and so does the land.
            float around = p.IsPlanned ? 420 : 300, dry = p.IsPlanned ? 0.5f : 0.25f, range = p.IsPlanned ? 0.06f : 0.12f, coast = p.IsPlanned ? 1800 : 900;
            for (int a = 0; a < 9; a++)
            {
                double r = a == 0 ? 0 : around;
                double px = x + r * Math.Cos(a * Math.PI / 4), pz = z + r * Math.Sin(a * Math.PI / 4);
                var s = ranges.At(px, pz);
                if (s.Dry < dry || s.Strength > range || s.Table > 0.08f || s.Badland > 0.12f || s.Rift > 0.02f) return false;
                if (a > 0 && !p.At(x + coast * Math.Cos(a * Math.PI / 4), z + coast * Math.Sin(a * Math.PI / 4)).IsLand) return false;
            }
            return true;
        }

        /// <summary>
        /// How far a column lies from the nearest salt lake's middle: 1 at its shore, less inside. float.MaxValue where there is
        /// none in reach. <paramref name="size"/> is the lake's radius in blocks along this direction.
        /// </summary>
        float Across(double x, double z, out float size)
        {
            float best = float.MaxValue;
            size = 0;
            int i0 = (int)Math.Floor((x - Reach) / Cell), i1 = (int)Math.Floor((x + Reach) / Cell), j0 = (int)Math.Floor((z - Reach) / Cell), j1 = (int)Math.Floor((z + Reach) / Cell);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    var lake = InCell(i, j);
                    if (lake == null) continue;
                    float dx = (float)(x - lake.X), dz = (float)(z - lake.Z);
                    float a = (dx * lake.Cos + dz * lake.Sin) / (float)Math.Sqrt(lake.Stretch), b = (dz * lake.Cos - dx * lake.Sin) * (float)Math.Sqrt(lake.Stretch);
                    float d = (float)Math.Sqrt(a * a + b * b) / lake.Radius;
                    if (d >= best || d * lake.Radius > Reach * 1.4f) continue;
                    best = d;
                    size = lake.Radius;
                }
            if (best == float.MaxValue) return best;
            // Bays and headlands.
            double u = 0.8 * x + 0.6 * z, v = 0.8 * z - 0.6 * x;
            return best * (1 + 0.34f * shore.Fbm(u / 260, v / 260, 1) + 0.24f * shore.Fbm(u / 95 + 40, v / 95, 2)) + 0.05f * shore.Fbm(x / 34 + 90, z / 34, 2);
        }

        /// <summary>Whether a column belongs to the open water of a salt lake, where rivers end.</summary>
        public bool IsLake(int x, int z) => Across(x, z, out _) < 0.97f;

        /// <summary>Whether water below sea level at a column is salty: the lake and the puddles in its pan.</summary>
        public bool IsSalty(int x, int z) => Across(x, z, out _) < PanSize;

        /// <summary>Whether the ground at a column is covered with salt. Solid near the water, in patches further out.</summary>
        public bool IsCrust(int x, int z)
        {
            float d = Across(x, z, out _);
            if (d < 0.9f || d >= PanSize) return false;
            float out_ = (d - 1) / (PanSize - 1);
            return crust.Fbm(x / 46.0, z / 46.0, 3) > -0.7f + 1.05f * out_;
        }

        public float Shape(int x, int z, float ground)
        {
            float d = Across(x, z, out float size);
            if (d == float.MaxValue) return ground;
            float pan = (d - PanSize) * size;
            if (pan >= Lean) return ground;
            // The land leans gently toward the pan and steepens further out.
            if (pan > 0)
            {
                float t = pan / Lean, own = ground - (sea + 1.5f), lean = t * t * (3 - 2 * t);
                return sea + 1.5f + own * lean;
            }
            // The pan is flat, with the lake in its middle: shallow for a long way.
            float flat = sea + 1.5f + 0.5f * bed.Fbm(x / 60.0, z / 60.0, 2);
            if (d >= 1.12f) return flat;
            float deep = Math.Clamp((1.12f - d) / 1.12f, 0, 1);
            return flat - 1.5f - 11 * (float)Math.Pow(deep, 0.8f) - 1.0f * bed.Fbm(x / 40.0 + 30, z / 40.0, 2) * Math.Min(1, deep * 5) + 1.5f * Math.Max(0, 1 - deep * 25);
        }
    }
}

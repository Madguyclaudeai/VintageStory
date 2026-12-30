using System;
using System.Collections.Generic;
using OverhaulCore.Routing;
using TerrainOverhaul.Valleys;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// Natural springs: small pools at the foot of slopes where the groundwater reaches the surface. A brook runs from each
    /// down to the next river or lake, or until it soaks away into a last small pool.
    /// Laid out on the planned land, so a brook can cross chunk borders.
    /// </summary>
    public class Springs
    {
        /// <summary>At most one spring per square of this size.</summary>
        const int Cell = 256;
        const int Tries = 14, MaxLength = 110;
        /// <summary>How far a brook can get from its spring's square.</summary>
        const int Reach = MaxLength + 8;

        public struct Point
        {
            public float X, Z, Radius;
            /// <summary>The top water block, and how many blocks of water lie under the surface.</summary>
            public int Water, Depth;
        }

        public class Spring
        {
            public int X, Z;
            public List<Point> Points = new List<Point>();
            /// <summary>The brook ends at a river or lake.</summary>
            public bool Joins;
        }

        /// <summary>A river with water, or a channel that only fills in floods or with snowmelt.</summary>
        public enum Bed { None, Wash, River }

        /// <summary>Finished ground (top solid block) at a column, whether it is under water, and what river bed is here.</summary>
        public delegate int Planned(List<ValleyField.Segment> segments, int x, int z, out bool lake, out Bed bed);

        readonly WaterTable table;
        readonly ValleyField field;
        readonly Planned planned;
        readonly Func<int, int, bool> keepOut;
        readonly int sea;
        readonly long seed;
        readonly float share;
        readonly Dictionary<long, Spring> cells = new Dictionary<long, Spring>(PlaceKeys.Comparer);
        readonly object sync = new object();

        public Springs(WaterTable table, ValleyField field, Planned planned, Func<int, int, bool> keepOut, int sea, long seed, float share)
        {
            this.table = table;
            this.field = field;
            this.planned = planned;
            this.keepOut = keepOut;
            this.sea = sea;
            this.seed = seed;
            this.share = share;
        }

        /// <summary>Springs whose pool or brook can touch a block area (inclusive).</summary>
        public List<Spring> Collect(int x0, int z0, int x1, int z1)
        {
            var result = new List<Spring>();
            for (int i = Math.Max(0, x0 - Reach) / Cell; i <= (x1 + Reach) / Cell; i++)
                for (int j = Math.Max(0, z0 - Reach) / Cell; j <= (z1 + Reach) / Cell; j++)
                {
                    var s = InCell(i, j);
                    if (s == null) continue;
                    foreach (var p in s.Points)
                        if (p.X >= x0 - 6 && p.X <= x1 + 7 && p.Z >= z0 - 6 && p.Z <= z1 + 7) { result.Add(s); break; }
                }
            return result;
        }

        /// <summary>
        /// The brook at a column: true where there is water, with its top block and depth. Otherwise <paramref name="rim"/> is
        /// the height the ground beside it needs so that the water stays in its bed, or 0.
        /// </summary>
        public static bool At(List<Spring> springs, int x, int z, out int water, out int depth, out int rim)
        {
            water = depth = rim = 0;
            bool any = false;
            float nearest = float.MaxValue;
            foreach (var s in springs)
                foreach (var p in s.Points)
                {
                    float dx = x + 0.5f - p.X, dz = z + 0.5f - p.Z;
                    if (Math.Abs(dx) > p.Radius + 2 || Math.Abs(dz) > p.Radius + 2) continue;
                    float d = (float)Math.Sqrt(dx * dx + dz * dz) - p.Radius;
                    if (d <= 0)
                    {
                        if (any && d >= nearest) continue;
                        any = true; nearest = d;
                        water = p.Water;
                        // Pools are shallower at the edge.
                        depth = d > -0.8f ? 1 : p.Depth;
                    }
                    else if (d <= 1.5f) rim = Math.Max(rim, p.Water);
                }
            return any;
        }

        Spring InCell(int i, int j)
        {
            long key = RiverPlanner.Key(i, j);
            lock (sync)
            {
                if (cells.TryGetValue(key, out var s)) return s;
                s = Find(i, j);
                if (cells.Count > 20000) cells.Clear();
                return cells[key] = s;
            }
        }

        Spring Find(int i, int j)
        {
            var rnd = new Random((int)(GameMath.oaatHash(i, j) ^ seed * 31 + 577));
            if (rnd.NextDouble() >= share) return null;
            List<ValleyField.Segment> segments = null;
            for (int k = 0; k < Tries; k++)
            {
                int x = i * Cell + rnd.Next(Cell), z = j * Cell + rnd.Next(Cell);
                // Cheap first: most places are far above the groundwater.
                float level = table.Natural(x, z);
                if (level < sea + 2) continue;
                segments ??= field.Collect(i * Cell - Reach, j * Cell - Reach, (i + 1) * Cell + Reach, (j + 1) * Cell + Reach);
                int g = planned(segments, x, z, out bool lake, out var bed);
                if (lake || bed != Bed.None || g < sea + 3 || g > level + 1 || keepOut(x, z)) continue;
                // At the foot of a slope: land rises behind and doesn't in front.
                int high = 0, low = int.MaxValue;
                for (int a = 0; a < 8; a++)
                {
                    int h = planned(segments, x + (int)(18 * Math.Cos(a * Math.PI / 4)), z + (int)(18 * Math.Sin(a * Math.PI / 4)), out _, out _);
                    high = Math.Max(high, h); low = Math.Min(low, h);
                }
                if (high < g + 6 || low > g - 1) continue;
                var s = Trace(segments, x, z, rnd);
                if (s != null) return s;
            }
            return null;
        }

        /// <summary>Follows the land down from a spring. Null where that gives no decent brook.</summary>
        Spring Trace(List<ValleyField.Segment> segments, int x0, int z0, Random rnd)
        {
            int Ground(double x, double z, out bool lake, out Bed bed) => planned(segments, (int)Math.Floor(x), (int)Math.Floor(z), out lake, out bed);

            float poolSize = 2.2f + 1.3f * (float)rnd.NextDouble();
            // The pool lies in the ground: as high as the lowest land around it.
            int water = Ground(x0, z0, out _, out _), highest = water;
            for (int a = 0; a < 8; a++)
            {
                int h = Ground(x0 + (poolSize + 1) * Math.Cos(a * Math.PI / 4), z0 + (poolSize + 1) * Math.Sin(a * Math.PI / 4), out bool lake, out var bed);
                if (lake || bed != Bed.None) return null;
                water = Math.Min(water, h); highest = Math.Max(highest, h);
            }
            if (highest > water + 5) return null;   // too steep for a pool

            var s = new Spring { X = x0, Z = z0 };
            s.Points.Add(new Point { X = x0 + 0.5f, Z = z0 + 0.5f, Radius = poolSize, Water = water, Depth = 2 });
            double x = x0 + 0.5, z = z0 + 0.5, heading = 0, best = double.MaxValue;
            for (int a = 0; a < 16; a++)
            {
                double angle = a * Math.PI / 8, h = 0;
                for (int d = 4; d <= 16; d += 4) h += Ground(x + d * Math.Cos(angle), z + d * Math.Sin(angle), out _, out _);
                if (h < best) { best = h; heading = angle; }
            }
            double sway = rnd.NextDouble() * 7;
            for (int step = 0; step < MaxLength; step++)
            {
                // Downhill, without sharp turns, and winding a little where the land doesn't decide.
                double turn = 0; best = double.MaxValue;
                for (int t = -3; t <= 3; t++)
                {
                    double angle = heading + t * 0.22;
                    double h = Ground(x + 3 * Math.Cos(angle), z + 3 * Math.Sin(angle), out _, out _) + 0.7 * Ground(x + 8 * Math.Cos(angle), z + 8 * Math.Sin(angle), out _, out _)
                        + 0.12 * Math.Abs(t - 2.2 * Math.Sin(sway + step * 0.16));
                    if (h < best) { best = h; turn = t * 0.22; }
                }
                heading += turn;
                x += 0.8 * Math.Cos(heading); z += 0.8 * Math.Sin(heading);
                int g = Ground(x, z, out bool lake, out var bed);
                if (bed == Bed.Wash)
                {
                    // A channel that is dry most of the year: the brook soaks away before it, or it would run out into the bed.
                    s.Points.RemoveRange(Math.Max(1, s.Points.Count - 5), Math.Min(5, s.Points.Count - 1));
                    break;
                }
                if (lake || bed == Bed.River)
                {
                    // On through the bank. Where there is water already, nothing changes.
                    s.Joins = true;
                    for (int k = 0; k < 6; k++)
                    {
                        s.Points.Add(new Point { X = (float)x, Z = (float)z, Radius = 0.9f, Water = water, Depth = 1 });
                        x += 0.8 * Math.Cos(heading); z += 0.8 * Math.Sin(heading);
                    }
                    break;
                }
                if (g > water + 2 || g < water - 4 || g < sea || keepOut((int)x, (int)z)) break;   // no way on, or a cliff
                water = Math.Min(water, g);
                s.Points.Add(new Point { X = (float)x, Z = (float)z, Radius = 0.85f + 0.004f * step, Water = water, Depth = 1 });
            }
            if (s.Points.Count < 14) return null;
            if (!s.Joins)
            {
                var end = s.Points[s.Points.Count - 1];
                end.Radius = 1.8f;
                s.Points[s.Points.Count - 1] = end;
            }
            return s;
        }
    }
}

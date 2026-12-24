using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using OverhaulCore.Planet;
using Vintagestory.API.MathTools;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// The one or two great rivers of each continent. The planner only sees springs a few thousand blocks away, so it can't
    /// tell the river of a whole basin from any other. Here the drainage of the whole planet is worked out once on a coarse
    /// grid; the main streams of the biggest basins become fixed courses, and every river that meets one flows into it.
    /// Only planned worlds have them: the game's own maps can't be read for a whole world in reasonable time.
    /// </summary>
    public class GreatRivers
    {
        const int Cell = 1024;
        /// <summary>Land area in square blocks from which a landmass gets one great river, and two.</summary>
        const double OneRiver = 5e9, TwoRivers = 12e9;
        /// <summary>A course starts where this share of the water at its mouth has come together.</summary>
        const float SourceShare = 0.12f;
        const int MinLength = 12000;
        /// <summary>The water climbs one block over this many blocks from the mouth, up to a limit.</summary>
        const int Fall = 7000, MaxClimb = 7;

        /// <summary>A planner node that a great river runs through.</summary>
        public struct Course
        {
            /// <summary>Nodes from the mouth.</summary>
            public int Index;
            /// <summary>Where the course runs through the node, in blocks. On a smooth line, so that wide water gets even banks.</summary>
            public int X, Z;
            /// <summary>0 where the great river begins, 1 at its mouth.</summary>
            public float Size;
            /// <summary>Water level above that of the sea.</summary>
            public int Climb;
            /// <summary>The node downstream, and the one in the sea where the river ends.</summary>
            public long Next, Mouth;
        }

        public class River
        {
            public int Landmass, MouthX, MouthZ, SourceX, SourceZ, Length;
        }

        readonly Dictionary<long, Course> nodes = new Dictionary<long, Course>(PlaceKeys.Comparer);
        public readonly List<River> Rivers = new List<River>();

        public bool TryGet(long key, out Course course) => nodes.TryGetValue(key, out course);

        /// <param name="isSea">Whether a planner node lies in the sea.</param>
        public GreatRivers(IPlanet planet, long seed, Func<int, int, bool> isSea)
        {
            if (planet == null || !planet.IsPlanned) return;
            int w = planet.SizeX / Cell, h = planet.SizeZ / Cell;
            var spots = new PlanetSpot[w * h];
            Parallel.For(0, h, RiverPlanner.Threads, j =>
            {
                for (int i = 0; i < w; i++) spots[j * w + i] = planet.At((i + 0.5) * Cell, (j + 0.5) * Cell);
            });

            var next = Drain(spots, w, h, seed, out var order);
            // From the farthest cell to the coast, each passes its rain on.
            var flow = new float[w * h];
            for (int k = order.Count - 1; k >= 0; k--)
            {
                int at = order[k];
                flow[at] += 0.05f + spots[at].Rain;
                if (next[at] >= 0) flow[next[at]] += flow[at];
            }
            var from = new List<int>[w * h];
            foreach (int at in order)
                if (next[at] >= 0) (from[next[at]] ??= new List<int>()).Add(at);

            foreach (var land in planet.Landmasses)
            {
                if (land.Type == LandType.Polar || land.MainlandArea < OneRiver) continue;
                int wanted = land.MainlandArea < TwoRivers ? 1 : 2;
                // Mouths: the sea cells water runs into, biggest basin first.
                var mouths = new List<(float flow, int first)>();
                foreach (int at in order)
                    if (spots[at].Landmass == land.Id && next[at] >= 0 && !spots[next[at]].IsLand) mouths.Add((flow[at], at));
                mouths.Sort((a, b) => b.CompareTo(a));
                float biggest = 0;
                foreach (var (size, first) in mouths)
                {
                    if (wanted == 0 || size < 0.4f * biggest) break;
                    if (Math.Abs(spots[first].Latitude) > 0.75f) continue;   // frozen most of the year
                    var cells = new List<int> { next[first], first };
                    for (int at = first; from[at] != null;)
                    {
                        at = from[at].MaxBy(x => flow[x]);
                        if (flow[at] < SourceShare * size) break;
                        cells.Add(at);
                    }
                    if (cells.Count * Cell < MinLength) continue;
                    if (!Lay(cells, flow, size, w, seed, isSea, land.Id)) continue;
                    biggest = Math.Max(biggest, size);
                    wanted--;
                }
            }
        }

        /// <summary>
        /// Which cell each cell of land drains to, and all land in order from the coast inward. Water takes the easiest way
        /// to the sea: around mountains, through a winding pattern of lower land. Reaching the sea is much easier in some
        /// places than in others, so basins gather to a few large mouths.
        /// </summary>
        static int[] Drain(PlanetSpot[] spots, int w, int h, long seed, out List<int> order)
        {
            var low = new SimplexNoise(new double[] { 1, 0.6 }, new double[] { 1 / 11000.0, 1 / 4500.0 }, seed + 9021);
            var gate = new SimplexNoise(new double[] { 1 }, new double[] { 1 / 26000.0 }, seed + 9022);
            var next = new int[w * h];
            var cost = new float[w * h];
            Array.Fill(cost, float.MaxValue);
            Array.Fill(next, -1);
            var open = new PriorityQueue<int, (float, int)>();
            order = new List<int>();
            var done = new bool[w * h];

            void Reach(int from, int i, int j, float before, bool diagonal)
            {
                if (i < 0 || j < 0 || i >= w || j >= h) return;
                int to = j * w + i;
                if (done[to] || !spots[to].IsLand) return;
                double x = (i + 0.5) * Cell, z = (j + 0.5) * Cell;
                float step = 0.5f + 2.5f * (float)(low.Noise(x, z) * 0.5 + 0.5) + 9 * spots[to].Mountain;
                float c = before + step * (diagonal ? 1.414f : 1);
                if (c >= cost[to]) return;
                cost[to] = c;
                next[to] = from;
                open.Enqueue(to, (c, to));
            }

            void Around(int at, float before)
            {
                int i = at % w, j = at / w;
                for (int di = -1; di <= 1; di++)
                    for (int dj = -1; dj <= 1; dj++)
                        if (di != 0 || dj != 0) Reach(at, i + di, j + dj, before, di != 0 && dj != 0);
            }

            for (int at = 0; at < spots.Length; at++)
                if (!spots[at].IsLand)
                    Around(at, 60 * (float)(gate.Noise(at % w * (double)Cell, at / w * (double)Cell) * 0.5 + 0.5));
            while (open.TryDequeue(out int at, out _))
            {
                if (done[at]) continue;
                done[at] = true;
                order.Add(at);
                Around(at, cost[at]);
            }
            return next;
        }

        /// <summary>Turns a row of cells, mouth first, into a winding course of neighbouring planner nodes.</summary>
        bool Lay(List<int> cells, float[] flow, float mouthFlow, int w, long seed, Func<int, int, bool> isSea, int landmass)
        {
            var bend = new SimplexNoise(new double[] { 1, 0.45 }, new double[] { 1 / 1700.0, 1 / 700.0 }, seed + 9023);
            var points = new List<(double x, double z, float size)>();
            foreach (int c in cells)
            {
                float share = c == cells[0] ? 1 : flow[c] / mouthFlow;
                points.Add(((c % w + 0.5) * Cell, (c / w + 0.5) * Cell, GameMath.Clamp((share - SourceShare) / (1 - SourceShare), 0, 1)));
            }

            var chain = new List<(int i, int j, float size, double x, double z, int count)>();
            var at = new Dictionary<long, int>(PlaceKeys.Comparer);
            void Step(double x, double z, float size)
            {
                int i = (int)Math.Floor(x / RiverPlanner.Grid), j = (int)Math.Floor(z / RiverPlanner.Grid);
                long key = RiverPlanner.Key(i, j);
                if (at.TryGetValue(key, out int seen))
                {
                    if (seen == chain.Count - 1) { var c = chain[seen]; chain[seen] = (i, j, c.size, c.x + x, c.z + z, c.count + 1); return; }
                    // Back where it was: the loop in between is cut off.
                    for (int k = chain.Count - 1; k > seen; k--) { at.Remove(RiverPlanner.Key(chain[k].i, chain[k].j)); chain.RemoveAt(k); }
                    return;
                }
                // A corner between two neighbours is skipped.
                if (chain.Count >= 2 && Math.Abs(chain[^2].i - i) <= 1 && Math.Abs(chain[^2].j - j) <= 1)
                {
                    at.Remove(RiverPlanner.Key(chain[^1].i, chain[^1].j));
                    chain.RemoveAt(chain.Count - 1);
                }
                at[key] = chain.Count;
                chain.Add((i, j, size, x, z, 1));
            }

            const int parts = 128;
            for (int k = 0; k + 1 < points.Count; k++)
            {
                var a = points[Math.Max(0, k - 1)]; var b = points[k]; var c = points[k + 1]; var d = points[Math.Min(points.Count - 1, k + 2)];
                for (int s = 0; s < parts; s++)
                {
                    // A uniform B-spline, which rounds off the cells' right angles.
                    double t = s / (double)parts, v = 1 - t;
                    double wa = v * v * v / 6, wb = (3 * t * t * t - 6 * t * t + 4) / 6, wc = (3 * v * v * v - 6 * v * v + 4) / 6, wd = t * t * t / 6;
                    double x = a.x * wa + b.x * wb + c.x * wc + d.x * wd, z = a.z * wa + b.z * wb + c.z * wc + d.z * wd;
                    Step(x + 330 * bend.Noise(x, z), z + 330 * bend.Noise(x + 50000, z), (float)(b.size * v + c.size * t));
                }
            }

            // The river ends at the last node still in the sea.
            int mouth = 0;
            while (mouth < chain.Count && isSea(chain[mouth].i, chain[mouth].j)) mouth++;
            mouth--;
            if (mouth < 0 || (chain.Count - mouth) * RiverPlanner.Grid < MinLength) return false;
            // Two great rivers never share a node.
            for (int k = mouth; k < chain.Count; k++) if (nodes.ContainsKey(RiverPlanner.Key(chain[k].i, chain[k].j))) return false;

            long end = RiverPlanner.Key(chain[mouth].i, chain[mouth].j);
            float size1 = 1;
            for (int k = mouth + 1; k < chain.Count; k++)
            {
                var n = chain[k];
                size1 = Math.Min(size1, n.size);   // never grows going upstream
                nodes[RiverPlanner.Key(n.i, n.j)] = new Course
                {
                    Index = k - mouth, X = (int)(n.x / n.count), Z = (int)(n.z / n.count), Size = size1, Climb = Math.Min(MaxClimb, (k - mouth) * RiverPlanner.Grid / Fall),
                    Next = RiverPlanner.Key(chain[k - 1].i, chain[k - 1].j), Mouth = end
                };
            }
            Rivers.Add(new River
            {
                Landmass = landmass, Length = (chain.Count - mouth) * RiverPlanner.Grid,
                MouthX = chain[mouth].i * RiverPlanner.Grid, MouthZ = chain[mouth].j * RiverPlanner.Grid,
                SourceX = chain[^1].i * RiverPlanner.Grid, SourceZ = chain[^1].j * RiverPlanner.Grid
            });
            return true;
        }
    }
}

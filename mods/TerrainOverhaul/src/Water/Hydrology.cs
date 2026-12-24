using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OverhaulCore.Routing;
using TerrainOverhaul.Valleys;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// Which land below sea level holds water. The game floods all of it. Here water needs a source: the sea, a planned
    /// river, a channel with snowmelt from the mountains, groundwater, or a climate wet enough to keep a lake filled. From a source it spreads through connected low ground, up to
    /// <see cref="Spread"/> grid steps; other low ground is dry. Where the two meet in open low ground the land rises to
    /// sea level, so no water stands next to a drop.
    ///
    /// Worked out on a grid of <see cref="Step"/> blocks from the planner's terrain and rivers only, so every chunk agrees.
    /// </summary>
    public class Hydrology
    {
        public const int Step = 32;
        /// <summary>How far water spreads from its source through low ground, in grid steps.</summary>
        const int Spread = 20;
        /// <summary>Distances to water are counted up to here, in grid steps.</summary>
        const int Far = 8;
        /// <summary>Grid points this close to a river's line (in blocks) count as river.</summary>
        const float RiverReach = 64;
        const int Region = 512, Per = Region / Step;
        /// <summary>How far the shore noise shifts the grid, in blocks.</summary>
        const float Warp = 11;

        class Tile
        {
            /// <summary>-1 (dry) to 1 (wet), and steps to the nearest water. One extra row and column on the far sides.</summary>
            public readonly float[] Wet = new float[(Per + 1) * (Per + 1)], Distance = new float[(Per + 1) * (Per + 1)];
        }

        readonly RiverPlanner planner;
        readonly IRoutingTerrain terrain;
        readonly TerrainOverhaulConfig config;
        /// <summary>Null in worlds without groundwater lakes.</summary>
        readonly WaterTable table;
        readonly SimplexNoise warpX, warpZ;
        readonly NormalizedSimplexNoise rimNoise, spreadNoise;
        readonly Dictionary<long, Tile> tiles = new Dictionary<long, Tile>(PlaceKeys.Comparer);
        readonly Dictionary<long, bool> rainy = new Dictionary<long, bool>(PlaceKeys.Comparer);
        readonly object sync = new object();

        public Hydrology(RiverPlanner planner, IRoutingTerrain terrain, TerrainOverhaulConfig config, long seed, WaterTable table)
        {
            this.table = table;
            this.planner = planner;
            this.terrain = terrain;
            this.config = config;
            warpX = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 60.0, 1 / 22.0 }, seed + 51210);
            warpZ = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 60.0, 1 / 22.0 }, seed + 51211);
            rimNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 30.0, 0.5, seed + 51212);
            spreadNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 160.0, 0.5, seed + 51213);
        }

        /// <summary>The lowest dry ground may go.</summary>
        public int LowestDry => Math.Max(8, terrain.SeaLevel - Math.Max(0, config.DryDepth));

        /// <summary>More than 0: low ground here is under water. Less than 0: dry. Near 0 the land stays at sea level.</summary>
        public float Wetness(int x, int z)
        {
            double wx = x + 0.5 + Warp * warpX.Noise(x, z), wz = z + 0.5 + Warp * warpZ.Noise(x, z);
            return Sample(wx, wz, false);
        }

        /// <summary>0 to 1: how far this spot is from any water, for how deep dry channels may cut. 0 where low ground would be wet.</summary>
        public float Inland(float x, float z)
        {
            if (Sample(x, z, false) >= 0) return 0;
            return ValleyClimate.Smooth(3, Far, Sample(x, z, true));
        }

        /// <summary>
        /// Height of the ground (top solid block) in low land: the rim between wet and dry, and dry ground no deeper than
        /// the configured depth. Land at or above sea level is returned unchanged.
        /// </summary>
        public float LowGround(int x, int z, float ground, float wetness)
        {
            int sea = terrain.SeaLevel;
            if (ground >= sea) return ground;
            float h = ground;
            if (wetness < 0)
            {
                // The last part is squeezed smoothly toward the greatest depth, so deep basins keep a rolling floor.
                float depth = Math.Max(1, sea - LowestDry), free = 0.6f * depth, rest = depth - free;
                if (sea - ground > free) h = sea - free - rest * (float)Math.Tanh((sea - ground - free) / rest);
            }
            float away = Math.Max(0, Math.Abs(wetness) - RimHalfWidth);
            // Wetness changes by about 0.03 to 0.06 per block, so this falls about as steeply as a natural shore, then faster.
            float rim = sea + 1 - away * (wetness < 0 ? 35 : 60) - 60 * away * away - 3 * (float)rimNoise.Noise(x, z) * Math.Min(1, away * 8);
            return Math.Max(h, Math.Min(sea, rim));
        }

        /// <summary>Wetness closer to 0 than this is rim.</summary>
        public const float RimHalfWidth = 0.06f;

        float Sample(double x, double z, bool distance)
        {
            double gx = x / Step, gz = z / Step;
            int i = (int)Math.Floor(gx), j = (int)Math.Floor(gz);
            float fx = (float)(gx - i), fz = (float)(gz - j);
            var tile = TileAt(Math.DivRem(i, Per, out int li), Math.DivRem(j, Per, out int lj));
            if (li < 0 || lj < 0) return 1;   // outside the world
            var v = distance ? tile.Distance : tile.Wet;
            int a = lj * (Per + 1) + li;
            return GameMath.BiLerp(v[a], v[a + 1], v[a + Per + 1], v[a + Per + 2], fx, fz);
        }

        Tile TileAt(int ti, int tj)
        {
            long key = RiverPlanner.Key(ti, tj);
            lock (sync)
            {
                if (tiles.TryGetValue(key, out var t)) return t;
                t = Build(ti, tj);
                if (tiles.Count > 1024) tiles.Clear();
                return tiles[key] = t;
            }
        }

        /// <summary>
        /// A climate that keeps a lake filled by rain alone. The hotter, the more rain that takes (evaporation). In hot
        /// land the limit is 50% rainfall, below which the game itself starts filling in shallow lakes.
        /// </summary>
        bool Rainy(int x, int z)
        {
            long key = RiverPlanner.Key(x >> 7, z >> 7);
            if (rainy.TryGetValue(key, out bool r)) return r;
            int cx = (x >> 7 << 7) + 64, cz = (z >> 7 << 7) + 64;
            float hot = ValleyClimate.Smooth(-5, 20, terrain.Temperature(cx, cz));
            r = terrain.Rain(cx, cz) >= config.LakeRainfall * 255 * (0.55f + 0.45f * hot);
            if (rainy.Count > 200000) rainy.Clear();
            return rainy[key] = r;
        }

        /// <summary>Low ground here lies under the groundwater.</summary>
        bool Soaked(int x, int z) => table != null && table.Natural(Math.Max(0, x), Math.Max(0, z)) >= terrain.SeaLevel;

        /// <summary>Steps of <see cref="Step"/> blocks to the nearest lake, sea or river, up to <see cref="Far"/>.</summary>
        internal float StepsToWater(int x, int z) => Sample(x, z, true);

        Tile Build(int ti, int tj)
        {
            // Everything that can affect a point of this tile: water spreading to it, then distances to that water.
            const int pad = Spread + Far + 2, n = Per + 1 + 2 * pad;
            int i0 = ti * Per - pad, j0 = tj * Per - pad;
            var low = new bool[n * n];
            var sea = new bool[n * n];
            Parallel.For(0, n, RiverPlanner.Threads, j =>
            {
                for (int i = 0; i < n; i++)
                {
                    int x = Math.Max(0, (i0 + i) * Step), z = Math.Max(0, (j0 + j) * Step), at = j * n + i;
                    float h = terrain.Height(x, z);
                    low[at] = h < terrain.SeaLevel - 1;   // GenTerra puts water on it
                    sea[at] = low[at] && terrain.IsSea(x, z, h);
                }
            });
            var river = Rivers(i0, j0, n);

            // Water spreads through low ground, further in some places than others, so a large lake ends in a winding shore.
            var cost = new float[n * n];
            var open = new PriorityQueue<int, float>();
            for (int at = 0; at < cost.Length; at++)
            {
                int x = (i0 + at % n) * Step, z = (j0 + at / n) * Step;
                bool source = sea[at] || low[at] && (river[at] || Rainy(x, z) || Soaked(x, z));
                cost[at] = source ? 0 : float.MaxValue;
                if (source) open.Enqueue(at, 0);
            }
            while (open.TryDequeue(out int from, out float c))
            {
                if (c > cost[from]) continue;
                int i = from % n, j = from / n;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= n || nj >= n || !low[nj * n + ni]) continue;
                        // Never less than 1 per step, so nothing beyond the margin can matter.
                        float next = c + (di != 0 && dj != 0 ? 1.4f : 1) * (1 + 0.6f * GameMath.Clamp((float)spreadNoise.Noise((i0 + ni) * Step, (j0 + nj) * Step), 0, 1));
                        if (next > Spread || next >= cost[nj * n + ni]) continue;
                        cost[nj * n + ni] = next;
                        open.Enqueue(nj * n + ni, next);
                    }
            }
            var wet = new bool[n * n];
            for (int at = 0; at < wet.Length; at++) wet[at] = cost[at] != float.MaxValue;

            var steps = new int[n * n];
            var queue = new Queue<int>();
            // Distance to water over any ground.
            for (int at = 0; at < steps.Length; at++)
            {
                steps[at] = wet[at] || river[at] ? 0 : int.MaxValue;
                if (steps[at] == 0) queue.Enqueue(at);
            }
            Flood(steps, queue, n, Far);

            var tile = new Tile();
            for (int lj = 0; lj <= Per; lj++)
                for (int li = 0; li <= Per; li++)
                {
                    int i = li + pad, j = lj + pad, at = j * n + i, to = lj * (Per + 1) + li;
                    tile.Distance[to] = Math.Min(Far, steps[at]);
                    tile.Wet[to] = low[at] ? (wet[at] ? 1 : -1) : HighGround(i, j, n, low, wet, river, i0, j0);
                }
            return tile;
        }

        /// <summary>
        /// Land above sea level is neither, but small hollows between grid points need an answer: the same as the low ground
        /// beside it, or what the climate gives where there is none.
        /// </summary>
        float HighGround(int i, int j, int n, bool[] low, bool[] wet, bool[] river, int i0, int j0)
        {
            if (river[j * n + i]) return 0.6f;
            bool besideWet = false, besideDry = false;
            for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int at = (j + dj) * n + i + di;
                    if (!low[at]) continue;
                    if (wet[at]) besideWet = true; else besideDry = true;
                }
            if (besideWet) return besideDry ? 0 : 0.4f;
            // Narrow bays of the sea stay bays, whatever the climate.
            int x = Math.Max(0, (i0 + i) * Step), z = Math.Max(0, (j0 + j) * Step);
            if (terrain.IsSea(x, z, terrain.SeaLevel - 10)) return besideDry ? 0 : 0.6f;
            if (besideDry) return -1;
            return Rainy(x, z) ? 0.4f : -1;
        }

        static void Flood(int[] steps, Queue<int> queue, int n, int limit)
        {
            while (queue.Count > 0)
            {
                int at = queue.Dequeue(), s = steps[at] + 1;
                if (s > limit) continue;
                int i = at % n, j = at / n;
                for (int dj = -1; dj <= 1; dj++)
                    for (int di = -1; di <= 1; di++)
                    {
                        int ni = i + di, nj = j + dj;
                        if (ni < 0 || nj < 0 || ni >= n || nj >= n) continue;
                        int to = nj * n + ni;
                        if (steps[to] <= s) continue;
                        steps[to] = s;
                        queue.Enqueue(to);
                    }
            }
        }

        /// <summary>
        /// Grid points close to a planned river, or to a channel that carries snowmelt in spring: its bed is dry most of the
        /// year, but the lakes it fills last. Other dry channels don't count.
        /// </summary>
        bool[] Rivers(int i0, int j0, int n)
        {
            var river = new bool[n * n];
            // One plan for the whole window: far cheaper than one for each region in it.
            int a0 = Math.Max(0, i0 * Step / RiverPlanner.Grid - 3), b0 = Math.Max(0, j0 * Step / RiverPlanner.Grid - 3);
            var plan = planner.PlanFor(a0, b0, (i0 + n) * Step / RiverPlanner.Grid + 3, (j0 + n) * Step / RiverPlanner.Grid + 3, config.DryValleys);
            foreach (var e in plan.Edges)
                if (e.Discharge > 0 || config.SnowmeltLakes && e.MeltDischarge > 0) MarkRiver(river, i0, j0, n, e.From.X, e.From.Z, e.To.X, e.To.Z, RiverReach + e.Width / 2);
            return river;
        }

        static void MarkRiver(bool[] river, int i0, int j0, int n, float ax, float az, float bx, float bz, float reach)
        {
            int iFrom = Math.Max(0, (int)Math.Floor((Math.Min(ax, bx) - reach) / Step) - i0), iTo = Math.Min(n - 1, (int)Math.Ceiling((Math.Max(ax, bx) + reach) / Step) - i0);
            int jFrom = Math.Max(0, (int)Math.Floor((Math.Min(az, bz) - reach) / Step) - j0), jTo = Math.Min(n - 1, (int)Math.Ceiling((Math.Max(az, bz) + reach) / Step) - j0);
            float dx = bx - ax, dz = bz - az, len2 = Math.Max(1, dx * dx + dz * dz);
            for (int j = jFrom; j <= jTo; j++)
                for (int i = iFrom; i <= iTo; i++)
                {
                    float px = (i0 + i) * Step - ax, pz = (j0 + j) * Step - az;
                    float t = GameMath.Clamp((px * dx + pz * dz) / len2, 0, 1);
                    float ex = px - t * dx, ez = pz - t * dz;
                    if (ex * ex + ez * ez <= reach * reach) river[j * n + i] = true;
                }
        }
    }
}

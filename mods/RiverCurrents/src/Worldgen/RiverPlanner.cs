using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace RiverCurrents.Worldgen
{
    /// <summary>
    /// Plans the river network on a coarse grid of nodes (one per <see cref="Grid"/> blocks), deterministically from the
    /// seed and the terrain estimate, so every chunk sees the same rivers no matter what order chunks generate in.
    ///
    /// - Each land node drains to its lowest neighbour (estimated height plus a gentle large-scale "drainage" slope that
    ///   lets rivers cross flat plains). The ordering key strictly falls along the way, so there are no loops.
    /// - Springs are a sprinkling of high, rainy nodes. Each spring's river follows the drainage to the sea, a lake
    ///   (a basin with no way down) or <see cref="MaxNodes"/> steps.
    /// - Where rivers meet they merge; a node's discharge is the number of springs upstream, and width grows with it.
    /// - Water level falls (never rises) downstream: two blocks under the estimated ground, at least the river below it,
    ///   and at most <see cref="MaxRisePerNode"/> above it, so steep ground gives steps (falls) and plains stay flat.
    /// </summary>
    public class RiverPlanner
    {
        public const int Grid = 64;
        public const int MaxNodes = 40;
        public const int MaxRisePerNode = 6;
        public const int MaxWidth = 15;

        readonly TerrainEstimate terrain;
        readonly long seed;
        readonly SimplexNoise drainage;
        public float SpringChance = 0.05f;

        readonly ConcurrentDictionary<long, NodeInfo> nodes = new ConcurrentDictionary<long, NodeInfo>();
        readonly ConcurrentDictionary<long, int[]> waterY = new ConcurrentDictionary<long, int[]>();
        readonly ConcurrentDictionary<long, RegionPlan> regions = new ConcurrentDictionary<long, RegionPlan>();

        public RiverPlanner(TerrainEstimate terrain, long seed)
        {
            this.terrain = terrain;
            this.seed = seed;
            drainage = new SimplexNoise(new double[] { 1.0, 0.5 }, new double[] { 1 / 2400.0, 1 / 900.0 }, seed + 7341);
        }

        public static long Key(int i, int j) => ((long)i << 32) ^ (uint)j;

        public class NodeInfo
        {
            public int I, J;
            public int X, Z;          // jittered block position
            public float Height;      // estimated ground
            public float Order;       // drainage key (strictly falls downstream)
            public bool Sea;          // at or below sea level
            public bool Spring;
            public long Next;         // downstream node key, or long.MinValue at an end
            public bool IsEnd => Next == long.MinValue;
        }

        uint Hash(int i, int j, int salt)
        {
            unchecked
            {
                uint h = (uint)(i * 73856093) ^ (uint)(j * 19349663) ^ (uint)(salt * 83492791) ^ (uint)seed ^ (uint)(seed >> 32);
                h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
                return h;
            }
        }

        float Hash01(int i, int j, int salt) => (Hash(i, j, salt) & 0xffffff) / (float)0x1000000;

        public NodeInfo Node(int i, int j)
        {
            long key = Key(i, j);
            if (nodes.TryGetValue(key, out var n)) return n;
            n = new NodeInfo { I = i, J = j };
            n.X = i * Grid + 8 + (int)(Hash01(i, j, 1) * (Grid - 16));
            n.Z = j * Grid + 8 + (int)(Hash01(i, j, 2) * (Grid - 16));
            n.Height = terrain.Height(n.X, n.Z);
            n.Sea = n.Height <= terrain.SeaLevel - 1;
            float d = (float)drainage.Noise(n.X, n.Z);
            n.Order = n.Height + 6f * d + Hash01(i, j, 3) * 0.01f;
            n.Next = long.MinValue;
            if (nodes.Count > 400000) nodes.Clear();
            nodes[key] = n;

            if (!n.Sea)
            {
                NodeInfo best = null;
                for (int di = -1; di <= 1; di++)
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        if (di == 0 && dj == 0) continue;
                        var m = Peek(i + di, j + dj);
                        if (best == null || m.Order < best.Order) best = m;
                    }
                if (best != null && best.Order < n.Order) n.Next = Key(best.I, best.J);
                n.Spring = Hash01(i, j, 4) < SpringChance && n.Height >= terrain.SeaLevel + 8 && terrain.Rain(n.X, n.Z) >= 60;
            }
            return n;
        }

        // Node position and order without resolving its own neighbours (avoids recursion).
        NodeInfo Peek(int i, int j)
        {
            long key = Key(i, j);
            if (nodes.TryGetValue(key, out var n)) return n;
            var p = new NodeInfo { I = i, J = j };
            p.X = i * Grid + 8 + (int)(Hash01(i, j, 1) * (Grid - 16));
            p.Z = j * Grid + 8 + (int)(Hash01(i, j, 2) * (Grid - 16));
            p.Height = terrain.Height(p.X, p.Z);
            p.Sea = p.Height <= terrain.SeaLevel - 1;
            p.Order = p.Height + 6f * (float)drainage.Noise(p.X, p.Z) + Hash01(i, j, 3) * 0.01f;
            return p;
        }

        NodeInfo NodeByKey(long key) => Node((int)(key >> 32), (int)(key & 0xffffffff));

        /// <summary>Water surface Y at a node (fixed by the path below it).</summary>
        public int WaterY(NodeInfo n)
        {
            // Walk down to the end, then come back up setting levels.
            var path = new List<NodeInfo> { n };
            var cur = n;
            while (!cur.IsEnd && path.Count < 400)
            {
                if (waterY.TryGetValue(Key(cur.I, cur.J), out _)) break;
                cur = NodeByKey(cur.Next);
                path.Add(cur);
            }

            int level;
            var last = path[path.Count - 1];
            if (waterY.TryGetValue(Key(last.I, last.J), out int[] known)) level = known[0];
            else
            {
                level = last.Sea ? terrain.SeaLevel - 1 : Math.Max(terrain.SeaLevel - 1, (int)Math.Floor(last.Height) - 2);
                waterY[Key(last.I, last.J)] = new[] { level };
            }

            for (int k = path.Count - 2; k >= 0; k--)
            {
                var p = path[k];
                int own = p.Sea ? terrain.SeaLevel - 1 : (int)Math.Floor(p.Height) - 2;
                level = GameMath.Clamp(own, level, level + MaxRisePerNode);
                waterY[Key(p.I, p.J)] = new[] { level };
            }
            if (waterY.Count > 400000) waterY.Clear();
            return waterY[Key(n.I, n.J)][0];
        }

        public static int WidthFor(int discharge) => GameMath.Clamp((int)Math.Round(1 + 2 * Math.Sqrt(discharge)), 3, MaxWidth);

        /// <summary>One edge of the network (node to its downstream node) with its discharge.</summary>
        public class Edge
        {
            public NodeInfo From, To;
            public int Discharge;
        }

        public class RegionPlan
        {
            public List<Edge> Edges = new List<Edge>();
            /// <summary>Downstream edge of each node in the plan, by node key.</summary>
            public Dictionary<long, Edge> OutOf = new Dictionary<long, Edge>();
            /// <summary>Upstream edges of each node, by node key.</summary>
            public Dictionary<long, List<Edge>> Into = new Dictionary<long, List<Edge>>();
        }

        /// <summary>
        /// All river edges near a square area (in node coordinates, inclusive), with full discharge:
        /// every spring that could reach the area is traced.
        /// </summary>
        public RegionPlan PlanFor(int i0, int j0, int i1, int j1)
        {
            long key = Key(i0, j0) ^ ((long)(i1 - i0) << 56);
            if (regions.TryGetValue(key, out var plan)) return plan;

            plan = new RegionPlan();
            var discharge = new Dictionary<long, int>();
            var edgeNodes = new Dictionary<long, (NodeInfo, NodeInfo)>();
            int r = MaxNodes + 1;
            for (int i = i0 - r; i <= i1 + r; i++)
            {
                for (int j = j0 - r; j <= j1 + r; j++)
                {
                    var s = Node(i, j);
                    if (!s.Spring) continue;
                    var cur = s;
                    for (int step = 0; step < MaxNodes && !cur.IsEnd; step++)
                    {
                        var next = NodeByKey(cur.Next);
                        long ek = Key(cur.I, cur.J);
                        discharge[ek] = discharge.TryGetValue(ek, out int q) ? q + 1 : 1;
                        edgeNodes[ek] = (cur, next);
                        if (cur.Sea) break;
                        cur = next;
                    }
                }
            }

            foreach (var kv in edgeNodes)
            {
                var (from, to) = kv.Value;
                bool near = (from.I >= i0 - 1 && from.I <= i1 + 1 && from.J >= j0 - 1 && from.J <= j1 + 1)
                         || (to.I >= i0 - 1 && to.I <= i1 + 1 && to.J >= j0 - 1 && to.J <= j1 + 1);
                if (!near) continue;
                var e = new Edge { From = from, To = to, Discharge = discharge[kv.Key] };
                plan.Edges.Add(e);
                plan.OutOf[Key(from.I, from.J)] = e;
                long tk = Key(to.I, to.J);
                if (!plan.Into.TryGetValue(tk, out var list)) plan.Into[tk] = list = new List<Edge>();
                list.Add(e);
            }

            if (regions.Count > 256) regions.Clear();
            regions[key] = plan;
            return plan;
        }
    }
}

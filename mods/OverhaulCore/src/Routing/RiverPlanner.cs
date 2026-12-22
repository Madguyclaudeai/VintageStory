using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace OverhaulCore.Routing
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
        public const int MaxNodes = 64;
        public const int MaxRisePerNode = 6;
        /// <summary>Water surface below the estimated ground: deep enough that the river is cut in where the estimate runs high.</summary>
        public const int BelowGround = 5;
        public const int MaxWidth = 15;
        /// <summary>Rainfall (0-255) a spring needs.</summary>
        public const int MinSpringRain = 60;
        /// <summary>A dry channel head whose yearly average is at most this many degrees C, at its own height, has a snowy winter and carries meltwater in spring.</summary>
        public const float MeltTemperature = 3;
        /// <summary>Rainfall (0-255) that head needs for enough snow to fall.</summary>
        public const int MinMeltRain = 40;

        readonly IRoutingTerrain terrain;
        readonly long seed;
        readonly SimplexNoise drainage;
        public float SpringChance = 0.05f;
        /// <summary>
        /// Chance that a high node without a spring starts a channel with no river of its own: a side valley, or a desert
        /// wash. It follows the same drainage and may join a river. These channels only appear in plans asked for with
        /// <c>dry: true</c>; plain river plans never contain them.
        /// </summary>
        public float DrySpringChance = 0.06f;
        /// <summary>Optional: lets another mod cut rivers deeper. Without it, water levels are River Currents' own.</summary>
        public IRiverProfile Profile;

        readonly ConcurrentDictionary<long, NodeInfo> nodes = new ConcurrentDictionary<long, NodeInfo>();
        readonly ConcurrentDictionary<long, int[]> waterY = new ConcurrentDictionary<long, int[]>();
        readonly ConcurrentDictionary<(int, int, int, int, bool), RegionPlan> regions = new ConcurrentDictionary<(int, int, int, int, bool), RegionPlan>();

        public RiverPlanner(IRoutingTerrain terrain, long seed)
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
            public bool DrySpring;    // head of a dry channel, only used by dry plans
            public bool Melt;         // a DrySpring high and cold enough to feed its channel with snowmelt
            public long RawNext;      // steepest-descent neighbour, or long.MinValue at a pit or the sea
            public long Next = long.MinValue;   // downstream node after breaching pits (see NextOf)
            public bool NextResolved;
            public long Pit = long.MinValue;     // where plain descent from here ends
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

        public float Hash01(int i, int j, int salt) => (Hash(i, j, salt) & 0xffffff) / (float)0x1000000;

        public NodeInfo Node(int i, int j)
        {
            long key = Key(i, j);
            if (nodes.TryGetValue(key, out var n)) return n;
            n = new NodeInfo { I = i, J = j };
            n.X = i * Grid + 8 + (int)(Hash01(i, j, 1) * (Grid - 16));
            n.Z = j * Grid + 8 + (int)(Hash01(i, j, 2) * (Grid - 16));
            n.Height = terrain.Height(n.X, n.Z);
            n.Sea = terrain.IsSea(n.X, n.Z, n.Height);
            float d = (float)drainage.Noise(n.X, n.Z);
            n.Order = n.Height + 6f * d + Hash01(i, j, 3) * 0.01f;
            n.RawNext = long.MinValue;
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
                if (best != null && best.Order < n.Order) n.RawNext = Key(best.I, best.J);
                bool high = n.Height >= terrain.SeaLevel + 8;
                n.Spring = Hash01(i, j, 4) < SpringChance && high && terrain.Rain(n.X, n.Z) >= MinSpringRain;
                n.DrySpring = !n.Spring && high && Hash01(i, j, 5) < DrySpringChance;
                // The game cools by 1 degree C per about 6.4 blocks of height.
                n.Melt = n.DrySpring && terrain.Temperature(n.X, n.Z) - (n.Height - terrain.SeaLevel) / 6.4f <= MeltTemperature
                    && terrain.Rain(n.X, n.Z) >= MinMeltRain;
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
            p.Sea = terrain.IsSea(p.X, p.Z, p.Height);
            p.Order = p.Height + 6f * (float)drainage.Noise(p.X, p.Z) + Hash01(i, j, 3) * 0.01f;
            return p;
        }

        readonly ConcurrentDictionary<long, Dictionary<long, long>> breaches = new ConcurrentDictionary<long, Dictionary<long, long>>();

        /// <summary>Where plain steepest descent from n ends (a pit or the sea), memoised along the way.</summary>
        long PitOf(NodeInfo n)
        {
            if (n.Pit != long.MinValue) return n.Pit;
            var path = new List<NodeInfo>();
            var cur = n;
            long pit;
            while (true)
            {
                if (cur.Pit != long.MinValue) { pit = cur.Pit; break; }
                path.Add(cur);
                if (cur.RawNext == long.MinValue || path.Count > 300) { pit = Key(cur.I, cur.J); break; }
                cur = NodeByKey(cur.RawNext);
            }
            foreach (var p in path) p.Pit = pit;
            return pit;
        }

        /// <summary>
        /// Downstream node of n. Plain descent, except that a pit (a basin with no way down) is breached the way water
        /// would: it fills to its lowest rim and spills over it. The spill route is found by a priority flood from the
        /// pit (lowest drainage key first) until it reaches a node that drains somewhere else; the route's nodes then
        /// point along it. Each pit's route depends only on the pit, so every chunk agrees.
        /// </summary>
        public long NextOf(NodeInfo n)
        {
            if (n.NextResolved) return n.Next;
            long result = n.RawNext;
            if (!n.Sea)
            {
                long pitKey = PitOf(n);
                var pit = NodeByKey(pitKey);
                if (!pit.Sea)
                {
                    var route = Breach(pit);
                    if (route != null && route.TryGetValue(Key(n.I, n.J), out long over)) result = over;
                }
            }
            n.Next = result;
            n.NextResolved = true;
            return result;
        }

        Dictionary<long, long> Breach(NodeInfo pit)
        {
            long pk = Key(pit.I, pit.J);
            if (breaches.TryGetValue(pk, out var route)) return route;
            var parent = new Dictionary<long, long> { [pk] = long.MinValue };
            var open = new SortedSet<(float, long)>();
            open.Add((pit.Order, pk));
            long spill = long.MinValue;
            int visited = 0;
            while (open.Count > 0 && visited < 400)
            {
                var (ord, key) = open.Min;
                open.Remove(open.Min);
                visited++;
                var x = NodeByKey(key);
                if (key != pk && (x.Sea || PitOf(x) != pk)) { spill = key; break; }
                for (int di = -1; di <= 1; di++)
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        if (di == 0 && dj == 0) continue;
                        long nk = Key(x.I + di, x.J + dj);
                        if (parent.ContainsKey(nk)) continue;
                        parent[nk] = key;
                        var nb = Node(x.I + di, x.J + dj);
                        open.Add((nb.Order, nk));
                    }
            }

            route = null;
            if (spill != long.MinValue)
            {
                // Walk back from the spill point to the pit; each node on the way points one step toward the spill.
                route = new Dictionary<long, long>();
                long child = spill, cur = parent[spill];
                while (cur != long.MinValue)
                {
                    route[cur] = child;
                    child = cur;
                    cur = parent[cur];
                }
            }
            breaches[pk] = route;
            return route;
        }

        public NodeInfo NodeByKey(long key) => Node((int)(key >> 32), (int)(key & 0xffffffff));

        /// <summary>Water surface Y at a node (fixed by the path below it).</summary>
        public int WaterY(NodeInfo n)
        {
            lock (this) return WaterYLocked(n);
        }

        int WaterYLocked(NodeInfo n)
        {
            // Walk down to the end, then come back up setting levels.
            var path = new List<NodeInfo> { n };
            var cur = n;
            while (NextOf(cur) != long.MinValue && path.Count < 400)
            {
                if (waterY.TryGetValue(Key(cur.I, cur.J), out _)) break;
                cur = NodeByKey(NextOf(cur));
                if (path.Contains(cur)) break;
                path.Add(cur);
            }

            int level;
            var last = path[path.Count - 1];
            if (waterY.TryGetValue(Key(last.I, last.J), out int[] known)) level = known[0];
            else
            {
                level = last.Sea ? terrain.SeaLevel - 1 : Math.Max(terrain.SeaLevel - 1, (int)Math.Floor(last.Height) - BelowGround);
                waterY[Key(last.I, last.J)] = new[] { level };
            }

            for (int k = path.Count - 2; k >= 0; k--)
            {
                var p = path[k];
                int own = p.Sea ? terrain.SeaLevel - 1 : (int)Math.Floor(p.Height) - BelowGround;
                int rise = MaxRisePerNode;
                if (Profile != null && !p.Sea)
                {
                    own -= Profile.ExtraDepth(p);
                    rise = Math.Max(MaxRisePerNode, Profile.MaxRise(p, own - level));
                }
                level = GameMath.Clamp(own, level, level + rise);
                waterY[Key(p.I, p.J)] = new[] { level };
            }
            int result = waterY[Key(n.I, n.J)][0];
            if (waterY.Count > 400000) waterY.Clear();
            return result;
        }

        public static int WidthFor(int discharge) => GameMath.Clamp((int)Math.Round(1 + 2 * Math.Sqrt(discharge)), 3, MaxWidth);

        /// <summary>One edge of the network (node to its downstream node) with its discharge.</summary>
        public class Edge
        {
            public NodeInfo From, To;
            /// <summary>Springs upstream; 0 on an edge only dry channels use.</summary>
            public int Discharge;
            /// <summary>Dry channel heads upstream (dry plans only).</summary>
            public int DryDischarge;
            /// <summary>How many of those dry heads are fed by snowmelt.</summary>
            public int MeltDischarge;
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
        /// <param name="dry">Also include dry channels (edges whose Discharge is 0).</param>
        public RegionPlan PlanFor(int i0, int j0, int i1, int j1, bool dry = false)
        {
            lock (this) return PlanForLocked(i0, j0, i1, j1, dry);
        }

        RegionPlan PlanForLocked(int i0, int j0, int i1, int j1, bool dry)
        {
            var key = (i0, j0, i1, j1, dry);
            if (regions.TryGetValue(key, out var plan)) return plan;

            plan = new RegionPlan();
            var discharge = new Dictionary<long, (int wet, int dry, int melt)>();
            var edgeNodes = new Dictionary<long, (NodeInfo, NodeInfo)>();
            int r = MaxNodes + 1;
            for (int i = i0 - r; i <= i1 + r; i++)
            {
                for (int j = j0 - r; j <= j1 + r; j++)
                {
                    var s = Node(i, j);
                    if (!s.Spring && !(dry && s.DrySpring)) continue;
                    var cur = s;
                    var seen = new HashSet<long>();
                    for (int step = 0; step < MaxNodes && NextOf(cur) != long.MinValue; step++)
                    {
                        if (!seen.Add(Key(cur.I, cur.J))) break;
                        var next = NodeByKey(NextOf(cur));
                        long ek = Key(cur.I, cur.J);
                        discharge.TryGetValue(ek, out var q);
                        discharge[ek] = s.Spring ? (q.wet + 1, q.dry, q.melt) : (q.wet, q.dry + 1, q.melt + (s.Melt ? 1 : 0));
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
                var e = new Edge { From = from, To = to, Discharge = discharge[kv.Key].wet, DryDischarge = discharge[kv.Key].dry, MeltDischarge = discharge[kv.Key].melt };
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

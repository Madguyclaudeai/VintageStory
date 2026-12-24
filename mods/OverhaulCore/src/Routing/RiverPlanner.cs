using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading.Tasks;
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
        public const int MaxNodes = 80;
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
        /// <summary>Optional: courses that are fixed before anything else. Set it before the first plan.</summary>
        public GreatRivers Great;

        readonly ConcurrentDictionary<long, NodeInfo> nodes = new ConcurrentDictionary<long, NodeInfo>(PlaceKeys.Comparer);
        readonly ConcurrentDictionary<long, int[]> waterY = new ConcurrentDictionary<long, int[]>(PlaceKeys.Comparer);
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
            internal NodeInfo NextNode;
            /// <summary>False while only position, height and order are known.</summary>
            internal volatile bool Resolved;
            public long Pit = long.MinValue;     // where plain descent from here ends
            /// <summary>Lowest ground between here and the next node downstream; MaxValue until asked for.</summary>
            internal float Low = float.MaxValue;
            /// <summary>Set where a great river runs through.</summary>
            public GreatRivers.Course? Great;
            /// <summary>On the spill route of a hollow: that hollow's height, which the water must be able to run out of.</summary>
            internal float Spill = float.MaxValue;
        }

        /// <summary>Whether a node lies in the sea, great rivers aside.</summary>
        internal bool IsSeaNode(int i, int j)
        {
            int x = i * Grid + Grid / 2, z = j * Grid + Grid / 2;
            return terrain.IsSea(x, z, terrain.Height(x, z));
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
            var n = Peek(i, j);
            if (n.Resolved) return n;
            if (n.Great != null) n.Spring = true;   // always a river, however dry the land
            else if (!n.Sea)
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
            n.Resolved = true;
            return n;
        }

        /// <summary>
        /// Works out the heights of an area on several threads. They are most of the work, don't depend on each other, and
        /// would otherwise hold up the first chunks of a world.
        /// </summary>
        void Prepare(int i0, int j0, int i1, int j1)
        {
            // Nodes are made in blocks of 16, so an area that was prepared before costs nothing.
            var todo = new List<(int, int)>();
            for (int a = i0 >> 4; a <= i1 >> 4; a++)
                for (int b = j0 >> 4; b <= j1 >> 4; b++)
                    if (!nodes.ContainsKey(Key(a * 16, b * 16)) || !nodes.ContainsKey(Key(a * 16 + 15, b * 16 + 15))) todo.Add((a, b));
            if (todo.Count == 0) return;
            Parallel.ForEach(todo, Threads, block =>
            {
                for (int i = 0; i < 16; i++)
                    for (int j = 0; j < 16; j++) Peek(block.Item1 * 16 + i, block.Item2 * 16 + j);
            });
        }

        /// <summary>Leaves processor cores for the rest of the server.</summary>
        public static readonly ParallelOptions Threads = new ParallelOptions { MaxDegreeOfParallelism = GameMath.Clamp(Environment.ProcessorCount - 2, 1, 6) };

        // Node position and order without looking at its neighbours (avoids recursion).
        NodeInfo Peek(int i, int j)
        {
            long key = Key(i, j);
            if (nodes.TryGetValue(key, out var n)) return n;
            var course = default(GreatRivers.Course);
            n = new NodeInfo { I = i, J = j, RawNext = long.MinValue };
            n.X = i * Grid + 8 + (int)(Hash01(i, j, 1) * (Grid - 16));
            n.Z = j * Grid + 8 + (int)(Hash01(i, j, 2) * (Grid - 16));
            bool great = Great != null && Great.TryGet(key, out course);
            if (great) { n.X = course.X; n.Z = course.Z; }
            n.Height = terrain.Height(n.X, n.Z);
            n.Sea = terrain.IsSea(n.X, n.Z, n.Height);
            n.Order = n.Height + 6f * (float)drainage.Noise(n.X, n.Z) + Hash01(i, j, 3) * 0.01f;
            if (great)
            {
                // Lower than anything around it, so whatever comes near flows in, and lower still toward the mouth.
                n.Great = course;
                n.Sea = false;
                n.Order = terrain.SeaLevel - 100 + course.Index * 0.002f;
                n.RawNext = course.Next;
                n.Pit = course.Mouth;
            }
            // Two threads may get here at once: everyone must use the same object.
            return nodes.GetOrAdd(key, n);
        }

        readonly ConcurrentDictionary<long, Dictionary<long, long>> breaches = new ConcurrentDictionary<long, Dictionary<long, long>>(PlaceKeys.Comparer);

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
        /// would: it fills to its lowest rim and spills over it, on and on until it reaches a basin with a lower pit, or the
        /// sea. The nodes on that spill route point along it.
        ///
        /// Where the routes of several pits share a node, the lowest pit's route wins. That rules out loops: a route only
        /// runs through basins at least as high as its own pit and ends in a lower one, so the lowest pit whose basin or
        /// route the water is in never rises along the way.
        /// </summary>
        public long NextOf(NodeInfo n)
        {
            if (n.NextResolved) return n.Next;
            long result = n.RawNext;
            if (!n.Sea && n.Great == null && RoutesAt(n).TryGetValue(Key(n.I, n.J), out var over))
            {
                result = over.next;
                n.Spill = over.spill;
            }
            n.Next = result;
            n.NextResolved = true;
            return result;
        }

        /// <summary>How far a spill route may go from its pit, in nodes. A basin with no way out within that keeps its water.</summary>
        const int BreachReach = 16;
        const int RouteTile = 16;
        readonly ConcurrentDictionary<long, Dictionary<long, (float order, long pit, long next, float spill)>> routeTiles = new ConcurrentDictionary<long, Dictionary<long, (float, long, long, float)>>(PlaceKeys.Comparer);

        /// <summary>The spill route at every node of n's tile that lies on one.</summary>
        Dictionary<long, (float order, long pit, long next, float spill)> RoutesAt(NodeInfo n)
        {
            int ti = (int)Math.Floor(n.I / (double)RouteTile), tj = (int)Math.Floor(n.J / (double)RouteTile);
            long tk = Key(ti, tj);
            if (routeTiles.TryGetValue(tk, out var tile)) return tile;
            tile = new Dictionary<long, (float order, long pit, long next, float spill)>(PlaceKeys.Comparer);
            int i0 = ti * RouteTile, j0 = tj * RouteTile;
            for (int i = i0 - BreachReach; i < i0 + RouteTile + BreachReach; i++)
                for (int j = j0 - BreachReach; j < j0 + RouteTile + BreachReach; j++)
                {
                    var pit = Node(i, j);
                    if (pit.Sea || pit.RawNext != long.MinValue) continue;
                    var route = Breach(pit);
                    if (route == null) continue;
                    long pk = Key(i, j);
                    foreach (var kv in route)
                    {
                        int ni = (int)(kv.Key >> 32) - i0, nj = (int)(kv.Key & 0xffffffff) - j0;
                        if (ni < 0 || nj < 0 || ni >= RouteTile || nj >= RouteTile) continue;
                        // The lowest pit decides where the water goes; the lowest hollow that drains here, how deep it runs.
                        if (!tile.TryGetValue(kv.Key, out var had)) tile[kv.Key] = (pit.Order, pk, kv.Value, pit.Height);
                        else
                        {
                            float low = Math.Min(had.spill, pit.Height);
                            tile[kv.Key] = (pit.Order, pk).CompareTo((had.order, had.pit)) < 0 ? (pit.Order, pk, kv.Value, low) : (had.order, had.pit, had.next, low);
                        }
                    }
                }
            if (routeTiles.Count > 4000) routeTiles.Clear();
            return routeTiles[tk] = tile;
        }

        /// <summary>
        /// The spill route of a pit: each node on it and the node after it. Null when no lower basin is in reach. Found by a
        /// priority flood from the pit (lowest drainage key first), so it depends only on the pit and every chunk agrees.
        /// </summary>
        Dictionary<long, long> Breach(NodeInfo pit)
        {
            long pk = Key(pit.I, pit.J);
            if (breaches.TryGetValue(pk, out var route)) return route;
            const int side = 2 * BreachReach + 1;
            var parent = new int[side * side];   // index of the node each node was reached from, plus 1; 0 = not reached
            const int start = BreachReach * side + BreachReach;
            parent[start] = start + 1;
            var open = new PriorityQueue<int, (float, int)>();
            open.Enqueue(start, (pit.Order, start));
            int spill = -1;
            NodeInfo At(int at) => Node(pit.I + at % side - BreachReach, pit.J + at / side - BreachReach);
            while (open.TryDequeue(out int at, out _))
            {
                var x = At(at);
                if (at != start && (x.Sea || IsLower(PitOf(x), pit))) { spill = at; break; }
                int ai = at % side, aj = at / side;
                for (int di = -1; di <= 1; di++)
                    for (int dj = -1; dj <= 1; dj++)
                    {
                        int ni = ai + di, nj = aj + dj;
                        if (ni < 0 || nj < 0 || ni >= side || nj >= side) continue;
                        int to = nj * side + ni;
                        if (parent[to] != 0) continue;
                        parent[to] = at + 1;
                        open.Enqueue(to, (Peek(x.I + di, x.J + dj).Order, to));
                    }
            }

            route = null;
            if (spill >= 0)
            {
                // Walk back from the spill point to the pit; each node on the way points one step toward the spill.
                route = new Dictionary<long, long>(PlaceKeys.Comparer);
                int child = spill;
                while (child != start)
                {
                    int cur = parent[child] - 1;
                    var a = At(cur);
                    var b = At(child);
                    route[Key(a.I, a.J)] = Key(b.I, b.J);
                    child = cur;
                }
                // Past the spill point the water follows the plain way down. While that is still higher than the hollow it
                // belongs to the route too, or the far slope of the rim would hold the river up all the way back.
                for (var x = At(spill); !x.Sea && x.RawNext != long.MinValue && x.Height > pit.Height; x = NodeByKey(x.RawNext))
                {
                    if (Math.Abs(x.I - pit.I) > BreachReach || Math.Abs(x.J - pit.J) > BreachReach) break;
                    route[Key(x.I, x.J)] = x.RawNext;
                }
            }
            if (breaches.Count > 100000) breaches.Clear();
            breaches[pk] = route;
            return route;
        }

        bool IsLower(long pitKey, NodeInfo than)
        {
            var p = NodeByKey(pitKey);
            return p.Sea || (p.Order, pitKey).CompareTo((than.Order, Key(than.I, than.J))) < 0;
        }

        /// <summary>The node downstream of n, or null where its water ends.</summary>
        NodeInfo Downstream(NodeInfo n)
        {
            if (n.NextNode != null) return n.NextNode;
            long next = NextOf(n);
            return next == long.MinValue ? null : n.NextNode = NodeByKey(next);
        }

        public NodeInfo NodeByKey(long key) => Node((int)(key >> 32), (int)(key & 0xffffffff));

        /// <summary>Water surface Y at a node (fixed by the path below it).</summary>
        public int WaterY(NodeInfo n)
        {
            lock (this) return WaterYLocked(n);
        }

        /// <summary>
        /// The ground the water at n must stay under: the lowest on the way to the next node, so that no stretch of river
        /// runs above the land beside it, and on a spill route no higher than the hollow it drains, so that the river cuts
        /// through the rim instead of filling the hollow up to it.
        /// </summary>
        float LowGround(NodeInfo n)
        {
            if (n.Low != float.MaxValue) return n.Low;
            float low = n.Height;
            var next = Downstream(n);
            if (next != null && !next.Sea)
                for (int k = 1; k <= 3; k++) low = Math.Min(low, terrain.Height(n.X + (next.X - n.X) * k / 4, n.Z + (next.Z - n.Z) * k / 4));
            return n.Low = Math.Min(low, n.Spill);
        }

        /// <summary>How far down its path a level is worked out when no end or known level comes first, in nodes.</summary>
        const int LevelReach = 400;
        /// <summary>A level this many nodes above the cut no longer depends on where the cut was.</summary>
        const int LevelSettled = 200;

        int WaterYLocked(NodeInfo n)
        {
            // Walk down to the end, then come back up setting levels.
            var path = new List<NodeInfo> { n };
            var seen = new HashSet<NodeInfo> { n };
            var cur = n;
            bool cut = false;
            while (cur.Great == null && !waterY.ContainsKey(Key(cur.I, cur.J)))
            {
                var next = Downstream(cur);
                if (next == null || !seen.Add(next)) break;
                path.Add(cur = next);
                if (path.Count >= LevelReach) { cut = !waterY.ContainsKey(Key(cur.I, cur.J)) && Downstream(cur) != null; break; }
            }

            int level;
            var last = path[path.Count - 1];
            if (last.Great is { } great) level = terrain.SeaLevel - 1 + great.Climb;
            else if (waterY.TryGetValue(Key(last.I, last.J), out int[] known)) level = known[0];
            else if (cut)
            {
                // The path goes on. The ground here may be a rim the water has yet to cut through, so its height says nothing
                // about the level; starting low does no harm, because levels climb to the ground within a few nodes.
                level = terrain.SeaLevel - 1;
            }
            else
            {
                level = last.Sea ? terrain.SeaLevel - 1 : Math.Max(terrain.SeaLevel - 1, (int)Math.Floor(last.Height) - BelowGround);
                waterY[Key(last.I, last.J)] = new[] { level };
            }

            for (int k = path.Count - 2; k >= 0; k--)
            {
                var p = path[k];
                int own = p.Sea ? terrain.SeaLevel - 1 : (int)Math.Floor(LowGround(p)) - BelowGround;
                int rise = MaxRisePerNode;
                if (Profile != null && !p.Sea)
                {
                    own -= Profile.ExtraDepth(p);
                    rise = Math.Max(MaxRisePerNode, Profile.MaxRise(p, own - level));
                }
                level = GameMath.Clamp(own, level, level + rise);
                if (!cut || path.Count - 1 - k >= LevelSettled) waterY[Key(p.I, p.J)] = new[] { level };
            }
            if (waterY.Count > 400000) waterY.Clear();
            return level;
        }

        /// <summary>Widest a river gets without being one of the <see cref="GreatRivers"/>.</summary>
        public const int MaxCommonWidth = 32;
        /// <summary>Width of a great river where it begins, and at its mouth.</summary>
        public const int GreatWidth = 40, MaxGreatWidth = 96;

        /// <summary>
        /// Water width in blocks for a number of springs upstream, great rivers aside. A single spring is a creek of 2.
        /// See <see cref="Edge.Width"/> for the width of a stretch in a plan.
        /// </summary>
        public static float ChannelWidth(int discharge) => discharge <= 1 ? 2 : Math.Min(MaxCommonWidth, 1 + 2 * (float)Math.Sqrt(discharge));

        /// <summary>The older, narrower width, 3 to <see cref="MaxWidth"/>. Kept for mods that were built with it.</summary>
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
            /// <summary>Width of the water in blocks, or of the bed on an edge only dry channels use.</summary>
            public float Width;
            /// <summary>0 on ordinary rivers. On one of the few great rivers it grows from a little over 0 to 1 at the mouth.</summary>
            public float Great;
        }

        public class RegionPlan
        {
            public List<Edge> Edges = new List<Edge>();
            /// <summary>Downstream edge of each node in the plan, by node key.</summary>
            public Dictionary<long, Edge> OutOf = new Dictionary<long, Edge>(PlaceKeys.Comparer);
            /// <summary>Upstream edges of each node, by node key.</summary>
            public Dictionary<long, List<Edge>> Into = new Dictionary<long, List<Edge>>(PlaceKeys.Comparer);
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

            if (nodes.Count > 400000) nodes.Clear();
            plan = new RegionPlan();
            var discharge = new Dictionary<long, (int wet, int dry, int melt)>(PlaceKeys.Comparer);
            var from = new Dictionary<long, NodeInfo>(PlaceKeys.Comparer);
            bool Near(NodeInfo n) => n.I >= i0 - 1 && n.I <= i1 + 1 && n.J >= j0 - 1 && n.J <= j1 + 1;
            int r = MaxNodes + 1;
            Prepare(i0 - r - 2 * BreachReach, j0 - r - 2 * BreachReach, i1 + r + 2 * BreachReach, j1 + r + 2 * BreachReach);
            for (int i = i0 - r; i <= i1 + r; i++)
            {
                for (int j = j0 - r; j <= j1 + r; j++)
                {
                    var s = Node(i, j);
                    if (!s.Spring && !(dry && s.DrySpring)) continue;
                    // Routes never loop (see NextOf), so following them is enough.
                    var cur = s;
                    for (int step = 0; step < MaxNodes && !cur.Sea; step++)
                    {
                        var next = Downstream(cur);
                        if (next == null) break;
                        if (Near(cur) || Near(next))
                        {
                            long ek = Key(cur.I, cur.J);
                            discharge.TryGetValue(ek, out var q);
                            discharge[ek] = s.Spring ? (q.wet + 1, q.dry, q.melt) : (q.wet, q.dry + 1, q.melt + (s.Melt ? 1 : 0));
                            from[ek] = cur;
                        }
                        cur = next;
                    }
                }
            }

            foreach (var kv in from)
            {
                var (wet, dryHeads, melt) = discharge[kv.Key];
                var e = new Edge { From = kv.Value, To = Downstream(kv.Value), Discharge = wet, DryDischarge = dryHeads, MeltDischarge = melt };
                if (e.From.Great is { } course)
                {
                    e.Great = Math.Max(0.01f, course.Size);
                    e.Width = GreatWidth + (MaxGreatWidth - GreatWidth) * course.Size;
                }
                else e.Width = ChannelWidth(wet > 0 ? wet : dryHeads);
                plan.Edges.Add(e);
                plan.OutOf[kv.Key] = e;
                long tk = Key(e.To.I, e.To.J);
                if (!plan.Into.TryGetValue(tk, out var list)) plan.Into[tk] = list = new List<Edge>();
                list.Add(e);
            }

            if (regions.Count > 256) regions.Clear();
            regions[key] = plan;
            return plan;
        }
    }
}

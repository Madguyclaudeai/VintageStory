using System.Collections.Concurrent;
using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;
using OverhaulCore.Routing;

namespace RiverCurrents.Worldgen
{
    /// <summary>
    /// Carves the planned rivers into each new chunk column right after GenTerra (before rock strata, caves and soil),
    /// and fills them with flowing river water. Runs only for newly generated chunks.
    /// </summary>
    public class RiverWorldgen : ModSystem
    {
        ICoreServerAPI sapi;
        RiverRouting routing;
        TerrainEstimate terrain;
        RiverPlanner planner;
        int rockId, springId, lakeWaterId, freshPlaceholderId, saltPlaceholderId;

        /// <summary>
        /// River water waiting to be put in place. Vanilla's block layer pass (soil, sand, gravel) only looks through
        /// vanilla water and treats any other fluid as ground, so it buried 0.4.3's rivers under soil. The terrain pass
        /// writes vanilla water as a placeholder and records the river block for each cell; the terrain features pass,
        /// after the block layers, swaps them in.
        /// </summary>
        readonly ConcurrentDictionary<long, List<int[]>> pending = new ConcurrentDictionary<long, List<int[]>>(KeyComparer.Instance);
        [ThreadStatic] static List<int[]> current;
        readonly object initLock = new object();
        readonly Dictionary<(bool, RiverTier, string), int> waterIds = new Dictionary<(bool, RiverTier, string), int>();

        public RiverPlanner Planner => planner;
        public TerrainEstimate Terrain => terrain;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After GenTerra (0) and its post process (0.01), before rock strata (0.1): our bank rock is the placeholder that strata replace.
        public override double ExecuteOrder() => 0.05;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            // The shared river plan (Overhaul Core): Terrain Overhaul carves its valleys from the same plan.
            routing = api.ModLoader.GetModSystem<RiverRouting>();
            // Set the shared plan's options once every mod has started (our config loads in RiverIceSystem) and before
            // the first chunk: Terrain Overhaul may make the plan first, after which options are fixed.
            api.Event.InitWorldGenerator(() =>
            {
                if (routing == null || routing.Planner != null) return;
                routing.SpringChance = RiverRules.Config.WorldgenSpringChance;
                routing.HeightAdjust = RiverRules.Config.WorldgenHeightAdjust;
            }, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
            api.Event.ChunkColumnGeneration(OnPlaceRiverWater, EnumWorldGenPass.TerrainFeatures, "standard");
            WorldgenCommands.Register(api, this);
        }

        public bool EnsureInit()
        {
            if (planner != null) return true;
            lock (initLock)
            {
                if (planner != null) return true;
                if (routing == null) return false;
                if (!routing.EnsureReady()) return false;
                var gcfg = GlobalConfig.GetInstance(sapi);
                rockId = gcfg.defaultRockId;
                freshPlaceholderId = gcfg.waterBlockId;
                saltPlaceholderId = gcfg.saltWaterBlockId;
                springId = sapi.World.GetBlock(new AssetLocation(RiverTiers.Domain, "riverspring"))?.BlockId ?? rockId;
                lakeWaterId = sapi.World.GetBlock(new AssetLocation("game", "water-still-7")).BlockId;
                terrain = routing.Terrain;
                planner = routing.Planner;
                return true;
            }
        }

        readonly Dictionary<string, int> fordIds = new Dictionary<string, int>();

        int FordId(string flow)
        {
            lock (fordIds)
            {
                if (fordIds.TryGetValue(flow, out int id)) return id;
                id = Ford.Block(sapi.World, flow)?.BlockId ?? 0;
                fordIds[flow] = id;
                return id;
            }
        }

        int WaterId(bool salt, RiverTier tier, string flow)
        {
            var key = (salt, tier, tier == RiverTier.Still ? "still" : flow);
            lock (waterIds)
            {
                if (waterIds.TryGetValue(key, out int id)) return id;
                id = RiverTiers.SourceBlock(sapi.World, tier, flow, salt)?.BlockId ?? lakeWaterId;
                waterIds[key] = id;
                return id;
            }
        }

        /// <summary>A point along a river's centre line.</summary>
        public struct Sample
        {
            public float X, Z, Tx, Tz, Width;
            public int Y;
            public bool Salt;        // estuary or plume
            public bool Rapids;      // just below a step, or a steep reach
            public bool SpringStart; // the very first sample of a river
            public bool Ford;        // a half-height crossing
            public int Wash;         // dry channels: index of the wash system + 1 (0 = a river)
            public int PoolDepth;    // a calm, deep pool (below a fall or rapids): water this deep, slow
            public int Outside;      // a bend: the side (sign of Tx*dz - Tz*dx) whose water is a deep slow pool, 0 = none
            public RiverTier Tier;   // speed level from the slope (gorges one faster, lake mouths one slower)
            public int Volume;       // the river's flow (springs upstream)
            public bool Gorge;       // narrowed through a gorge
        }

        public struct Lake
        {
            public float X, Z, Radius;
            public int Y;
            /// <summary>Oxbow: a crescent of this width round the circle (0 = a round lake), open toward OpenX/OpenZ.</summary>
            public float Ring, OpenX, OpenZ;
        }

        static float Lerp(float a, float b, float t) => a + (b - a) * t;

        /// <summary>Centre-line samples (and end lakes) of all rivers within reach of a block area.</summary>
        public void Collect(int x0, int z0, int x1, int z1, List<Sample> samples, List<Lake> lakes)
        {
            int region = sapi.WorldManager.RegionSize;
            int g = RiverPlanner.Grid;
            // A piece can reach about 1.5 nodes from the node that owns it, so look at regions that far around the area.
            int rx0 = Math.Max(0, (x0 - 160) / region), rz0 = Math.Max(0, (z0 - 160) / region);
            int rx1 = (x1 + 160) / region, rz1 = (z1 + 160) / region;
            int sea = terrain.SeaLevel - 1;
            // Great rivers reach far: half of up to 96 wide, plus floodplain and valley side.
            const int pad = 96;

            for (int rx = rx0; rx <= rx1; rx++)
            {
                for (int rz = rz0; rz <= rz1; rz++)
                {
                    int ni0 = rx * region / g, nj0 = rz * region / g;
                    var plan = planner.PlanFor(ni0, nj0, ni0 + region / g - 1, nj0 + region / g - 1);
                    foreach (var e in plan.Edges)
                    {
                        var n = e.To;
                        var u = e.From;
                        // Each edge u->n draws the piece around n coming from u; springs also draw their first half edge.
                        if (Math.Max(u.X, n.X) < x0 - pad - g || Math.Min(u.X, n.X) > x1 + pad + g) continue;
                        if (Math.Max(u.Z, n.Z) < z0 - pad - g || Math.Min(u.Z, n.Z) > z1 + pad + g) continue;
                        // Only the region that owns node u adds the piece, so pieces aren't drawn twice.
                        if (u.I * g / region != rx || u.J * g / region != rz) continue;

                        int yU = planner.WaterY(u);
                        int yN = n.Sea ? sea : planner.WaterY(n);
                        float wIn = RiverShape.EdgeWidth(e);
                        float mx = (u.X + n.X) / 2f, mz = (u.Z + n.Z) / 2f;
                        float lenIn = Math.Max(1f, (float)Math.Sqrt((float)(n.X - u.X) * (n.X - u.X) + (float)(n.Z - u.Z) * (n.Z - u.Z)));
                        int first = samples.Count;

                        if (!plan.Into.ContainsKey(RiverPlanner.Key(u.I, u.J)))
                        {
                            // Spring: straight from the spring to the edge's midpoint, at the spring's level.
                            AddLine(samples, u.X, u.Z, mx, mz, Math.Min(2f, wIn), wIn, yU, false, false, true);
                            Mark(samples, first, RiverShape.SlopeTier((yU - yN) / lenIn), RiverShape.Volume(e), false);
                            first = samples.Count;
                        }

                        plan.OutOf.TryGetValue(RiverPlanner.Key(n.I, n.J), out var outEdge);
                        bool steep = yU - yN >= 3;
                        if (outEdge == null || n.Sea)
                        {
                            // End: into the sea (estuary and plume in salt water) or a lake; a lake mouth runs one slower.
                            AddLine(samples, mx, mz, n.X, n.Z, wIn, wIn, yN, n.Sea, steep || yU > yN, false);
                            var endTier = RiverShape.SlopeTier((yU - yN) / lenIn);
                            Mark(samples, first, n.Sea ? endTier : RiverTiers.Slower(endTier), RiverShape.Volume(e), false);
                            if (!n.Sea) lakes.Add(new Lake { X = n.X, Z = n.Z, Radius = Math.Min(wIn, 40) + 3, Y = yN });
                            continue;
                        }

                        var m = outEdge.To;
                        int yM = m.Sea ? sea : planner.WaterY(m);
                        float wOut = RiverShape.EdgeWidth(outEdge);
                        float ox = (n.X + m.X) / 2f, oz = (n.Z + m.Z) / 2f;
                        float lenOut = Math.Max(1f, (float)Math.Sqrt((float)(m.X - n.X) * (m.X - n.X) + (float)(m.Z - n.Z) * (m.Z - n.Z)));
                        // Slope sets the speed: the water's drop over the two reaches round this node.
                        RiverTier tier = RiverShape.SlopeTier(Math.Max(0, yU - yM) / (lenIn + lenOut));
                        // A gorge (river far below the ground at the node, away from the sea): narrower and one level faster.
                        bool gorge = !m.Sea && e.Great <= 0 && n.Height - yN >= RiverRules.Config.GorgeDepth && Math.Min(wIn, wOut) >= 4;
                        if (gorge)
                        {
                            wIn = Math.Max(3f, wIn * 0.6f);
                            wOut = Math.Max(3f, wOut * 0.6f);
                            tier = RiverTiers.Faster(tier);
                            System.Threading.Interlocked.Increment(ref StatGorges);
                        }
                        bool mainInflow = false;
                        if (wIn * 2 < wOut && plan.Into.TryGetValue(RiverPlanner.Key(n.I, n.J), out var inflows))
                            foreach (var o in inflows) if (o != e && RiverShape.EdgeWidth(o) * 2 >= wOut) { mainInflow = true; break; }
                        if (mainInflow)
                        {
                            // A tributary joining a much bigger river: run it straight into the join. A curve from its
                            // midpoint toward the big river's next midpoint cuts the corner, so the creek left the big river's
                            // bank and curved back into it in a C (seen beside great rivers with Core 0.7).
                            AddLine(samples, mx, mz, n.X, n.Z, wIn, wIn, yN, false, steep || yU > yN, false);
                            Mark(samples, first, tier, RiverShape.Volume(e), gorge);
                            continue;
                        }
                        bool ford = !steep && !(yU > yN) && !m.Sea && !gorge && Math.Min(wIn, wOut) >= 5 && Math.Max(wIn, wOut) <= 24
                            && planner.Hash01(n.I, n.J, 77) < RiverRules.Config.WorldgenFordChance;
                        AddCurve(samples, mx, mz, n.X, n.Z, ox, oz, wIn, wOut, yN, m.Sea, steep, yU > yN, ford);
                        Mark(samples, first, tier, Math.Max(RiverShape.Volume(e), RiverShape.Volume(outEdge)), gorge);
                        if (gorge) continue;
                        // The odd oxbow lake: a cut-off loop beside a sharp lowland bend.
                        float t0x = n.X - mx, t0z = n.Z - mz, t1x = ox - n.X, t1z = oz - n.Z;
                        float l0 = (float)Math.Sqrt(t0x * t0x + t0z * t0z), l1 = (float)Math.Sqrt(t1x * t1x + t1z * t1z);
                        if (!steep && !m.Sea && Math.Min(wIn, wOut) >= 5 && l0 > 1 && l1 > 1 && n.Height - yN <= 8
                            && (t0x * t1x + t0z * t1z) / (l0 * l1) < 0.35f
                            && planner.Hash01(n.I, n.J, 91) < RiverRules.Config.WorldgenOxbowChance)
                        {
                            float inx = t1x / l1 - t0x / l0, inz = t1z / l1 - t0z / l0, li = (float)Math.Sqrt(inx * inx + inz * inz);
                            if (li > 0.01f)
                            {
                                oxbowsPlanned.TryAdd(RiverPlanner.Key(n.I, n.J), 0);
                                float outx = -inx / li, outz = -inz / li, w = Math.Min(24f, Math.Min(wIn, wOut));
                                float r = w * 1.2f + 4, ring = Math.Max(3, w * 0.6f);
                                lakes.Add(new Lake
                                {
                                    X = n.X + outx * (w / 2 + 6 + r), Z = n.Z + outz * (w / 2 + 6 + r), Radius = r, Ring = ring,
                                    OpenX = -outx, OpenZ = -outz, Y = yN
                                });
                            }
                        }
                    }
                }
            }
        }

        /// <summary>
        /// Dry channels (Overhaul Core dry plan: edges with no spring upstream) near a block area: washes that flash flood in
        /// dry climates, and snowmelt channels from cold mountains. Snowmelt channels that end in a hollow get a permanent lake.
        /// </summary>
        public void CollectWashes(int x0, int z0, int x1, int z1, List<Sample> samples, List<Lake> lakes, List<WashSystem> systems)
        {
            int region = sapi.WorldManager.RegionSize;
            int g = RiverPlanner.Grid;
            int rx0 = Math.Max(0, (x0 - 160) / region), rz0 = Math.Max(0, (z0 - 160) / region);
            int rx1 = (x1 + 160) / region, rz1 = (z1 + 160) / region;
            const int pad = 48;

            for (int rx = rx0; rx <= rx1; rx++)
            {
                for (int rz = rz0; rz <= rz1; rz++)
                {
                    int ni0 = rx * region / g, nj0 = rz * region / g;
                    var plan = planner.PlanFor(ni0, nj0, ni0 + region / g - 1, nj0 + region / g - 1, true);
                    foreach (var e in plan.Edges)
                    {
                        if (e.Discharge > 0 || e.DryDischarge <= 0) continue;
                        var n = e.To;
                        var u = e.From;
                        if (n == null || u == null) continue;
                        if (Math.Max(u.X, n.X) < x0 - pad - g || Math.Min(u.X, n.X) > x1 + pad + g) continue;
                        if (Math.Max(u.Z, n.Z) < z0 - pad - g || Math.Min(u.Z, n.Z) > z1 + pad + g) continue;
                        if (u.I * g / region != rx || u.J * g / region != rz) continue;

                        bool melt = e.MeltDischarge > 0;
                        // The system: follow the dry channel down to where it ends (a river, the sea or a hollow).
                        var end = n;
                        for (int step = 0; step < 100; step++)
                        {
                            if (end.Sea || !plan.OutOf.TryGetValue(RiverPlanner.Key(end.I, end.J), out var oe) || oe.Discharge > 0 || oe.To == null) break;
                            end = oe.To;
                        }
                        int yU = planner.WaterY(u);
                        var sys = new WashSystem
                        {
                            Key = RiverPlanner.Key(end.I, end.J) * 2 + (melt ? 1 : 0), Melt = melt,
                            HeadX = u.X, HeadZ = u.Z, HeadY = yU, EndX = end.X, EndZ = end.Z
                        };
                        int si = systems.FindIndex(o => o.Key == sys.Key);
                        if (si < 0) { systems.Add(sys); si = systems.Count - 1; }

                        int yN = n.Sea ? terrain.SeaLevel - 1 : planner.WaterY(n);
                        float wIn = WashWidth(e.DryDischarge);
                        float mx = (u.X + n.X) / 2f, mz = (u.Z + n.Z) / 2f;
                        int first = samples.Count;
                        if (!plan.Into.ContainsKey(RiverPlanner.Key(u.I, u.J)))
                        {
                            AddLine(samples, u.X, u.Z, mx, mz, 2, wIn, yU, false, false, false);
                        }
                        plan.OutOf.TryGetValue(RiverPlanner.Key(n.I, n.J), out var outEdge);
                        if (outEdge == null || n.Sea || outEdge.Discharge > 0 || outEdge.To == null)
                        {
                            // End: into a river or the sea (stop at the node), or a hollow.
                            AddLine(samples, mx, mz, n.X, n.Z, wIn, wIn, yN, false, false, false);
                            if (melt && !n.Sea && outEdge == null) lakes.Add(new Lake { X = n.X, Z = n.Z, Radius = wIn + 4, Y = yN });
                        }
                        else
                        {
                            var m = outEdge.To;
                            float wOut = WashWidth(outEdge.DryDischarge);
                            AddCurve(samples, mx, mz, n.X, n.Z, (n.X + m.X) / 2f, (n.Z + m.Z) / 2f, wIn, wOut, yN, false, false, false);
                        }
                        for (int k = first; k < samples.Count; k++)
                        {
                            var smp = samples[k];
                            smp.Wash = si + 1;
                            smp.Rapids = false;
                            smp.Ford = false;
                            samples[k] = smp;
                        }
                    }
                }
            }
        }

        public long StatGorges;

        static void Mark(List<Sample> list, int first, RiverTier tier, int volume, bool gorge)
        {
            for (int k = first; k < list.Count; k++)
            {
                var smp = list[k];
                smp.Tier = tier;
                smp.Volume = volume;
                smp.Gorge = gorge;
                list[k] = smp;
            }
        }

        static float WashWidth(int heads) => GameMath.Clamp((float)Math.Round(1 + 1.2 * Math.Sqrt(heads)), 2, 6);

        static void AddLine(List<Sample> list, float ax, float az, float bx, float bz, float wa, float wb, int y, bool salt, bool rapidsStart, bool spring)
        {
            float len = (float)Math.Sqrt((bx - ax) * (bx - ax) + (bz - az) * (bz - az));
            int steps = Math.Max(1, (int)(len * 2));
            float tx = (bx - ax) / Math.Max(len, 0.001f), tz = (bz - az) / Math.Max(len, 0.001f);
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float along = t * len;
                list.Add(new Sample
                {
                    X = Lerp(ax, bx, t), Z = Lerp(az, bz, t), Tx = tx, Tz = tz, Width = Lerp(wa, wb, t), Y = y,
                    Salt = salt, Rapids = rapidsStart && along < 3, SpringStart = spring && s == 0
                });
            }
        }

        static void AddCurve(List<Sample> list, float ax, float az, float cx, float cz, float bx, float bz, float wa, float wb, int y, bool saltEnd, bool steep, bool fallAtStart, bool ford = false)
        {
            // Quadratic Bezier from midpoint to midpoint with the node as control point.
            float approx = (float)(Math.Sqrt((cx - ax) * (cx - ax) + (cz - az) * (cz - az)) + Math.Sqrt((bx - cx) * (bx - cx) + (bz - cz) * (bz - cz)));
            // Bend: how sharply the river turns at the node, and which side is the outside.
            float t0x = cx - ax, t0z = cz - az, t1x = bx - cx, t1z = bz - cz;
            float l0 = (float)Math.Sqrt(t0x * t0x + t0z * t0z), l1 = (float)Math.Sqrt(t1x * t1x + t1z * t1z);
            float cosTurn = l0 > 0.01f && l1 > 0.01f ? (t0x * t1x + t0z * t1z) / (l0 * l1) : 1f;
            float cross = t0x * t1z - t0z * t1x;
            bool pools = RiverRules.Config.WorldgenPools;
            bool bend = pools && cosTurn < 0.7f && !saltEnd && Math.Min(wa, wb) >= 5;
            int outside = cross > 0 ? -1 : 1;
            bool pool = pools && !saltEnd;
            int steps = Math.Max(2, (int)(approx * 2));
            float along = 0, px = ax, pz = az;
            for (int s = 0; s <= steps; s++)
            {
                float t = s / (float)steps;
                float u = 1 - t;
                float x = u * u * ax + 2 * u * t * cx + t * t * bx;
                float z = u * u * az + 2 * u * t * cz + t * t * bz;
                float dx = 2 * u * (cx - ax) + 2 * t * (bx - cx);
                float dz = 2 * u * (cz - az) + 2 * t * (bz - cz);
                float dl = (float)Math.Sqrt(dx * dx + dz * dz);
                along += (float)Math.Sqrt((x - px) * (x - px) + (z - pz) * (z - pz));
                px = x; pz = z;
                list.Add(new Sample
                {
                    X = x, Z = z, Tx = dx / Math.Max(dl, 0.001f), Tz = dz / Math.Max(dl, 0.001f), Width = Lerp(wa, wb, t), Y = y,
                    Salt = saltEnd && t > 0.75f, Rapids = (fallAtStart && along < 3) || (steep && along < 8),
                    // A ford 4 blocks long round the node (the middle of the curve).
                    Ford = ford && Math.Abs(along - approx / 2f) < 2f && !bend,
                    // A plunge pool where the water calms below a fall or rapids, a little wider than the river.
                    PoolDepth = pool && ((fallAtStart && !steep && along >= 3 && along < 10) || (steep && along >= 8 && along < 15)) ? 5 : 0,
                    // A deep pool on the outside of a sharp bend, round the node.
                    Outside = bend && Math.Abs(along - approx / 2f) < approx * 0.25f ? outside : 0
                });
                if (list[list.Count - 1].PoolDepth > 0)
                {
                    var last = list[list.Count - 1];
                    last.Width = Math.Min(RiverShape.MaxWidth, last.Width + 2);
                    list[list.Count - 1] = last;
                }
            }
        }

        static string FlowOf(float tx, float tz)
        {
            double ang = Math.Atan2(tz, tx);   // 0 = east, +pi/2 = south (z grows south)
            int idx = ((int)Math.Round(ang / (Math.PI / 4)) % 8 + 8) % 8;
            switch (idx)
            {
                case 0: return "e";
                case 1: return "se";
                case 2: return "s";
                case 3: return "sw";
                case 4: return "w";
                case 5: return "nw";
                case 6: return "n";
                default: return "ne";
            }
        }

        // Counters for /rivergen stats.
        public long StatChunks, StatNotReady, StatWithRivers, StatColumnsCarved, StatErrors;
        public string LastError;

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            if (!RiverRules.Config.Worldgen) return;
            System.Threading.Interlocked.Increment(ref StatChunks);
            if (!EnsureInit()) { System.Threading.Interlocked.Increment(ref StatNotReady); return; }
            try
            {
                current = new List<int[]>();
                Generate(request);
                if (current.Count > 0) pending[ChunkKey(request.ChunkX, request.ChunkZ)] = current;
                current = null;
            }
            catch (Exception e)
            {
                System.Threading.Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                sapi.Logger.Error("[rivercurrents] River generation failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
        }

        static long ChunkKey(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;

        void OnPlaceRiverWater(IChunkColumnGenerateRequest request)
        {
            if (!pending.TryRemove(ChunkKey(request.ChunkX, request.ChunkZ), out var list)) return;
            var chunks = request.Chunks;
            foreach (var c in list)
            {
                int cy = c[0], idx = c[1], id = c[2];
                if (cy < 0 || cy >= chunks.Length) continue;
                int fluid = chunks[cy].Data.GetFluid(idx);
                // Only where our placeholder is still there (nothing later filled or drained it).
                if (fluid != freshPlaceholderId && fluid != saltPlaceholderId) continue;
                if (chunks[cy].Data.GetBlockId(idx, BlockLayersAccess.Solid) != 0) continue;   // the indexer falls back to the fluid
                chunks[cy].Data.SetFluid(idx, id);
            }
        }

        void Generate(IChunkColumnGenerateRequest request)
        {
            const int cs = GlobalConstants.ChunkSize;
            int x0 = request.ChunkX * cs, z0 = request.ChunkZ * cs;
            var samples = new List<Sample>();
            var lakes = new List<Lake>();
            Collect(x0, z0, x0 + cs - 1, z0 + cs - 1, samples, lakes);
            var washes = new List<Sample>();
            var systems = new List<WashSystem>();
            if (RiverRules.Config.WorldgenWashes) CollectWashes(x0, z0, x0 + cs - 1, z0 + cs - 1, washes, lakes, systems);
            if (samples.Count == 0 && lakes.Count == 0 && washes.Count == 0) return;

            // Keep only samples that can affect this chunk.
            float reach = RiverShape.MaxWidth / 2f + 14 + 24;
            samples.RemoveAll(s => s.X < x0 - reach || s.X > x0 + cs + reach || s.Z < z0 - reach || s.Z > z0 + cs + reach);
            washes.RemoveAll(s => s.X < x0 - reach || s.X > x0 + cs + reach || s.Z < z0 - reach || s.Z > z0 + cs + reach);
            if (samples.Count == 0 && lakes.Count == 0 && washes.Count == 0) return;
            var marks = new SeasonData();
            System.Threading.Interlocked.Increment(ref StatWithRivers);

            IServerChunk[] chunks = request.Chunks;
            IMapChunk mapChunk = chunks[0].MapChunk;
            ushort[] terrainH = mapChunk.WorldGenTerrainHeightMap;
            ushort[] rainH = mapChunk.RainHeightMap;
            int maxY = chunks.Length * cs - 2;
            int seaTop = terrain.SeaLevel - 1;

            for (int lz = 0; lz < cs; lz++)
            {
                for (int lx = 0; lx < cs; lx++)
                {
                    float wx = x0 + lx + 0.5f, wz = z0 + lz + 0.5f;
                    int bestIdx = -1;
                    float bestD = float.MaxValue;
                    for (int k = 0; k < samples.Count; k++)
                    {
                        var s = samples[k];
                        float dx = wx - s.X, dz = wz - s.Z;
                        // Distance relative to the river's own half width, so a big river wins over a small one it swallows.
                        float d = (float)Math.Sqrt(dx * dx + dz * dz) - s.Width / 2f;
                        if (d < bestD) { bestD = d; bestIdx = k; }
                    }

                    int mapIndex = lz * cs + lx;
                    int ground = terrainH[mapIndex];

                    // Lakes at river ends.
                    foreach (var lake in lakes)
                    {
                        float dx = wx - lake.X, dz = wz - lake.Z;
                        float dist = (float)Math.Sqrt(dx * dx + dz * dz);
                        float d = dist - lake.Radius;
                        if (lake.Ring > 0)
                        {
                            // Oxbow: a crescent, open on the side toward the river; banked one above the water.
                            if (dist < 0.01f || (dx * lake.OpenX + dz * lake.OpenZ) / dist > 0.35f) continue;
                            d = Math.Abs(dist - lake.Radius) - lake.Ring / 2f;
                            if (bestD <= 2f) { if (d < 0) System.Threading.Interlocked.Increment(ref StatOxbowNearRiver); continue; }
                            // Low ground: up to 4 below the water is banked up like a levee; lower than that is left alone.
                            if (ground < lake.Y - 4) { if (d < 0) System.Threading.Interlocked.Increment(ref StatOxbowLowGround); continue; }
                            if (d < 0)
                            {
                                CarveColumn(chunks, lx, lz, lake.Y, 4, lakeWaterId, ground, maxY, seaTop, terrainH, rainH, mapIndex);
                                System.Threading.Interlocked.Increment(ref StatOxbowColumns);
                                bestIdx = -2;
                                break;
                            }
                            if (d <= 1.5f)
                            {
                                Bank(chunks, lx, lz, lake.Y, false, ground, maxY, terrainH, rainH, mapIndex);
                                bestIdx = -2;
                                break;
                            }
                            continue;
                        }
                        if (d < bestD && d < 0)
                        {
                            CarveColumn(chunks, lx, lz, lake.Y, 3, lakeWaterId, ground, maxY, seaTop, terrainH, rainH, mapIndex);
                            bestIdx = -2;
                            break;
                        }
                    }
                    if (bestIdx == -2) continue;
                    if (bestIdx < 0 || bestD > 1.5f)
                    {
                        // Not in a river or on its bank: a dry channel may run here.
                        if (Wash(chunks, washes, systems, marks, lx, lz, wx, wz, ground, maxY, seaTop, terrainH, rainH, mapIndex, bestIdx < 0 || bestD > 14)) continue;
                    }
                    if (bestIdx < 0) continue;

                    var smp = samples[bestIdx];
                    float half = smp.Width / 2f;
                    int y = smp.Y;
                    if (bestD <= 0)
                    {
                        // In the river.
                        // Slope set the speed (0.8.0); the bed deepens from one block at the edge to the centre depth.
                        RiverTier baseTier = smp.Rapids ? RiverTier.Rapids : smp.Tier;
                        RiverTier tier = baseTier;
                        int centre = RiverShape.CentreDepth(smp.Width);
                        int depth = smp.Width < 3 ? Math.Min(2, centre) : RiverShape.DepthAt(smp.Width, -bestD);
                        // The shallows: one block deep, one level slower (the same rule the runtime speed check uses).
                        bool shallow = smp.Width >= 3 && depth == 1;
                        if (shallow) { tier = RiverTiers.Slower(tier); depth = 1; }
                        bool pool = false;
                        if (smp.PoolDepth > 0 && !smp.Salt && bestD < -1f)
                        {
                            depth = Math.Max(depth, Math.Max(smp.PoolDepth, centre + 2));
                            tier = RiverTier.Slow;
                            pool = true;
                            System.Threading.Interlocked.Increment(ref StatPoolColumns);
                        }
                        else if (smp.Outside != 0 && !smp.Salt && bestD < -1f
                            && Math.Sign(smp.Tx * (wz - smp.Z) - smp.Tz * (wx - smp.X)) == smp.Outside)
                        {
                            depth = Math.Max(depth, Math.Max(4, centre + 1));
                            tier = RiverTier.Slow;
                            pool = true;
                            System.Threading.Interlocked.Increment(ref StatBendPoolColumns);
                        }
                        if (!smp.Salt) marks.Reach.Add(ReachMap.Pack(mapIndex, baseTier, pool, (int)Math.Round(smp.Width), smp.Volume));
                        StatWidest = Math.Max(StatWidest, (int)Math.Round(smp.Width));
                        bool overSea = ground < seaTop;
                        if (smp.Salt && overSea && tier < RiverTier.Slow) tier = RiverTiers.Slower(tier);   // the plume slows in the sea
                        if (smp.Salt && tier == RiverTier.Still) tier = RiverTier.Slow;
                        int waterId = WaterId(smp.Salt, tier, FlowOf(smp.Tx, smp.Tz));
                        if (smp.Ford && !smp.Salt)
                        {
                            // Ford: one block deep everywhere, half-height water over the raised bed.
                            int fordId = FordId(FlowOf(smp.Tx, smp.Tz));
                            if (fordId != 0) { waterId = fordId; depth = 1; }
                        }
                        if (overSea)
                        {
                            // River mouth over the sea: only the top layer carries the plume; leave the sea bed alone.
                            SetRiverFluid(chunks, lx, seaTop, lz, waterId);
                            continue;
                        }
                        CarveColumn(chunks, lx, lz, y, depth, waterId, ground, maxY, seaTop, terrainH, rainH, mapIndex);
                        System.Threading.Interlocked.Increment(ref StatColumnsCarved);
                    }
                    else if (bestD <= 1.5f)
                    {
                        // The bank right beside the water: watertight up to one above the surface.
                        if (ground < seaTop) continue;
                        bool spring = IsSpringBank(samples, wx, wz);
                        Bank(chunks, lx, lz, y, spring, ground, maxY, terrainH, rainH, mapIndex);
                        if (!spring && FloodplainWidth(smp, ground) > 0) marks.Floodplain.Add(mapIndex | ((y + 1) << 10));
                    }
                    else
                    {
                        // The valley side: cut the slope back so the river sits in a valley, not a slot.
                        // Wide lowland rivers get a flat floodplain at bank height first (seasonal floods cover it).
                        float fp = FloodplainWidth(smp, ground);
                        float top = y + 1 + Math.Max(0, bestD - 1.5f - fp) * (ground - y > 12 ? 2f : 1f);
                        int topY = (int)Math.Ceiling(top);
                        if (topY < ground && bestD < 14 + fp) Cut(chunks, lx, lz, topY + 1, ground, terrainH, rainH, mapIndex);
                        if (fp > 0 && topY == y + 1 && ground >= y + 1 && ground >= seaTop) marks.Floodplain.Add(mapIndex | ((y + 1) << 10));
                    }
                }
            }

            ushort ymax = 0;
            for (int i = 0; i < rainH.Length; i++) ymax = Math.Max(ymax, rainH[i]);
            mapChunk.YMax = ymax;

            JoinWashesToLakes(chunks, marks);
            if (marks.Floodplain.Count > 0) mapChunk.SetModdata(SeasonData.FloodplainKey, marks.FloodplainBytes());
            if (marks.Reach.Count > 0) mapChunk.SetModdata(ReachMap.Key, ReachMap.ToBytes(marks.Reach));
            if (marks.Washes.Count > 0) mapChunk.SetModdata(SeasonData.WashKey, marks.WashBytes());
            System.Threading.Interlocked.Add(ref StatFloodplainCells, marks.Floodplain.Count);
            System.Threading.Interlocked.Add(ref StatWashCells, marks.Washes.Count);
        }

        /// <summary>
        /// A dry wash that runs into a lake (or the sea) would leave the lake's water standing beside the open bed.
        /// Wash cells touching standing water at their level take the lake's water instead, cell by cell up the bed
        /// while the bed is no higher than the lake, so the mouth becomes an inlet of the lake (within this chunk).
        /// </summary>
        void JoinWashesToLakes(IServerChunk[] chunks, SeasonData marks)
        {
            if (marks.Washes.Count == 0) return;
            const int cs = GlobalConstants.ChunkSize;
            // River water is only a placeholder at this point: leave a wash that joins a river alone.
            var river = new HashSet<long>();
            if (current != null) foreach (var r in current) river.Add(((long)r[0] << 32) | (uint)r[1]);
            bool IsLake(int fluid) => fluid != 0 && (fluid == lakeWaterId || fluid == freshPlaceholderId || fluid == saltPlaceholderId);
            int FluidAt(int lx, int y, int lz)
            {
                if (lx < 0 || lz < 0 || lx >= cs || lz >= cs) return 0;
                int cy = y / cs;
                if (cy < 0 || cy >= chunks.Length) return 0;
                if (river.Contains(((long)cy << 32) | (uint)Index(lx, y, lz))) return 0;
                return chunks[cy].Data.GetFluid(Index(lx, y, lz));
            }
            bool changed = true;
            int joined = 0;
            while (changed)
            {
                changed = false;
                for (int i = marks.Washes.Count - 1; i >= 0; i--)
                {
                    var c = marks.Washes[i];
                    int lx = c.Index % cs, lz = c.Index / cs;
                    int bottom = c.WaterY - c.Depth + 1, top = -1;
                    for (int y = c.WaterY; y >= bottom && top < 0; y--)
                    {
                        if (IsLake(FluidAt(lx + 1, y, lz)) || IsLake(FluidAt(lx - 1, y, lz)) || IsLake(FluidAt(lx, y, lz + 1)) || IsLake(FluidAt(lx, y, lz - 1))) top = y;
                    }
                    if (top < 0) continue;
                    for (int y = bottom; y <= top; y++) SetFluid(chunks, lx, y, lz, lakeWaterId);
                    marks.Washes.RemoveAt(i);
                    changed = true;
                    joined++;
                }
            }
            if (joined > 0) System.Threading.Interlocked.Add(ref StatWashJoined, joined);
        }

        public long StatWashJoined;
        public int StatWidest;

        public long StatFloodplainCells, StatWashCells, StatPoolColumns, StatBendPoolColumns, StatOxbowColumns, StatOxbowNearRiver, StatOxbowLowGround;
        readonly ConcurrentDictionary<long, byte> oxbowsPlanned = new ConcurrentDictionary<long, byte>(KeyComparer.Instance);
        public int StatOxbowsPlanned => oxbowsPlanned.Count;

        /// <summary>Width of the flat floodplain beside a river (0 where it has none: narrow, salt, or in hills).</summary>
        static float FloodplainWidth(Sample smp, int ground)
        {
            if (!RiverRules.Config.WorldgenFloodplains || smp.Salt || smp.Wash != 0 || smp.Gorge || smp.Width < 5 || ground - smp.Y > 8) return 0;
            return RiverShape.FloodplainWidth(smp.Width);
        }

        /// <summary>Carves a dry channel (or its bank or valley side) at this column if one runs here. Records wash cells.</summary>
        bool Wash(IServerChunk[] chunks, List<Sample> washes, List<WashSystem> systems, SeasonData marks, int lx, int lz, float wx, float wz,
            int ground, int maxY, int seaTop, ushort[] terrainH, ushort[] rainH, int mapIndex, bool mayCut)
        {
            if (washes.Count == 0) return false;
            int bestIdx = -1;
            float bestD = float.MaxValue;
            for (int k = 0; k < washes.Count; k++)
            {
                var s = washes[k];
                float dx = wx - s.X, dz = wz - s.Z;
                float d = (float)Math.Sqrt(dx * dx + dz * dz) - s.Width / 2f;
                if (d < bestD) { bestD = d; bestIdx = k; }
            }
            if (bestIdx < 0) return false;
            var smp = washes[bestIdx];
            int y = smp.Y;
            if (y < seaTop || ground < seaTop) return false;
            if (bestD <= 0)
            {
                const int depth = 2;
                CarveColumn(chunks, lx, lz, y, depth, 0, ground, maxY, seaTop, terrainH, rainH, mapIndex);
                var sys = systems[smp.Wash - 1];
                marks.Washes.Add(new WashCell
                {
                    Index = mapIndex, WaterY = y, Depth = depth, Flow = SeasonData.FlowIndex(FlowOf(smp.Tx, smp.Tz)), System = marks.SystemIndex(sys)
                });
                return true;
            }
            if (bestD <= 1.5f)
            {
                Bank(chunks, lx, lz, y, false, ground, maxY, terrainH, rainH, mapIndex);
                return true;
            }
            if (!mayCut || bestD >= 10) return false;
            float top = y + 1 + (bestD - 1.5f) * (ground - y > 12 ? 2f : 1f);
            int topY = (int)Math.Ceiling(top);
            if (topY < ground) Cut(chunks, lx, lz, topY + 1, ground, terrainH, rainH, mapIndex);
            return false;
        }

        static bool IsSpringBank(List<Sample> samples, float wx, float wz)
        {
            foreach (var s in samples)
            {
                if (!s.SpringStart) continue;
                float dx = wx - s.X, dz = wz - s.Z;
                if (dx * dx + dz * dz > (s.Width / 2f + 2) * (s.Width / 2f + 2)) continue;
                if (dx * s.Tx + dz * s.Tz < 0.5f) return true;
            }
            return false;
        }

        static int Index(int lx, int y, int lz) => ((y % GlobalConstants.ChunkSize) * GlobalConstants.ChunkSize + lz) * GlobalConstants.ChunkSize + lx;

        static void SetSolid(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            int cy = y / GlobalConstants.ChunkSize;
            if (cy < 0 || cy >= chunks.Length) return;
            chunks[cy].Data[Index(lx, y, lz)] = id;
        }

        static int GetSolid(IServerChunk[] chunks, int lx, int y, int lz)
        {
            int cy = y / GlobalConstants.ChunkSize;
            if (cy < 0 || cy >= chunks.Length) return 0;
            return chunks[cy].Data.GetBlockId(Index(lx, y, lz), BlockLayersAccess.Solid);
        }

        void SetRiverFluid(IServerChunk[] chunks, int lx, int y, int lz, int riverId)
        {
            int cy = y / GlobalConstants.ChunkSize;
            if (cy < 0 || cy >= chunks.Length) return;
            Block b = sapi.World.Blocks[riverId];
            int idx = Index(lx, y, lz);
            chunks[cy].Data.SetFluid(idx, RiverTiers.IsSalt(b) ? saltPlaceholderId : freshPlaceholderId);
            current?.Add(new[] { cy, idx, riverId });
        }

        static void SetFluid(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            int cy = y / GlobalConstants.ChunkSize;
            if (cy < 0 || cy >= chunks.Length) return;
            chunks[cy].Data.SetFluid(Index(lx, y, lz), id);
        }

        void CarveColumn(IServerChunk[] chunks, int lx, int lz, int y, int depth, int waterId, int ground, int maxY, int seaTop,
            ushort[] terrainH, ushort[] rainH, int mapIndex)
        {
            int floor = y - depth;
            // Clear everything above the water surface up to the old ground.
            for (int yy = y + 1; yy <= Math.Min(Math.Max(ground, y + 1), maxY); yy++)
            {
                SetSolid(chunks, lx, yy, lz, 0);
                if (yy > seaTop) SetFluid(chunks, lx, yy, lz, 0);
            }
            // Water.
            for (int yy = floor + 1; yy <= y; yy++)
            {
                SetSolid(chunks, lx, yy, lz, 0);
                if (waterId == lakeWaterId || waterId == 0) SetFluid(chunks, lx, yy, lz, waterId);
                else SetRiverFluid(chunks, lx, yy, lz, waterId);
            }
            // A solid bed (fills caves and valleys under a raised reach, up to 12 deep).
            for (int yy = floor; yy >= Math.Max(1, floor - 12); yy--)
            {
                if (GetSolid(chunks, lx, yy, lz) != 0) break;
                SetSolid(chunks, lx, yy, lz, rockId);
                SetFluid(chunks, lx, yy, lz, 0);
            }
            // The block layer pass puts soil, sand or gravel on the bed below the (placeholder) water. Below sea level
            // it would also raise dry basins by filling them with rock, so there it gets an air top and skips the column.
            terrainH[mapIndex] = (ushort)(floor >= terrain.SeaLevel ? floor : y);
            rainH[mapIndex] = (ushort)(waterId == 0 ? floor : y);
        }

        void Bank(IServerChunk[] chunks, int lx, int lz, int y, bool spring, int ground, int maxY, ushort[] terrainH, ushort[] rainH, int mapIndex)
        {
            int top = y + 1;
            for (int yy = top + 1; yy <= Math.Min(ground, maxY); yy++) { SetSolid(chunks, lx, yy, lz, 0); SetFluid(chunks, lx, yy, lz, 0); }
            // Solid from one above the water down to the ground (a levee where the river runs above a valley floor, at most 16 deep).
            int bottom = Math.Max(1, Math.Max(Math.Min(y - 4, ground), y - 16));
            for (int yy = top; yy >= bottom; yy--)
            {
                if (spring && yy <= y && yy >= y - 3)
                {
                    SetSolid(chunks, lx, yy, lz, springId);
                    SetFluid(chunks, lx, yy, lz, 0);
                    continue;
                }
                if (GetSolid(chunks, lx, yy, lz) == 0) SetSolid(chunks, lx, yy, lz, rockId);
                SetFluid(chunks, lx, yy, lz, 0);
            }
            terrainH[mapIndex] = (ushort)top;
            rainH[mapIndex] = (ushort)top;
        }

        static void Cut(IServerChunk[] chunks, int lx, int lz, int fromY, int ground, ushort[] terrainH, ushort[] rainH, int mapIndex)
        {
            for (int yy = fromY; yy <= ground; yy++) { SetSolid(chunks, lx, yy, lz, 0); SetFluid(chunks, lx, yy, lz, 0); }
            terrainH[mapIndex] = (ushort)(fromY - 1);
            if (rainH[mapIndex] >= fromY) rainH[mapIndex] = (ushort)(fromY - 1);
        }
    }
}

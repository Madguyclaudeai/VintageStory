using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>
    /// Reservoirs: water backing up behind a dam.
    ///
    /// A fed river source whose way downstream is blocked (the cell ahead and both ahead diagonals) by a dam that stands
    /// higher than the water is a dam front.
    /// The cell above it fills with still reservoir water (riverpool) a few seconds later, then the reservoir spreads
    /// sideways at that level and rises again, one layer at a time, as long as the basin holds it.
    ///
    /// A layer stands where the basin holds it at that level (see <see cref="Holds"/>); the last layer is the overflow,
    /// one block above the lowest rim and only on top of the water below, so a reservoir spills there (over the dam
    /// crest, or round the side if a bank is lower) instead of spreading across open ground.
    /// The spill runs down the far side as falling water, and the river below picks up again from the foot of the fall.
    ///
    /// Everything runs inside vanilla's liquid updates (and one callback per new reservoir cell), so a full, quiet
    /// reservoir costs nothing. Remove the dam and the cells stop holding: the reservoir drains layer by layer.
    /// </summary>
    public static class Reservoir
    {
        static Block poolStill;
        static readonly HashSet<long> scheduled = new HashSet<long>();
        static long windowStartMs;
        static int risesInWindow;

        public static void OnAssetsLoaded(IWorldAccessor world)
        {
            poolStill = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riverpool-still-7"));
        }

        public static Block PoolStill => poolStill;

        public static bool IsPool(Block b) => b?.Attributes?["riverPool"].AsBool(false) ?? false;

        public static bool IsPoolSource(Block b) => IsPool(b) && b.LiquidLevel == RiverFlow.SourceLevel;

        static bool Air(IBlockAccessor ba, BlockPos p)
        {
            if (ba.GetBlock(p, BlockLayersAccess.SolidBlocks).Id != 0) return false;
            Block f = ba.GetBlock(p, BlockLayersAccess.Fluid);
            return f.Id == 0 || (IsPool(f) && f.LiquidLevel < RiverFlow.SourceLevel);
        }

        /// <summary>Is the moving river source at pos blocked downstream (ahead and both ahead diagonals)?</summary>
        public static bool IsDamFront(IBlockAccessor ba, BlockPos pos, string flow)
        {
            Vec3i f = RiverRules.FlowVec(flow);
            if (f == null) return false;
            BlockPos n = new BlockPos(pos.dimension);
            foreach (int rot in new[] { 0, -1, 1 })
            {
                Vec3i o = RiverRules.FlowVec(RiverRules.RotateFlow(flow, rot));
                n.Set(pos.X + o.X, pos.Y, pos.Z + o.Z);
                if (RiverRules.PassableTo(ba, pos, n)) return false;
            }
            // The dam must stand above the water: an obstacle flush with the surface (a wall, a closed gate stack)
            // just stops the river, and the reach below drains as before.
            n.Set(pos.X + f.X, pos.Y + 1, pos.Z + f.Z);
            BlockPos up = pos.UpCopy();
            return RiverRules.IsSolid(ba, n) || RiverRules.Blocked(ba, up, n);
        }

        /// <summary>
        /// Does the basin hold water at pos's level? Looking along each of the four directions the water must meet a
        /// wall (a solid block, a closed gate) or water standing at the same level before it meets a drop, within
        /// MaxReservoirReach. With <paramref name="rim"/> false (a basin layer) ground one level down is just floor
        /// and the look goes on; with it true (the overflow layer) that ground is the rim and counts as a wall.
        /// </summary>
        public static bool Holds(IBlockAccessor ba, BlockPos pos, Block ours, bool rim)
        {
            int reach = RiverRules.Config.MaxReservoirReach;
            BlockPos a = new BlockPos(pos.dimension);
            BlockPos b = new BlockPos(pos.dimension);
            BlockPos below = new BlockPos(pos.dimension);
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                a.Set(pos);
                bool held = false;
                for (int i = 0; i < reach; i++)
                {
                    b.Set(a.X + face.Normali.X, a.Y, a.Z + face.Normali.Z);
                    if (ba.GetChunkAtBlockPos(b) == null) { held = true; break; }   // unloaded: assume it holds
                    if (RiverRules.Blocked(ba, a, b) || RiverRules.IsSolid(ba, b)) { held = true; break; }
                    Block bf = ba.GetBlock(b, BlockLayersAccess.Fluid);
                    // Water standing at this level beyond (a higher reach of the river, a lake): it joins it.
                    if (bf.Id != 0 && bf.LiquidLevel == RiverFlow.SourceLevel && bf.LiquidCode == ours.LiquidCode && !IsPool(bf))
                    {
                        // ... unless it is a river running away from here: the water leaves that way (0.4.9 test).
                        // For the overflow layer a spill running off over a rim (ground under it) is the rim: without
                        // this the overflow drained as soon as its own spill formed on the dam crest (0.4.14 headless).
                        if (FlowsAlong(bf, face))
                        {
                            if (rim && RiverRules.IsSolid(ba, new BlockPos(b.X, b.Y - 1, b.Z, b.dimension))) { held = true; break; }
                            break;
                        }
                        held = true; break;
                    }
                    below.Set(b.X, b.Y - 1, b.Z);
                    if (RiverRules.IsSolid(ba, below))
                    {
                        if (rim) { held = true; break; }
                        a.Set(b);
                        continue;
                    }
                    Block belowFluid = ba.GetBlock(below, BlockLayersAccess.Fluid);
                    // A drop: it spills here. Lakes and the sea count as a drop too: a reservoir never stands over
                    // still vanilla water, so a dead-end channel off a lake can't raise water above the lake (0.4.7 bug).
                    if (belowFluid.Id == 0 || belowFluid.LiquidLevel < RiverFlow.SourceLevel || !RiverFlow.IsRiver(belowFluid)) break;
                    a.Set(b);
                }
                if (!held) return false;
            }
            return true;
        }

        /// <summary>For /rivertest why: which way each look along the layer at pos ends.</summary>
        public static string Explain(IBlockAccessor ba, BlockPos pos, Block ours, bool rim)
        {
            int reach = RiverRules.Config.MaxReservoirReach;
            var parts = new List<string>();
            BlockPos a = new BlockPos(pos.dimension), b = new BlockPos(pos.dimension), below = new BlockPos(pos.dimension);
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                a.Set(pos);
                string why = "reach";
                for (int i = 0; i < reach; i++)
                {
                    b.Set(a.X + face.Normali.X, a.Y, a.Z + face.Normali.Z);
                    if (ba.GetChunkAtBlockPos(b) == null) { why = "unloaded@" + (i + 1); break; }
                    if (RiverRules.Blocked(ba, a, b) || RiverRules.IsSolid(ba, b)) { why = "wall@" + (i + 1); break; }
                    Block bf = ba.GetBlock(b, BlockLayersAccess.Fluid);
                    if (bf.Id != 0 && bf.LiquidLevel == RiverFlow.SourceLevel && bf.LiquidCode == ours.LiquidCode && !IsPool(bf))
                    {
                        bool away = FlowsAlong(bf, face);
                        bool crest = away && rim && RiverRules.IsSolid(ba, new BlockPos(b.X, b.Y - 1, b.Z, b.dimension));
                        why = (crest ? "crest@" : away ? "DROP(runs away)@" : "water@") + (i + 1); break;
                    }
                    below.Set(b.X, b.Y - 1, b.Z);
                    if (RiverRules.IsSolid(ba, below)) { if (rim) { why = "rim@" + (i + 1); break; } a.Set(b); continue; }
                    Block belowFluid = ba.GetBlock(below, BlockLayersAccess.Fluid);
                    if (belowFluid.Id == 0 || belowFluid.LiquidLevel < RiverFlow.SourceLevel || !RiverFlow.IsRiver(belowFluid))
                    { why = "DROP@" + (i + 1) + "(" + (belowFluid.Id == 0 ? "air" : belowFluid.Code.Path) + ")"; break; }
                    a.Set(b);
                }
                parts.Add(face.Code[0] + ":" + why);
            }
            return string.Join(" ", parts);
        }

        /// <summary>A moving river source whose current has a component along <paramref name="face"/>.</summary>
        static bool FlowsAlong(Block b, BlockFacing face)
        {
            if (IsPool(b) || !RiverFlow.IsRiver(b)) return false;
            string flow = RiverFlow.FlowOf(b);
            if (!RiverFlow.IsHorizontal(flow)) return false;
            Vec3i f = RiverRules.FlowVec(flow);
            return f != null && f.X * face.Normali.X + f.Z * face.Normali.Z > 0;
        }

        /// <summary>
        /// Can reservoir water stand at pos? Either the basin holds it there (a full layer), or it is the overflow layer:
        /// one block above the lowest rim, only ever on top of standing water, from where it spills over that rim.
        /// </summary>
        public static bool CanStand(IBlockAccessor ba, BlockPos pos, Block ours)
        {
            Block below = ba.GetBlock(pos.DownCopy(), BlockLayersAccess.Fluid);
            // Never on top of lake or sea water.
            if (below.Id != 0 && !RiverFlow.IsRiver(below)) return false;
            if (Holds(ba, pos, ours, false)) return true;
            if (below.Id == 0 || below.LiquidLevel != RiverFlow.SourceLevel || below.LiquidCode != ours.LiquidCode) return false;
            if (IsPool(below) && !Holds(ba, pos.DownCopy(), ours, false)) return false;   // the overflow layer never stacks
            return Holds(ba, pos, ours, true);
        }

        /// <summary>
        /// Called for an existing full river source (moving or still) on each liquid update: should the cell above
        /// start (or continue) a reservoir? Schedules the fill; returns nothing.
        /// </summary>
        public static void CheckRise(IWorldAccessor world, BlockPos pos, Block block)
        {
            if (poolStill == null || !RiverRules.Config.Reservoirs || RiverTiers.IsSalt(block)) return;
            IBlockAccessor ba = world.BlockAccessor;
            string flow = RiverFlow.FlowOf(block);
            if (IsPoolSource(block))
            {
                // a reservoir layer rises where it holds
            }
            else if (RiverFlow.IsHorizontal(flow))
            {
                if (!IsDamFront(ba, pos, flow) || !RiverRules.IsFed(ba, pos, block, flow)) return;
            }
            else return;

            BlockPos up = pos.UpCopy();
            if (!Air(ba, up)) return;
            if (ba.GetBlock(pos, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(BlockFacing.UP, pos) >= 1f) return;
            if (!CanStand(ba, up, block)) return;
            Schedule(world, up);
        }

        static void Schedule(IWorldAccessor world, BlockPos up)
        {
            long key = (((long)up.X & 0xFFFFFF) << 40) | (((long)up.Z & 0xFFFFFF) << 16) | ((long)up.Y & 0xFFFF);
            lock (scheduled)
            {
                if (!scheduled.Add(key)) return;
                if (scheduled.Count > 20000) scheduled.Clear();
            }
            int delay = RiverRules.Config.ReservoirFillDelayMs + world.Rand.Next(1000);
            world.RegisterCallback((w, p, dt) =>
            {
                lock (scheduled) scheduled.Remove(key);
                Fill(w, p);
            }, up.Copy(), delay);
        }

        static void Fill(IWorldAccessor world, BlockPos up)
        {
            IBlockAccessor ba = world.BlockAccessor;
            long now = world.ElapsedMilliseconds;
            if (now - windowStartMs >= 1000) { windowStartMs = now; risesInWindow = 0; }
            if (risesInWindow >= RiverRules.Config.MaxReservoirFillsPerSecond)
            {
                Schedule(world, up);
                return;
            }

            // Still worth it? The water below must still be a full source and the cell must still hold.
            BlockPos pos = up.DownCopy();
            Block below = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (!RiverFlow.IsRiver(below) || below.LiquidLevel != RiverFlow.SourceLevel) return;
            if (!Air(ba, up) || !CanStand(ba, up, below)) return;

            risesInWindow++;
            Place(world, up);
        }

        /// <summary>Put reservoir water at pos and wake it and its neighbours, so the reservoir spreads and rises on.</summary>
        public static void Place(IWorldAccessor world, BlockPos pos)
        {
            IBlockAccessor ba = world.BlockAccessor;
            ba.SetBlock(poolStill.BlockId, pos, BlockLayersAccess.Fluid);
            poolStill.OnNeighbourBlockChange(world, pos, pos);
            RequestSettle(world, pos);
            BlockPos n = pos.Copy();
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                n.Set(pos).Add(face);
                Block b = ba.GetBlock(n, BlockLayersAccess.Fluid);
                if (b.Id != 0) b.OnNeighbourBlockChange(world, n, pos);
            }
        }

        /// <summary>
        /// Water spreading into pos next to a reservoir source at the same level: it becomes reservoir water if the
        /// basin holds there. Returns the block, or null.
        /// </summary>
        public static Block TryExtend(IBlockAccessor ba, BlockPos pos, Block spreading)
        {
            if (poolStill == null || !RiverRules.Config.Reservoirs) return null;
            if (spreading.LiquidCode != poolStill.LiquidCode || RiverTiers.IsSalt(spreading)) return null;
            BlockPos n = new BlockPos(pos.dimension);
            bool nextToPool = false;
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                n.Set(pos.X + face.Normali.X, pos.Y, pos.Z + face.Normali.Z);
                if (IsPoolSource(ba.GetBlock(n, BlockLayersAccess.Fluid)) && !RiverRules.Blocked(ba, n, pos)) { nextToPool = true; break; }
            }
            if (!nextToPool) return null;
            Block under = ba.GetBlock(pos.DownCopy(), BlockLayersAccess.Fluid);
            if (under.Id != 0 && !RiverFlow.IsRiver(under)) return null;   // never on lake or sea water
            if (!RiverRules.HasFloorAt(ba, pos, spreading)) return null;
            if (InRiverLayer(ba, pos)) return null;
            if (!CanStand(ba, pos, spreading)) return null;
            return poolStill;
        }

        static readonly HashSet<long> settling = new HashSet<long>();
        static readonly HashSet<long> doubtful = new HashSet<long>();

        static long Key(BlockPos p) => (((long)p.X & 0xFFFFFF) << 40) | (((long)p.Z & 0xFFFFFF) << 16) | ((long)p.Y & 0xFFFF);

        /// <summary>
        /// Ask for a settle pass over the reservoir connected to pos, a couple of seconds from now (one per area at a time).
        /// Liquid updates alone leave a reservoir ragged: cells that drained while a neighbour was briefly missing never
        /// refill, and falling water stays where a layer should be (0.4.7 test). A pass looks at the whole reservoir.
        /// </summary>
        public static void RequestSettle(IWorldAccessor world, BlockPos pos)
        {
            if (poolStill == null || !RiverRules.Config.Reservoirs) return;
            long area = Key(new BlockPos(pos.X >> 4, pos.Y >> 3, pos.Z >> 4, pos.dimension));
            lock (settling)
            {
                if (!settling.Add(area)) return;
                if (settling.Count > 5000) settling.Clear();
            }
            world.RegisterCallback((w, p, dt) =>
            {
                lock (settling) settling.Remove(area);
                Settle(w, p);
            }, pos.Copy(), RiverRules.Config.ReservoirFillDelayMs + world.Rand.Next(1000));
        }

        /// <summary>
        /// One settle step for the reservoir around pos: gather the connected reservoir water (and the gaps, partial and
        /// falling water inside it) up to MaxReservoirCells, then fill every gap that can stand and is next to the reservoir,
        /// and drain the top cells that can no longer stand. One layer per step, so filling and draining stay gradual;
        /// another step follows while anything changed.
        /// </summary>
        public static void Settle(IWorldAccessor world, BlockPos start)
        {
            IBlockAccessor ba = world.BlockAccessor;
            int max = RiverRules.Config.MaxReservoirCells;
            var seen = new HashSet<long>();
            var queue = new Queue<BlockPos>();
            var pools = new List<BlockPos>();
            var gaps = new List<BlockPos>();

            void Visit(BlockPos p)
            {
                if (seen.Count >= max || !seen.Add(Key(p))) return;
                if (ba.GetChunkAtBlockPos(p) == null) return;
                if (ba.GetBlock(p, BlockLayersAccess.SolidBlocks).Id != 0 && RiverRules.IsSolid(ba, p)) return;
                Block f = ba.GetBlock(p, BlockLayersAccess.Fluid);
                if (IsPoolSource(f)) { pools.Add(p); queue.Enqueue(p); return; }
                if (IsGap(f)) gaps.Add(p);
            }

            Visit(start);
            if (pools.Count == 0)
            {
                // Started from a gap or river cell: look around it for the reservoir.
                foreach (BlockFacing face in BlockFacing.ALLFACES) Visit(start.AddCopy(face));
            }
            while (queue.Count > 0 && seen.Count < max)
            {
                BlockPos p = queue.Dequeue();
                foreach (BlockFacing face in BlockFacing.ALLFACES) Visit(p.AddCopy(face));
            }
            if (pools.Count == 0) return;

            bool changed = false;
            // Full falling water with nothing falling into it, left in or beside the reservoir when a dam goes: it never
            // gets a liquid update of its own, and below it the river read as rapids for good (0.4.18 headless).
            foreach (BlockPos g in gaps)
            {
                Block gf = ba.GetBlock(g, BlockLayersAccess.Fluid);
                if (gf.Id == 0 || gf.LiquidLevel != RiverFlow.SourceLevel || RiverFlow.FlowOf(gf) != "d") continue;
                Block up = ba.GetBlock(g.UpCopy(), BlockLayersAccess.Fluid);
                if (up.Id != 0 && up.LiquidCode == gf.LiquidCode) continue;
                if (Trace.On) Trace.Log("orphan-fall", g, gf, "settle");
                ba.SetBlock(0, g, BlockLayersAccess.Fluid);
                Wake(world, g);
                changed = true;
            }
            // Drain: top cells (nothing standing above) that can no longer stand.
            foreach (BlockPos p in pools)
            {
                if (IsPoolSource(ba.GetBlock(p.UpCopy(), BlockLayersAccess.Fluid))) continue;
                long k = Key(p);
                if (CanStand(ba, p, poolStill)) { lock (doubtful) doubtful.Remove(k); continue; }
                // Only once it has failed on two passes in a row: a reservoir mid-change (a gap that is about to refill)
                // must not drain whole layers at once.
                bool second;
                lock (doubtful) { second = doubtful.Remove(k); if (!second) { doubtful.Add(k); if (doubtful.Count > 20000) doubtful.Clear(); } }
                if (!second) { changed = true; continue; }
                if (Trace.On) Trace.Log("settle-drain", p, poolStill, "below " + ba.GetBlock(p.DownCopy(), BlockLayersAccess.Fluid).Code?.Path + " strict [" + Explain(ba, p, poolStill, false) + "] rim [" + Explain(ba, p, poolStill, true) + "]");
                ba.SetBlock(0, p, BlockLayersAccess.Fluid);
                Wake(world, p);
                changed = true;
            }
            // Fill: gaps next to (or on top of) the reservoir, with a floor, where water can stand. Spread within the step
            // along each layer, so a layer fills in one go.
            var gapSet = new HashSet<long>();
            foreach (var g in gaps) gapSet.Add(Key(g));
            var fillQueue = new Queue<BlockPos>(gaps);
            int fills = 0;
            while (fillQueue.Count > 0 && fills < max)
            {
                BlockPos g = fillQueue.Dequeue();
                Block here = ba.GetBlock(g, BlockLayersAccess.Fluid);
                if (!IsGap(here)) continue;
                bool nextToPool = false;
                foreach (BlockFacing face in BlockFacing.HORIZONTALS)
                {
                    BlockPos n = g.AddCopy(face);
                    if (IsPoolSource(ba.GetBlock(n, BlockLayersAccess.Fluid)) && !RiverRules.Blocked(ba, n, g)) { nextToPool = true; break; }
                }
                Block below = ba.GetBlock(g.DownCopy(), BlockLayersAccess.Fluid);
                bool onWater = below.LiquidLevel == RiverFlow.SourceLevel && RiverFlow.IsRiver(below);
                if (!nextToPool && !(onWater && IsPoolSource(below))) continue;
                if (!RiverRules.HasFloorAt(ba, g, poolStill)) continue;
                if (InRiverLayer(ba, g)) continue;
                if (!CanStand(ba, g, poolStill)) continue;
                ba.SetBlock(poolStill.BlockId, g, BlockLayersAccess.Fluid);
                fills++;
                changed = true;
                // Neighbouring gaps on the same layer may now fill too.
                foreach (BlockFacing face in BlockFacing.HORIZONTALS)
                {
                    BlockPos n = g.AddCopy(face);
                    Block nf = ba.GetBlock(n, BlockLayersAccess.Fluid);
                    if (ba.GetBlock(n, BlockLayersAccess.SolidBlocks).Id != 0 && RiverRules.IsSolid(ba, n)) continue;
                    if (IsGap(nf)) fillQueue.Enqueue(n);
                }
            }
            if (changed)
            {
                // Blocks set here get no liquid tick of their own, so wake every reservoir cell on an open edge: vanilla
                // then spreads it (the overflow onto the dam crest) and the river around it catches up.
                // 0.4.8 woke 5% at random, and the overflow next to the dam never spread (0.4.9 test).
                foreach (BlockPos p in pools) WakeIfEdge(world, p);
                foreach (BlockPos g in gaps) if (IsPoolSource(ba.GetBlock(g, BlockLayersAccess.Fluid))) WakeIfEdge(world, g);
            }
            if (changed) RequestSettle(world, start);
        }

        /// <summary>
        /// pos lies in the river's own layer: a moving river source (not reservoir water) is beside it at the same level.
        /// Reservoir water never goes there. 0.4.13 let a refilling cell at the river surface become reservoir water, the
        /// whole river layer turned into reservoir water from it, and the lot filled and drained in turns (0.4.13 headless).
        /// </summary>
        static bool InRiverLayer(IBlockAccessor ba, BlockPos pos)
        {
            BlockPos n = new BlockPos(pos.dimension);
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                n.Set(pos.X + face.Normali.X, pos.Y, pos.Z + face.Normali.Z);
                Block b = ba.GetBlock(n, BlockLayersAccess.Fluid);
                if (IsPool(b) || !RiverFlow.IsRiver(b) || b.LiquidLevel != RiverFlow.SourceLevel) continue;
                if (RiverFlow.IsHorizontal(RiverFlow.FlowOf(b))) return true;
            }
            return false;
        }

        /// <summary>
        /// A cell a settle pass may fill: air, or partial or falling river water. Never a full river source: 0.4.10-0.4.12
        /// also queued those, so one pass turned the whole river under a reservoir into reservoir water, and with no
        /// current left it all drained away within seconds (0.4.12 headless).
        /// </summary>
        static bool IsGap(Block f)
        {
            if (f.Id == 0) return true;
            if (f.LiquidCode != poolStill.LiquidCode || !RiverFlow.IsRiver(f)) return false;
            return f.LiquidLevel < RiverFlow.SourceLevel || RiverFlow.FlowOf(f) == "d";
        }

        static void WakeIfEdge(IWorldAccessor world, BlockPos pos)
        {
            IBlockAccessor ba = world.BlockAccessor;
            Block here = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (!IsPoolSource(here)) return;
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                BlockPos n = pos.AddCopy(face);
                if (RiverRules.IsSolid(ba, n)) continue;
                if (IsPoolSource(ba.GetBlock(n, BlockLayersAccess.Fluid))) continue;
                here.OnNeighbourBlockChange(world, pos, n);
                Wake(world, pos);
                return;
            }
        }

        static void Wake(IWorldAccessor world, BlockPos pos)
        {
            IBlockAccessor ba = world.BlockAccessor;
            BlockPos n = pos.Copy();
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                n.Set(pos).Add(face);
                Block b = ba.GetBlock(n, BlockLayersAccess.Fluid);
                if (b.Id != 0) b.OnNeighbourBlockChange(world, n, pos);
            }
        }

        /// <summary>A reservoir source drains (lowers) once its basin no longer holds water at its level.</summary>
        public static bool ShouldDrain(IBlockAccessor ba, BlockPos pos, Block pool)
        {
            return !CanStand(ba, pos, pool);
        }
    }
}

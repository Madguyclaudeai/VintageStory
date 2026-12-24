using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    /// <summary>
    /// Fed rivers: the local rules that decide whether a river block is fed, how water entering a channel becomes river
    /// water, and which speed tier a river block runs at. Everything here runs only inside vanilla's own liquid update
    /// (when a block in or next to the water changes), so an untouched river costs nothing.
    ///
    /// Feed: a river source is fed if water reaches it from upstream, that is from one of the three cells behind it
    /// (straight back and the two back diagonals), from water above, or from a head (a river spring, a lake or other
    /// non-river water of the same liquid, or a waterfall). Only "behind" counts, never the sides, so a dam across the
    /// whole channel starves the reach below it and it drains row by row, while a single block or a gap is flowed around.
    /// </summary>
    public static class RiverRules
    {
        public static RiverCurrentsConfig Config = new RiverCurrentsConfig();

        static Block springBlock;

        static Block sinkBlock;

        /// <summary>A test river sink is beside or below pos.</summary>
        public static bool NextToSink(IBlockAccessor ba, BlockPos pos)
        {
            if (sinkBlock == null) return false;
            BlockPos n = new BlockPos(pos.dimension);
            foreach (BlockFacing f in BlockFacing.ALLFACES)
            {
                if (f == BlockFacing.UP) continue;
                n.Set(pos.X + f.Normali.X, pos.Y + f.Normali.Y, pos.Z + f.Normali.Z);
                if (ba.GetBlock(n, BlockLayersAccess.SolidBlocks).Id == sinkBlock.Id) return true;
            }
            return false;
        }

        public static void OnAssetsLoaded(IWorldAccessor world)
        {
            springBlock = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riverspring"));
            sinkBlock = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riversink"));
        }

        public static Vec3i FlowVec(string flow) => flow == null ? null : Cardinal.FromInitial(flow)?.Normali;

        static int Dot(Vec3i a, int dx, int dz) => a.X * dx + a.Z * dz;

        static string Rotate(string flow, int steps)
        {
            int i = Array.IndexOf(RiverFlow.HorizontalFlows, flow);
            if (i < 0) return null;
            return RiverFlow.HorizontalFlows[(i + steps + 8) % 8];
        }

        public static string RotateFlow(string flow, int steps) => Rotate(flow, steps);
        public static bool PassableTo(IBlockAccessor ba, BlockPos from, BlockPos to) => Passable(ba, from, to);
        public static bool IsSolid(IBlockAccessor ba, BlockPos pos) => IsSolidCell(ba, pos);
        public static bool HasFloorAt(IBlockAccessor ba, BlockPos pos, Block ours) => HasFloor(ba, pos, ours);

        static BlockFacing FacingOf(int dx, int dz)
        {
            if (dx > 0) return BlockFacing.EAST;
            if (dx < 0) return BlockFacing.WEST;
            if (dz > 0) return BlockFacing.SOUTH;
            return BlockFacing.NORTH;
        }

        /// <summary>True if water cannot pass from <paramref name="a"/> to the orthogonal neighbour <paramref name="b"/>.</summary>
        public static bool Blocked(IBlockAccessor ba, BlockPos a, BlockPos b)
        {
            BlockFacing face = FacingOf(b.X - a.X, b.Z - a.Z);
            if (ba.GetBlock(a, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(face, a) >= 1f) return true;
            return ba.GetBlock(b, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(face.Opposite, b) >= 1f;
        }

        /// <summary>Like <see cref="Blocked"/> but for any horizontal neighbour; a diagonal is open if either corner path is.</summary>
        static bool Passable(IBlockAccessor ba, BlockPos from, BlockPos to)
        {
            int dx = to.X - from.X, dz = to.Z - from.Z;
            if (dx == 0 || dz == 0) return !Blocked(ba, from, to);
            BlockPos c1 = new BlockPos(from.X + dx, from.Y, from.Z, from.dimension);
            BlockPos c2 = new BlockPos(from.X, from.Y, from.Z + dz, from.dimension);
            bool p1 = !Blocked(ba, from, c1) && !Blocked(ba, c1, to) && !IsSolidCell(ba, c1);
            bool p2 = !Blocked(ba, from, c2) && !Blocked(ba, c2, to) && !IsSolidCell(ba, c2);
            return p1 || p2;
        }

        /// <summary>A cell that is a bank: its solid block holds water back on every horizontal side.</summary>
        static bool IsSolidCell(IBlockAccessor ba, BlockPos pos)
        {
            Block solid = ba.GetBlock(pos, BlockLayersAccess.SolidBlocks);
            if (solid.Id == 0) return false;
            foreach (BlockFacing f in BlockFacing.HORIZONTALS)
            {
                if (solid.GetLiquidBarrierHeightOnSide(f, pos) < 1f) return false;
            }
            return true;
        }

        static bool SameLiquid(Block a, Block b) => a.LiquidCode != null && a.LiquidCode == b.LiquidCode;

        static bool IsRiverSource(Block b) => RiverFlow.IsRiver(b) && b.LiquidLevel == RiverFlow.SourceLevel;

        /// <summary>
        /// Does the neighbour at <paramref name="npos"/> feed water into <paramref name="pos"/>?
        /// River sources feed cells they flow toward or beside (not ones behind them); falling river water and
        /// non-river sources of the same liquid (lakes, ponds, the sea) feed every neighbour; a river spring feeds its neighbours.
        /// </summary>
        static bool Feeds(IBlockAccessor ba, BlockPos npos, BlockPos pos, Block ours)
        {
            if (springBlock != null && ba.GetBlock(npos, BlockLayersAccess.SolidBlocks).Id == springBlock.Id) return true;
            // Not loaded yet: assume fed, so rivers never drain at the edge of the loaded world.
            if (ba.GetChunkAtBlockPos(npos) == null) return true;
            Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
            // A frozen surface: the water runs on under the ice.
            if (n is BlockLakeIce) return true;
            // An estuary's salt river water is fed by the fresh river above it.
            bool estuary = RiverTiers.IsSalt(ours) && n.LiquidCode == "water" && RiverFlow.IsRiver(n);
            if (n.Id == 0 || (!SameLiquid(n, ours) && !estuary)) return false;
            string nflow = RiverFlow.FlowOf(n);
            if (RiverFlow.IsRiver(n))
            {
                if (nflow == "d") return true;
                // The foot of a one-block step: partial water with the spill above it (0.4.9 canal test faded here).
                // Only with a river source one up behind it flowing this way: two partial cells under a dam fed each
                // other and the reach below a dam never dried (0.4.10 headless test).
                if (n.LiquidLevel < RiverFlow.SourceLevel && !Ford.IsFord(n) && IsRiverWaterAbove(ba, npos))
                {
                    int dx = pos.X - npos.X, dz = pos.Z - npos.Z;
                    if ((dx == 0) != (dz == 0))
                    {
                        Cardinal dir = Cardinal.FromNormali(new Vec3i(dx, 0, dz));
                        if (dir != null && FellThisWay(ba, npos, dir)) return true;
                    }
                    return false;
                }
                // A reservoir (and its overflow) feeds every neighbour, like a lake.
                if (Reservoir.IsPoolSource(n)) return true;
                // A ford is shallow but carries the whole river: it feeds like a full source.
                if ((n.LiquidLevel != RiverFlow.SourceLevel && !Ford.IsFord(n)) || !RiverFlow.IsHorizontal(nflow)) return false;
                return Dot(FlowVec(nflow), pos.X - npos.X, pos.Z - npos.Z) >= 0;
            }
            // Vanilla water: a full source (lake, pond, sea) is a head; vanilla falling water feeds too.
            return n.LiquidLevel == RiverFlow.SourceLevel || nflow == "d";
        }

        /// <summary>Is the river block at pos, flowing <paramref name="flow"/>, fed from upstream, above or a head?</summary>
        public static bool IsFed(IBlockAccessor ba, BlockPos pos, Block ours, string flow)
        {
            // Water in a running wash (snowmelt or flash flood) has no spring upstream; the season keeps it.
            if (SeasonalRivers.IsWetWash(pos)) return true;
            // A full source or falling water above (a deeper layer, or a fall) keeps the block below full; partial water does not.
            BlockPos up = pos.UpCopy();
            Block above = ba.GetBlock(up, BlockLayersAccess.Fluid);
            if (above is BlockLakeIce) return true;
            if (above.Id != 0 && SameLiquid(above, ours) && (above.LiquidLevel == RiverFlow.SourceLevel || RiverFlow.FlowOf(above) == "d")
                && ba.GetBlock(pos, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(BlockFacing.UP, pos) < 1f
                && ba.GetBlock(up, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(BlockFacing.DOWN, up) < 1f)
            {
                return true;
            }

            BlockPos npos = new BlockPos(pos.dimension);
            if (flow == "still")
            {
                // Still shallows: fed by any orthogonal neighbour that is fed water (a moving river source, a head or another still cell).
                foreach (BlockFacing f in BlockFacing.HORIZONTALS)
                {
                    npos.Set(pos.X + f.Normali.X, pos.Y, pos.Z + f.Normali.Z);
                    if (springBlock != null && ba.GetBlock(npos, BlockLayersAccess.SolidBlocks).Id == springBlock.Id) return true;
                    if (Blocked(ba, npos, pos)) continue;
                    if (Feeds(ba, npos, pos, ours)) return true;
                    Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                    if (IsRiverSource(n) && RiverFlow.FlowOf(n) == "still" && SameLiquid(n, ours)) return true;
                }
                return false;
            }

            string back = Rotate(flow, 4);
            if (back == null) return true;
            foreach (int rot in new[] { 0, -1, 1 })
            {
                Vec3i o = FlowVec(Rotate(back, rot));
                npos.Set(pos.X + o.X, pos.Y, pos.Z + o.Z);
                // A spring feeds through its own (solid) face.
                if (springBlock != null && ba.GetBlock(npos, BlockLayersAccess.SolidBlocks).Id == springBlock.Id) return true;
                if (!Passable(ba, npos, pos)) continue;
                if (Feeds(ba, npos, pos, ours)) return true;
            }
            return false;
        }

        /// <summary>For the trace: what each upstream neighbour of a river block is, and whether it feeds.</summary>
        public static string ExplainFeed(IBlockAccessor ba, BlockPos pos, Block ours, string flow)
        {
            var sb = new System.Text.StringBuilder();
            Block above = ba.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid);
            sb.Append("above ").Append(above.Id == 0 ? "air" : above.Code.Path);
            string back = Rotate(flow, 4);
            if (back == null) return sb.ToString();
            BlockPos npos = new BlockPos(pos.dimension);
            foreach (int rot in new[] { 0, -1, 1 })
            {
                Vec3i o = FlowVec(Rotate(back, rot));
                npos.Set(pos.X + o.X, pos.Y, pos.Z + o.Z);
                Block solid = ba.GetBlock(npos, BlockLayersAccess.SolidBlocks);
                Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                sb.Append("; ").Append(Rotate(back, rot)).Append(": ")
                  .Append(solid.Id != 0 ? solid.Code.Path + "/" : "")
                  .Append(n.Id == 0 ? "air" : n.Code.Path)
                  .Append(Passable(ba, npos, pos) ? "" : " (blocked)")
                  .Append(Feeds(ba, npos, pos, ours) ? " FEEDS" : "");
            }
            return sb.ToString();
        }

        /// <summary>Water can stand here as river water: something holds it from below (ground, a flume floor, or water).</summary>
        static bool HasFloor(IBlockAccessor ba, BlockPos pos, Block ours)
        {
            if (ba.GetBlock(pos, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(BlockFacing.DOWN, pos) >= 1f) return true;
            BlockPos down = pos.DownCopy();
            if (ba.GetMostSolidBlock(down).GetLiquidBarrierHeightOnSide(BlockFacing.UP, down) >= 1f) return true;
            Block below = ba.GetBlock(down, BlockLayersAccess.Fluid);
            return below.Id != 0 && SameLiquid(below, ours) && below.LiquidLevel == RiverFlow.SourceLevel;
        }

        static bool SolidFloor(IBlockAccessor ba, BlockPos pos)
        {
            if (ba.GetBlock(pos, BlockLayersAccess.SolidBlocks).GetLiquidBarrierHeightOnSide(BlockFacing.DOWN, pos) >= 1f) return true;
            BlockPos down = pos.DownCopy();
            return ba.GetMostSolidBlock(down).GetLiquidBarrierHeightOnSide(BlockFacing.UP, down) >= 1f;
        }

        /// <summary>
        /// Cells from pos to the bank in direction (dx, dz), not counting pos; -1 if no bank within the configured reach.
        /// A bank is anything that holds water back on that side.
        /// </summary>
        static int ReachToBank(IBlockAccessor ba, BlockPos pos, int dx, int dz)
        {
            int max = Config.MaxChannelHalfWidth;
            BlockPos a = pos.Copy();
            BlockPos b = new BlockPos(pos.dimension);
            for (int i = 0; i <= max; i++)
            {
                b.Set(a.X + dx, a.Y, a.Z + dz);
                if (Blocked(ba, a, b) || IsSolidCell(ba, b)) return i;
                a.Set(b);
            }
            return -1;
        }

        /// <summary>Bank-to-bank width of the channel at pos, across the flow; -1 if it is not a channel (open on a side).</summary>
        public static int ChannelWidth(IBlockAccessor ba, BlockPos pos, string flow)
        {
            Vec3i f = FlowVec(flow);
            if (f == null) return -1;
            // For diagonal flow, measure across both axes and take the narrower.
            int best = -1;
            if (f.X != 0) best = Across(ba, pos, 0, 1);
            if (f.Z != 0)
            {
                int w = Across(ba, pos, 1, 0);
                if (w >= 0 && (best < 0 || w < best)) best = w;
            }
            return best;
        }

        static int Across(IBlockAccessor ba, BlockPos pos, int dx, int dz)
        {
            int a = ReachToBank(ba, pos, dx, dz);
            if (a < 0) return -1;
            int b = ReachToBank(ba, pos, -dx, -dz);
            if (b < 0) return -1;
            return a + b + 1;
        }

        /// <summary>Depth of the water column at pos (water cells above and below, counting pos), up to 4.</summary>
        static int Depth(IBlockAccessor ba, BlockPos pos, Block ours)
        {
            int depth = 1;
            BlockPos p = pos.DownCopy();
            for (int dir = -1; dir <= 1; dir += 2)
            {
                p.Set(pos.X, pos.Y + dir, pos.Z);
                while (depth < 4)
                {
                    Block b = ba.GetBlock(p, BlockLayersAccess.Fluid);
                    if (b.Id == 0 || (!SameLiquid(b, ours) && !(b is BlockLakeIce))) break;
                    depth++;
                    p.Y += dir;
                }
            }
            return depth;
        }

        /// <summary>Top water cell of the column at pos (same liquid, up to 4 above).</summary>
        static BlockPos SurfaceOf(IBlockAccessor ba, BlockPos pos, Block ours)
        {
            BlockPos p = pos.UpCopy();
            int k = 0;
            while (k < 4)
            {
                Block b = ba.GetBlock(p, BlockLayersAccess.Fluid);
                if (b.Id == 0 || !SameLiquid(b, ours)) break;
                p.Y++;
                k++;
            }
            p.Y--;
            return p;
        }

        /// <summary>Falling river water within 3 blocks upstream (same level or one up): the foot of a weir or step.</summary>
        static bool BelowFall(IBlockAccessor ba, BlockPos pos, string flow)
        {
            Vec3i f = FlowVec(flow);
            BlockPos p = new BlockPos(pos.dimension);
            for (int k = 1; k <= 3; k++)
            {
                for (int dy = 0; dy <= 1; dy++)
                {
                    p.Set(pos.X - f.X * k, pos.Y + dy, pos.Z - f.Z * k);
                    Block b = ba.GetBlock(p, BlockLayersAccess.Fluid);
                    // Only water that is really falling (more water above it): a leftover falling block after a dam
                    // was removed kept the reach below it rapids for good (0.4.15/0.4.16 headless).
                    if (RiverFlow.IsRiver(b) && RiverFlow.FlowOf(b) == "d" && IsRiverWaterAbove(ba, p)) return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Speed tier for a river block: rapids below a fall; otherwise from the channel width (narrow fast, wide slow),
        /// one tier slower where the water is only one block deep in a channel at least 3 wide (the shallows).
        /// Returns null when the width can't be measured (open water), meaning "keep the current tier".
        /// </summary>
        public static RiverTier? TierFor(IBlockAccessor ba, BlockPos pos, Block ours, string flow)
        {
            if (!RiverFlow.IsHorizontal(flow)) return null;
            if (BelowFall(ba, pos, flow)) return RiverTier.Rapids;
            var reach = ReachMap.At(ba, pos);
            if (reach.Present) return PlannedTier(ba, pos, ours, flow, reach);
            // Measure the width at the surface: lower layers are narrower where the shallows step up, and a 3-wide
            // bottom layer under a 5-wide calm river read as rapids (0.4.3 test).
            int width = ChannelWidth(ba, SurfaceOf(ba, pos, ours), flow);
            if (width < 0) return null;
            RiverTier tier = RiverTiers.FromWidth(width);
            int depth = Depth(ba, pos, ours);
            if (width >= 3 && depth == 1) tier = RiverTiers.Slower(tier);
            // Deep water runs slow: pools 4 or more deep (below falls, outside bends) stay slow.
            if (depth >= 4 && tier < RiverTier.Slow) tier = RiverTier.Slow;
            return Seasonal(pos, tier, depth >= 4);
        }

        /// <summary>
        /// A worldgen river column (0.8.0): the slope set its speed when it was made. A narrowing of the channel (a player's
        /// walls, a gate) raises it one level, a widening lowers it one; the shallows run one slower; marked pools stay slow.
        /// </summary>
        static RiverTier? PlannedTier(IBlockAccessor ba, BlockPos pos, Block ours, string flow, Reach reach)
        {
            if (reach.Pool) return RiverTier.Slow;
            RiverTier tier = reach.Tier;
            int width = ChannelWidth(ba, SurfaceOf(ba, pos, ours), flow);
            if (width > 0 && reach.Width > 0)
            {
                // Diagonal flow is measured along the axes, which reads about 1.4 times the true width.
                Vec3i f = FlowVec(flow);
                float planned = reach.Width * (f.X != 0 && f.Z != 0 ? 1.41f : 1f);
                if (width <= planned * 0.7f && planned - width >= 2) tier = RiverTiers.Faster(tier);
                else if (width >= planned * 1.6f && width - planned >= 3) tier = RiverTiers.Slower(tier);
            }
            int depth = Depth(ba, pos, ours);
            if (depth == 1 && (width < 0 || width >= 3)) tier = RiverTiers.Slower(tier);
            return Seasonal(pos, tier, false);
        }

        /// <summary>Seasonal rivers: one tier faster in spring and snowmelt, one slower in late summer (still shallows stay still).</summary>
        static RiverTier Seasonal(BlockPos pos, RiverTier tier, bool pool)
        {
            var seasons = SeasonalRivers.Instance?.Model;
            if (seasons == null || !Config.Seasons || tier == RiverTier.Still || pool) return tier;
            int shifted = (int)tier + seasons.PhaseAt(pos).Shift;
            return (RiverTier)GameMath.Clamp(shifted, (int)RiverTier.Rapids, (int)RiverTier.Slow);
        }

        /// <summary>
        /// Water spreading into pos from a river: should it become a river source here, and flowing which way?
        /// Yes when a neighbour feeds it, the cell has a floor, and it lies in a channel across the new flow.
        /// The flow carries on in the feeder's direction; where water turns sideways out of a river (into a side canal,
        /// or round a corner) it flows away from the feeder. Returns the block to place, or null to leave it to vanilla.
        /// </summary>
        public static Block TryPromote(IWorldAccessor world, BlockPos pos, Block spreading)
        {
            IBlockAccessor ba = world.BlockAccessor;
            if (!HasFloor(ba, pos, spreading)) return null;
            // Standing on water rather than ground (the upper layer of a deep river): only carried straight on from a
            // river source at this level. Turning sideways or leaving still water here made a new river layer on top of
            // the river beside a reservoir, which then spread down the whole reach and never drained (0.4.10 headless).
            bool onWater = !SolidFloor(ba, pos);

            BlockPos npos = new BlockPos(pos.dimension);
            // Pass 0: water carried straight on from an orthogonal neighbour (or off a fall). Pass 1: water turning
            // sideways into a canal, or leaving a lake. Pass 2: water carried on from a diagonal neighbour.
            // Straight-on wins, so a gap in a river refills with the river's own current; a diagonal feeder comes last,
            // or a canal's first cell takes the river's current from the river cell beside its mouth (0.4.3-0.4.7 bug).
            for (int pass = 0; pass < 3; pass++)
            foreach (Cardinal c in Cardinal.ALL)
            {
                if (onWater && pass == 1) continue;
                npos.Set(pos.X - c.Normali.X, pos.Y, pos.Z - c.Normali.Z);   // neighbour on the side opposite c, so pos lies in direction c from it
                Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                if (!SameLiquid(n, spreading)) continue;
                string nflow = RiverFlow.FlowOf(n);
                if (!RiverFlow.IsRiver(n))
                {
                    // Outlet from a lake or pond: a full still vanilla fresh water source next to a dug channel.
                    if (pass != 1 || c.IsDiagonal || !Config.LakeOutlets || n.LiquidCode != "water" || n.LiquidLevel != RiverFlow.SourceLevel || nflow != "still") continue;
                    string oflow = c.Initial;
                    int ow = ChannelWidth(ba, pos, oflow);
                    if (ow < 1 || ow > Config.MaxCanalWidth) continue;
                    if (!Passable(ba, npos, pos)) continue;
                    if (!IsFed(ba, pos, spreading, oflow)) continue;
                    RiverTier otier = TierFor(ba, pos, spreading, oflow) ?? RiverTier.Calm;
                    if (otier == RiverTier.Still) otier = RiverTier.Slow;
                    Block outlet = RiverTiers.SourceBlock(world, otier, oflow, false);
                    if (outlet != null) return outlet;
                    continue;
                }

                string flow;
                if (nflow == "d" || (n.LiquidLevel < RiverFlow.SourceLevel && RiverFlow.IsRiver(n) && !Ford.IsFord(n) && IsRiverWaterAbove(ba, npos)))
                {
                    // (0.4.9: the foot of a one-block step is partial water with the spill above it, not "d".)
                    // Foot of a fall: carry on the way the water was going when it went over the edge
                    // (a river source behind the falling column, a few blocks up, flowing this way).
                    if (pass != 0 || c.IsDiagonal || !FellThisWay(ba, npos, c)) continue;
                    flow = c.Initial;
                }
                else if (pass == 1 && !c.IsDiagonal && n.LiquidLevel == RiverFlow.SourceLevel && nflow == "still"
                    && (Reservoir.IsPoolSource(n) || RiverFlow.IsRiver(n)))
                {
                    // Outlet: river water leaving a reservoir or still water into a narrow channel runs away from it.
                    flow = c.Initial;
                    int w = ChannelWidth(ba, pos, flow);
                    if (w < 1 || w > Config.MaxCanalWidth) continue;
                }
                else if (n.LiquidLevel == RiverFlow.SourceLevel && RiverFlow.IsHorizontal(nflow))
                {
                    int dot = Dot(FlowVec(nflow), c.Normali.X, c.Normali.Z);
                    if (dot > 0) { if (pass != (c.IsDiagonal ? 2 : 0)) continue; flow = nflow; }
                    else if (dot == 0 && !c.IsDiagonal && pass == 1)
                    {
                        // Turning out of the river sideways: only into a narrow channel (a side canal or a bend),
                        // never along the river's own bed, or a draining reach would refill itself sideways.
                        flow = c.Initial;
                        int w = ChannelWidth(ba, pos, flow);
                        if (w < 0 || w > Config.MaxCanalWidth) continue;
                    }
                    else continue;
                }
                else continue;

                if (!Passable(ba, npos, pos)) continue;
                if (ChannelWidth(ba, pos, flow) < 0) continue;
                if (!IsFed(ba, pos, n, flow)) continue;

                RiverTier tier = TierFor(ba, pos, n, flow) ?? TierOfBlock(n);
                Block result = RiverTiers.SourceBlock(world, tier, flow, RiverTiers.IsSalt(n));
                if (result != null) return result;
            }
            return null;
        }

        /// <summary>
        /// Vanilla water only spreads toward a drop when one is in reach, so a drained shallow beside a running river
        /// (dry cell, ground under it) never refills (0.4.15 headless: the shallows below a dam stayed dry for good).
        /// Called for a moving river source on its own update: if a side neighbour is such a dry cell that would be a
        /// river cell, fill it a moment later.
        /// </summary>
        public static void RefillBeside(IWorldAccessor world, BlockPos pos, Block source, string flow)
        {
            Vec3i f = FlowVec(flow);
            if (f == null || (f.X != 0 && f.Z != 0)) return;
            IBlockAccessor ba = world.BlockAccessor;
            // Both sides, and straight ahead: below a dam spill vanilla sent the water down into the lower layer and
            // the surface layer never ran on (0.4.16 headless).
            for (int side = -1; side <= 3; side += 2)
            {
                BlockPos n = side == 3
                    ? new BlockPos(pos.X + f.X, pos.Y, pos.Z + f.Z, pos.dimension)
                    : new BlockPos(pos.X + f.Z * side, pos.Y, pos.Z - f.X * side, pos.dimension);
                if (ba.GetBlock(n, BlockLayersAccess.Fluid).Id != 0) continue;
                Block solid = ba.GetBlock(n, BlockLayersAccess.SolidBlocks);
                if (solid.Id != 0 && solid.Replaceable < 6000) continue;
                if (Blocked(ba, pos, n)) continue;
                // Never next to a test sink: it empties those cells, and refilling them looped ~44 times a second (0.4.17).
                if (NextToSink(ba, n)) continue;
                if (!SolidFloor(ba, n))
                {
                    // Ahead, a full river source below is floor too (the top layer of a deeper river).
                    Block under = ba.GetBlock(n.DownCopy(), BlockLayersAccess.Fluid);
                    if (side != 3 || !RiverFlow.IsRiver(under) || under.LiquidLevel != RiverFlow.SourceLevel || Reservoir.IsPool(under)) continue;
                }
                BlockPos target = n;
                BlockPos src = pos.Copy();
                world.RegisterCallback((w, p2, dt) =>
                {
                    IBlockAccessor b2 = w.BlockAccessor;
                    if (b2.GetBlock(p2, BlockLayersAccess.Fluid).Id != 0) return;
                    Block here = b2.GetBlock(src, BlockLayersAccess.Fluid);
                    if (!RiverFlow.IsRiver(here) || here.LiquidLevel != RiverFlow.SourceLevel) return;
                    Block fill = TryPromote(w, p2, here);
                    if (fill == null || fill.LiquidLevel != RiverFlow.SourceLevel) return;
                    if (Trace.On) Trace.Log("refill", p2, fill, "beside " + here.Code.Path);
                    b2.SetBlock(fill.BlockId, p2, BlockLayersAccess.Fluid);
                    fill.OnNeighbourBlockChange(w, p2, src);
                }, target, 500 + world.Rand.Next(500));
            }
        }

        static bool IsRiverWaterAbove(IBlockAccessor ba, BlockPos pos)
        {
            Block above = ba.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid);
            return above.Id != 0 && RiverFlow.IsRiver(above);
        }

        static bool FellThisWay(IBlockAccessor ba, BlockPos fallPos, Cardinal c)
        {
            BlockPos p = new BlockPos(fallPos.dimension);
            for (int dy = 1; dy <= 6; dy++)
            {
                p.Set(fallPos.X - c.Normali.X, fallPos.Y + dy, fallPos.Z - c.Normali.Z);
                Block b = ba.GetBlock(p, BlockLayersAccess.Fluid);
                // (0.4.11 also took any reservoir water up behind as a fall, so cells beside a reservoir turned into
                // river sources flowing away from it and stacked two stray layers over the whole river. A spill over a
                // dam crest leaves as a river source on the crest, which the check below already finds.)
                if (!IsRiverSource(b)) continue;
                Vec3i f = FlowVec(RiverFlow.FlowOf(b));
                if (f != null && Dot(f, c.Normali.X, c.Normali.Z) > 0) return true;
            }
            return false;
        }

        public static RiverTier TierOfBlock(Block b)
        {
            switch (b.Attributes?["riverTier"].AsString("calm"))
            {
                case "rapids": return RiverTier.Rapids;
                case "slow": return RiverFlow.FlowOf(b) == "still" ? RiverTier.Still : RiverTier.Slow;
                default: return RiverTier.Calm;
            }
        }
    }
}

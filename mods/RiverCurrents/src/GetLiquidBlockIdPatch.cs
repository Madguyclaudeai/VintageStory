using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    /// <summary>
    /// Vanilla re-aims every water block from the height differences of its 8 neighbours
    /// (<see cref="BlockBehaviorFiniteSpreadingLiquid.GetLiquidBlockId"/>). A source surrounded by sources
    /// sees no difference and turns <c>still</c>, which is why rivers lose their current.
    ///
    /// For river water this postfix:
    /// 1. keeps the current of a river source that already has one (or keeps a still river source still), and
    ///    sets its speed tier from the channel (width, depth, a fall upstream) — see <see cref="RiverRules.TierFor"/>;
    /// 2. when a block becomes a source (a gap refilling), takes the majority current of the neighbouring river
    ///    sources, but only if that spot is fed (fed rivers);
    /// 3. when river water spreads into a channel (a canal, a drained bed refilling, the foot of a step),
    ///    turns it into a river source that carries the current on (<see cref="RiverRules.TryPromote"/>).
    /// Falling water ("d") and anything that is not river water are left to vanilla.
    /// </summary>
    [HarmonyPatch(typeof(BlockBehaviorFiniteSpreadingLiquid), nameof(BlockBehaviorFiniteSpreadingLiquid.GetLiquidBlockId))]
    public static class GetLiquidBlockIdPatch
    {
        public static void Postfix(IWorldAccessor world, BlockPos pos, Block block, int liquidLevel, ref int __result)
        {
            var config = RiverRules.Config;
            // Test sink: river water next to one vanishes (the river runs on out of the test area).
            if (RiverFlow.IsRiver(block) && RiverRules.NextToSink(world.BlockAccessor, pos)) { __result = 0; return; }
            // A ford holds its level while fed, whatever spreads into it or tries to raise or lower it.
            if (config.FedRivers && RiverFlow.IsRiver(block))
            {
                Block here = world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid);
                if (Ford.IsFord(here) && here.LiquidCode == block.LiquidCode)
                {
                    Block held = Ford.Hold(world, pos, here);
                    if (held != null) { __result = held.BlockId; return; }
                }
            }
            if (!RiverFlow.IsRiver(block))
            {
                // Vanilla fresh water spreading out of a lake into a dug channel: an outlet.
                if (config.FedRivers && config.LakeOutlets && liquidLevel >= 1 && liquidLevel < RiverFlow.SourceLevel && block.LiquidCode == "water")
                {
                    Block outlet = RiverRules.TryPromote(world, pos, block);
                    if (outlet != null) __result = outlet.BlockId;
                }
                return;
            }

            if (liquidLevel < RiverFlow.SourceLevel)
            {
                if (!config.FedRivers || liquidLevel < 1) return;
                Block pooled = Reservoir.TryExtend(world.BlockAccessor, pos, block);
                if (pooled != null) { __result = pooled.BlockId; return; }
                Block promoted = RiverRules.TryPromote(world, pos, block);
                if (promoted != null)
                {
                    __result = promoted.BlockId;
                    if (Trace.On) Trace.Log("promote", pos, promoted, "from " + block.Code.Path + " level " + liquidLevel);
                }
                return;
            }

            string ownFlow = RiverFlow.FlowOf(block);
            IBlockAccessor ba = world.BlockAccessor;

            if (block.LiquidLevel == RiverFlow.SourceLevel && (RiverFlow.IsHorizontal(ownFlow) || ownFlow == "still"))
            {
                // An existing river source keeps its current (or stays still) ...
                __result = block.BlockId;
                // ... and backs up into a reservoir if it is dammed (or is a reservoir layer that can rise).
                if (config.FedRivers) Reservoir.CheckRise(world, pos, block);
                if (config.FedRivers && RiverFlow.IsHorizontal(ownFlow) && !Reservoir.IsPool(block)) RiverRules.RefillBeside(world, pos, block, ownFlow);
                if (ownFlow == "still" || !config.WidthTiers) return;
                // ... and runs at the speed its channel gives it.
                RiverTier? tier = RiverRules.TierFor(ba, pos, block, ownFlow);
                if (tier != null && tier.Value != RiverRules.TierOfBlock(block))
                {
                    Block target = RiverTiers.SourceBlock(world, tier.Value, ownFlow, RiverTiers.IsSalt(block));
                    if (target != null) __result = target.BlockId;
                }
                return;
            }

            // Becoming a source (a gap refilling between sources).
            if (RiverFlow.FlowOf(world.Blocks[__result]) == "d") return;
            if (config.FedRivers)
            {
                Block pooled = Reservoir.TryExtend(ba, pos, block);
                if (pooled != null) { __result = pooled.BlockId; return; }
                // Carried on from a feeder (straight on, or turning into a canal): same rule as spreading water.
                // 0.4.3: a canal's first cell became a source here, took the still vote and stopped the canal.
                Block carried = RiverRules.TryPromote(world, pos, block);
                if (carried != null) { __result = carried.BlockId; return; }
            }
            string flow = RiverFlow.VoteNeighbourFlow(ba, pos, block) ?? (RiverFlow.IsHorizontal(ownFlow) ? ownFlow : null);
            if (Trace.On) Trace.Log("vote", pos, block, "flow " + (flow ?? "none"));
            if (flow == null) return;
            if (config.FedRivers && !RiverRules.IsFed(ba, pos, block, flow))
            {
                // Not fed from upstream (below a dam): don't refill.
                __result = block.BlockId;
                return;
            }

            RiverTier newTier = (config.WidthTiers ? RiverRules.TierFor(ba, pos, block, flow) : null) ?? RiverRules.TierOfBlock(block);
            if (newTier == RiverTier.Still && RiverRules.TierOfBlock(block) != RiverTier.Slow && RiverRules.TierOfBlock(block) != RiverTier.Still) newTier = RiverTier.Slow;
            Block result = RiverTiers.SourceBlock(world, newTier, flow, RiverTiers.IsSalt(block)) ?? world.GetBlock(block.CodeWithParts(flow, "7"));
            if (result != null) __result = result.BlockId;
        }
    }

    /// <summary>
    /// Fed rivers: vanilla never lowers a source block. This prefix lowers a river source that has lost its feed
    /// (a dam or closed gate upstream), so the reach below drains row by row; vanilla then drains the partial water
    /// as usual. Capped per second (config MaxDrainsPerSecond) so a big river empties gradually.
    /// </summary>
    [HarmonyPatch(typeof(BlockBehaviorFiniteSpreadingLiquid), "TryLoweringLiquidLevel")]
    public static class TryLoweringLiquidLevelPatch
    {
        static long windowStartMs;
        static int drainsInWindow;

        public static bool Prefix(Block ourLiquid, IWorldAccessor world, BlockPos pos, ref bool __result)
        {
            if (RiverRules.Config.FedRivers && Ford.IsFord(ourLiquid) && Ford.Hold(world, pos, ourLiquid) != null)
            {
                __result = false;   // a fed ford is not lowered; vanilla carries on spreading from it
                return false;
            }
            if (!RiverRules.Config.FedRivers || ourLiquid.LiquidLevel != RiverFlow.SourceLevel || !RiverFlow.IsRiver(ourLiquid)) return true;
            string flow = RiverFlow.FlowOf(ourLiquid);
            if (flow == "d")
            {
                // A full falling block with nothing falling into it is left over (a column that stood where a dam was):
                // vanilla counts it as a source and never lowers it (0.4.17 headless: 28 stuck after the undam).
                IBlockAccessor fba = world.BlockAccessor;
                Block above = fba.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid);
                if (above.Id != 0 && above.LiquidCode == ourLiquid.LiquidCode) return true;
                if (Trace.On) Trace.Log("orphan-fall", pos, ourLiquid, "nothing above");
                fba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                BlockPos wp = pos.Copy();
                foreach (BlockFacing face in BlockFacing.ALLFACES)
                {
                    wp.Set(pos).Add(face);
                    Block n = fba.GetBlock(wp, BlockLayersAccess.Fluid);
                    if (n.Id != 0) n.OnNeighbourBlockChange(world, wp, pos);
                }
                __result = true;
                return false;
            }

            IBlockAccessor ba = world.BlockAccessor;
            if (Reservoir.IsPool(ourLiquid))
            {
                // Reservoir water stays while its basin holds it; once the dam goes it drains layer by layer.
                if (!Reservoir.ShouldDrain(ba, pos, ourLiquid)) return true;
                // Reservoir water drains only through the settle pass (top layer first, after two failed checks), never
                // cell by cell here: lowering single cells let whole layers collapse and refill in turns (0.4.13 headless).
                Reservoir.RequestSettle(world, pos);
                __result = false;
                return false;
            }
            else if (RiverRules.IsFed(ba, pos, ourLiquid, flow)) return true;

            __result = true;   // handled: skip vanilla's spreading for this update

            long now = world.ElapsedMilliseconds;
            if (now - windowStartMs >= 1000)
            {
                windowStartMs = now;
                drainsInWindow = 0;
            }
            if (drainsInWindow >= RiverRules.Config.MaxDrainsPerSecond)
            {
                // Over the cap: look again in a second.
                world.RegisterCallback((w, p, dt) =>
                {
                    Block b = w.BlockAccessor.GetBlock(p, BlockLayersAccess.Fluid);
                    if (b.Id != 0) b.OnNeighbourBlockChange(w, p, p);
                }, pos.Copy(), 1000 + world.Rand.Next(500));
                return false;
            }
            drainsInWindow++;
            if (Trace.On) Trace.Log("lower", pos, ourLiquid, RiverRules.ExplainFeed(ba, pos, ourLiquid, flow));

            Block lower = world.GetBlock(ourLiquid.CodeWithParts(RiverFlow.IsHorizontal(flow) ? flow : "still", "6"));
            if (lower == null) return true;
            ba.SetBlock(lower.BlockId, pos, BlockLayersAccess.Fluid);

            // Wake this block (so vanilla keeps lowering it) and its neighbours (so the reach below checks its feed).
            lower.OnNeighbourBlockChange(world, pos, pos);
            BlockPos npos = pos.Copy();
            foreach (BlockFacing face in BlockFacing.ALLFACES)
            {
                npos.Set(pos).Add(face);
                Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                if (n.Id != 0) n.OnNeighbourBlockChange(world, npos, pos);
            }
            foreach (Cardinal c in Cardinal.ALL)
            {
                if (!c.IsDiagonal) continue;
                npos.Set(pos.X + c.Normali.X, pos.Y, pos.Z + c.Normali.Z);
                Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                if (n.Id != 0) n.OnNeighbourBlockChange(world, npos, pos);
            }
            return false;
        }
    }
}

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
    /// For river water at source height this postfix:
    /// 1. keeps the current of a river source that already has one (or keeps a still river source still), and
    /// 2. when a block becomes a source (a gap refilling) or would otherwise go still,
    ///    takes the majority current of the neighbouring river sources ("self-healing").
    /// Falling water ("d") and anything that is not river water are left to vanilla.
    /// </summary>
    [HarmonyPatch(typeof(BlockBehaviorFiniteSpreadingLiquid), nameof(BlockBehaviorFiniteSpreadingLiquid.GetLiquidBlockId))]
    public static class GetLiquidBlockIdPatch
    {
        public static void Postfix(IWorldAccessor world, BlockPos pos, Block block, int liquidLevel, ref int __result)
        {
            if (liquidLevel != RiverFlow.SourceLevel || !RiverFlow.IsRiver(block)) return;

            string ownFlow = RiverFlow.FlowOf(block);
            string flow;

            if (block.LiquidLevel == RiverFlow.SourceLevel && (RiverFlow.IsHorizontal(ownFlow) || ownFlow == "still"))
            {
                // An existing river source keeps what it has: its current, or stillness (still shallows of slow rivers).
                if (ownFlow == "still")
                {
                    __result = block.BlockId;
                    return;
                }
                flow = ownFlow;
            }
            else
            {
                if (RiverFlow.FlowOf(world.Blocks[__result]) == "d") return;
                flow = RiverFlow.VoteNeighbourFlow(world.BlockAccessor, pos, block)
                    ?? (RiverFlow.IsHorizontal(ownFlow) ? ownFlow : null);
            }

            if (flow == null) return;

            Block target = world.GetBlock(block.CodeWithParts(flow, RiverFlow.SourceLevel.ToString()));
            if (target != null) __result = target.BlockId;
        }
    }
}

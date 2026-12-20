using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>
    /// Helpers for telling river water apart from vanilla water and for choosing its current.
    /// </summary>
    public static class RiverFlow
    {
        public const int SourceLevel = 7;

        /// <summary>Flow variants that carry a horizontal current, in the order ties are broken.</summary>
        public static readonly string[] HorizontalFlows = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };

        private static readonly HashSet<string> horizontalSet = new HashSet<string>(HorizontalFlows);

        /// <summary>True for any block that opts in with <c>attributes.riverCurrent: true</c>.</summary>
        public static bool IsRiver(Block block)
        {
            return block != null && block.Attributes != null && block.Attributes["riverCurrent"].AsBool(false);
        }

        public static bool IsHorizontal(string flow) => flow != null && horizontalSet.Contains(flow);

        public static string FlowOf(Block block) => block?.Variant?["flow"];

        /// <summary>
        /// Majority current of the river sources around <paramref name="pos"/> (all 8 horizontal neighbours),
        /// or null if none of them is a flowing river source of the same liquid.
        /// </summary>
        public static string VoteNeighbourFlow(IBlockAccessor blockAccessor, BlockPos pos, Block self)
        {
            int[] counts = new int[HorizontalFlows.Length];
            bool any = false;
            BlockPos npos = pos.Copy();

            foreach (Cardinal cardinal in Cardinal.ALL)
            {
                npos.Set(pos.X + cardinal.Normali.X, pos.Y, pos.Z + cardinal.Normali.Z);
                Block neighbour = blockAccessor.GetBlock(npos, BlockLayersAccess.Fluid);
                if (!IsRiver(neighbour) || neighbour.LiquidLevel != SourceLevel || neighbour.LiquidCode != self.LiquidCode) continue;

                int index = System.Array.IndexOf(HorizontalFlows, FlowOf(neighbour));
                if (index < 0) continue;
                counts[index]++;
                any = true;
            }

            if (!any) return null;

            int best = 0;
            for (int i = 1; i < counts.Length; i++)
            {
                if (counts[i] > counts[best]) best = i;
            }
            return HorizontalFlows[best];
        }
    }
}

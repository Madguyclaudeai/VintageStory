using Vintagestory.API.Common;

namespace RiverCurrents
{
    /// <summary>River speed tiers, fastest first. Each tier is its own block type with the vanilla water variants.</summary>
    public enum RiverTier
    {
        Rapids = 0,
        Calm = 1,
        Slow = 2,
        /// <summary>The still shallows of a slow river: the slow block type's "still" variant.</summary>
        Still = 3
    }

    public static class RiverTiers
    {
        public const string Domain = "rivercurrents";

        /// <summary>Block type code for a tier (Still uses the slow block type).</summary>
        public static string BlockCode(RiverTier tier, bool salt = false)
        {
            switch (tier)
            {
                case RiverTier.Rapids: return salt ? "riversaltrapids" : "riverrapids";
                case RiverTier.Calm: return salt ? "riversalt" : "riverwater";
                default: return salt ? "riversaltslow" : "riverslow";
            }
        }

        /// <summary>Salt-water river block (estuaries, mouths at the sea).</summary>
        public static bool IsSalt(Block block) => block?.Attributes?["riverSalt"].AsBool(false) ?? false;

        /// <summary>One tier slower: shallows run one tier slower than the river's centre.</summary>
        public static RiverTier Slower(RiverTier tier) => tier == RiverTier.Still ? RiverTier.Still : tier + 1;

        /// <summary>One tier faster (a narrowing or a gorge); still water becomes slow.</summary>
        public static RiverTier Faster(RiverTier tier) => tier == RiverTier.Still ? RiverTier.Slow : tier == RiverTier.Rapids ? RiverTier.Rapids : tier - 1;

        /// <summary>
        /// Speed from channel width, like real water: the same flow squeezed into a narrow channel runs faster,
        /// spread wide it slows. Width in blocks of water across.
        /// </summary>
        public static RiverTier FromWidth(int width)
        {
            if (width <= 3) return RiverTier.Rapids;
            if (width <= 8) return RiverTier.Calm;
            return RiverTier.Slow;
        }

        /// <summary>The full-height river source block for a tier flowing in <paramref name="flow"/> ("n", "ne", ...).</summary>
        public static Block SourceBlock(IWorldAccessor world, RiverTier tier, string flow, bool salt = false)
        {
            string variant = tier == RiverTier.Still ? "still" : flow;
            return world.GetBlock(new AssetLocation(Domain, BlockCode(tier, salt) + "-" + variant + "-" + RiverFlow.SourceLevel));
        }

        public static bool TryParse(string name, out RiverTier tier)
        {
            switch (name)
            {
                case "rapids": tier = RiverTier.Rapids; return true;
                case "calm": tier = RiverTier.Calm; return true;
                case "slow": tier = RiverTier.Slow; return true;
                default: tier = RiverTier.Calm; return false;
            }
        }
    }
}

using System;
using Vintagestory.API.MathTools;

namespace RiverCurrents.Worldgen
{
    /// <summary>
    /// Size and speed of a planned river (0.8.0, the land-and-rivers design): flow sets width and depth, slope sets speed.
    /// </summary>
    public static class RiverShape
    {
        static RiverCurrentsConfig Cfg => RiverRules.Config;

        public static int MaxWidth => Math.Max(16, Cfg.MaxRiverWidth);

        /// <summary>
        /// Width in blocks from the flow (springs upstream). Small rivers follow the old 1 + 2 sqrt(Q); a linear term takes
        /// the biggest rivers to about 64 at GreatRiverDischarge (squared, so only the few largest rivers grow great). A single spring is a 2-wide creek.
        /// </summary>
        public static float Width(int discharge)
        {
            if (discharge <= 1) return 2f;
            float q = discharge;
            float r = q / Math.Max(1f, Cfg.GreatRiverDischarge);
            float w = 1f + 2f * (float)Math.Sqrt(q) + 50f * r * r;
            return GameMath.Clamp(w, 2f, MaxWidth);
        }

        /// <summary>Water depth in the middle of a river this wide: 2 for small rivers, up to 8 for the widest.</summary>
        public static int CentreDepth(float width) => GameMath.Clamp(2 + (int)(width / 12f), 2, 8);

        /// <summary>
        /// Depth at a point this far inside the water's edge (blocks): one block at the edge (the shallows), deepening
        /// one block per 1.5 blocks in, up to the centre depth, so wide rivers have a sloping bed instead of a box.
        /// </summary>
        public static int DepthAt(float width, float insideEdge)
        {
            int d = 1 + (int)(insideEdge / 1.5f);
            return GameMath.Clamp(d, 1, CentreDepth(width));
        }

        /// <summary>Speed level from the water's drop per block along the river.</summary>
        public static RiverTier SlopeTier(float dropPerBlock)
        {
            if (dropPerBlock >= Cfg.RapidsSlope) return RiverTier.Rapids;
            if (dropPerBlock >= Cfg.CalmSlope) return RiverTier.Calm;
            return RiverTier.Slow;
        }

        /// <summary>Flat floodplain width beside a lowland river this wide (before the valley side rises).</summary>
        public static float FloodplainWidth(float width)
        {
            float fp = width <= 12 ? width * 0.8f : 9.6f + 0.4f * (width - 12);
            return Math.Min(24f, fp);
        }
    }
}

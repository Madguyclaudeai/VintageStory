namespace Magic
{
    /// <summary>ModConfig/magic.json. The worldgen settings should stay the same for the life of a world, or lines won't meet at the edge of explored land.</summary>
    public class MagicConfig
    {
        /// <summary>Blocks between planned nexuses, on average. Lines crossing in between add minor ones.</summary>
        public int NexusSpacing = 2400;
        /// <summary>Of the planned nexuses, how many are major (3 lines), great (4 lines) or overloaded (all lines). The rest are minor.</summary>
        public double MajorPercent = 38, GreatPercent = 16, OverloadedPercent = 4;
        /// <summary>Energy per hour on the strongest stretch of a single line.</summary>
        public double LinePowerPerHour = 100;
        /// <summary>Whether a nexus reshapes the ground (volcano cones, basins).</summary>
        public bool ShapeTerrain = true;
        /// <summary>Glowing plants per surface block next to a strong line. 0 turns them off.</summary>
        public double PlantsAlongLines = 0.05;
    }
}

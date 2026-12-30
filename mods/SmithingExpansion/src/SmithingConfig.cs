namespace SmithingExpansion
{
    /// <summary>ModConfig/smithingexpansion.json. The server's values count.</summary>
    public class SmithingConfig
    {
        public const string FileName = "smithingexpansion.json";

        /// <summary>The helve hammer works toward any selected recipe instead of only plates and blooms.</summary>
        public bool HelveHammerAnyRecipe = true;
        /// <summary>For recipes vanilla leaves to the smith, only one in this many hits moves metal.</summary>
        public int HelveHammerHitsPerVoxel = 3;

        /// <summary>A piece that breaks while quenching leaves a shattered head instead of nothing.</summary>
        public bool ShatteredHeads = true;

        /// <summary>Air per real second from a large bellows at axle speed 1. A hand-pumped bellows gives about 0.15.</summary>
        public float BellowsAirPerSecond = 0.35f;
        /// <summary>How much faster a bloomery burns through its charge with a large bellows at axle speed 1 (1 = twice as fast).</summary>
        public float BellowsBloomerySpeedup = 1f;

        public bool Quality = true;
        /// <summary>
        /// Most hammer strikes for masterwork, fine and good work, as a share of the voxels in the finished shape.
        /// Anything above the last one is plain work, which is exactly as good as vanilla.
        /// </summary>
        public float[] QualityStrikeLimits = { 0.6f, 0.9f, 1.3f };
        /// <summary>Taking an unfinished piece off the anvil counts as this share of the shape's voxels in strikes. The first time is free.</summary>
        public float ReheatStrikes = 0.1f;
        /// <summary>Quality of anything a helve hammer had a part in, 0 (plain) to 3 (masterwork).</summary>
        public int MachineQuality = 0;
        /// <summary>Added durability for good, fine and masterwork tools.</summary>
        public float[] DurabilityBonus = { 0.05f, 0.10f, 0.20f };
        /// <summary>Added mining speed and attack power for good, fine and masterwork tools.</summary>
        public float[] PowerBonus = { 0f, 0.05f, 0.10f };
    }
}

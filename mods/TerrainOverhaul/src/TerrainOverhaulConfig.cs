namespace TerrainOverhaul
{
    /// <summary>ModConfig/terrainoverhaul.json. Changes only affect chunks generated afterwards.</summary>
    public class TerrainOverhaulConfig
    {
        /// <summary>Shape valleys around rivers.</summary>
        public bool Valleys = true;
        /// <summary>Scales how wide valleys are (1 = default).</summary>
        public float ValleyWidth = 1f;
        /// <summary>Also shape valleys that have no river: side valleys in wet land, washes and canyons in dry land.</summary>
        public bool DryValleys = true;
        /// <summary>Share of dry, warm land that gets canyons, 0 to 1.</summary>
        public float CanyonShare = 0.5f;
        /// <summary>How deep canyons cut below the land around them, in blocks at world height 256.</summary>
        public int CanyonDepth = 28;
        /// <summary>Share of valley sides with river terraces, 0 to 1.</summary>
        public float TerraceShare = 0.35f;
        /// <summary>
        /// Inland ground below sea level only holds water where the sea, a river or a rainy climate supplies it. False: the
        /// game floods all of it, as it does without this mod.
        /// </summary>
        public bool FedLakes = true;
        /// <summary>Channels from snowy mountains keep a lake in low ground they reach, all year. Needs DryValleys.</summary>
        public bool SnowmeltLakes = true;
        /// <summary>How far below sea level dry land may go, in blocks. Canyons and side valleys may also cut down this far.</summary>
        public int DryDepth = 25;
        /// <summary>Rainfall (0 to 1) that keeps a lake filled without a river, in hot land. Colder land needs up to 45% less.</summary>
        public float LakeRainfall = 0.5f;
    }
}

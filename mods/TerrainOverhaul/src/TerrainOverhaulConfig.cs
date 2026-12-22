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
    }
}

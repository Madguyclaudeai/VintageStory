namespace NewClimates
{
    /// <summary>ModConfig/newclimates.json. The layout part is copied into each world when it is first loaded, so changing it later never cuts seams into an old world.</summary>
    public class NewClimatesConfig
    {
        /// <summary>Typical width of one climate region, in blocks.</summary>
        public int RegionSize = 1500;
        /// <summary>How much of the land becomes a new climate, by kind. The rest stays as the game makes it.</summary>
        public float EarthlyShare = 0.34f;
        public float StrangeShare = 0.07f;
        public float EvilShare = 0.05f;
        /// <summary>No region starts closer to the world's spawn than this.</summary>
        public int SpawnDistance = 500;
        /// <summary>Strange and evil regions keep this far from spawn.</summary>
        public int StrangeSpawnDistance = 2500;
        /// <summary>Lone volcanoes, craters and giant trees outside their own regions. 0 turns them off, 1 is normal.</summary>
        public float LandmarkChance = 1f;
        /// <summary>Codes of climates that shouldn't be made, such as "blight".</summary>
        public string[] Disabled = new string[0];

        /// <summary>Fog, light and colour inside regions such as fog barrens and shadow woods.</summary>
        public bool Atmosphere = true;
        /// <summary>Gas from volcanic vents hurts whoever stands in it.</summary>
        public bool ToxicGas = true;
    }
}

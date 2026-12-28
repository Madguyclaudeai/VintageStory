namespace SmoothTerrain
{
    /// <summary>ModConfig/smoothterrain.json. Changes only affect chunks generated afterwards.</summary>
    public class SmoothTerrainConfig
    {
        /// <summary>Lay thin layers on soil, forest floor, sand and gravel slopes.</summary>
        public bool Layers = true;
        /// <summary>How many blocks away from a step the ground may start to rise towards it, 1 to 8.</summary>
        public int RampLength = 6;
        /// <summary>Place half-thick rock pieces on sheer cliffs.</summary>
        public bool CliffPieces = true;
        /// <summary>How uneven sheer cliffs are, 0 for flat faces, 1 is normal.</summary>
        public float CliffVariation = 1;
    }
}

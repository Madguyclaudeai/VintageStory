namespace SmoothTerrain
{
    /// <summary>ModConfig/smoothterrain.json. Changes only affect chunks generated afterwards.</summary>
    public class SmoothTerrainConfig
    {
        /// <summary>Move the ground of steep land into even slopes and sheer walls. Needs new land.</summary>
        public bool ReshapeSlopes = true;
        /// <summary>Lay thin layers on soil, forest floor, sand and gravel slopes.</summary>
        public bool Layers = true;
        /// <summary>How many blocks away from a step the ground may start to rise towards it, 1 to 8.</summary>
        public int RampLength = 6;
        /// <summary>Straighten sheer cliffs with half-thick rock pieces.</summary>
        public bool CliffPieces = true;
    }
}

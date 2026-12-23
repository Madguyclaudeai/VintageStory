namespace GeologyProspecting
{
    /// <summary>ModConfig/geologyprospecting.json</summary>
    public class GeologyConfig
    {
        /// <summary>False leaves ore placement to the game. Prospecting still reads real ore.</summary>
        public bool OreGeneration = true;
        /// <summary>1 = the game's own overall ore amounts.</summary>
        public float OreAmount = 1f;
        /// <summary>Size of each deposit. Bigger deposits are rarer, so the overall amount stays the same.</summary>
        public float DepositSize = 1f;
        /// <summary>Indicator plants and stained rock above ore.</summary>
        public bool SurfaceSigns = true;

        /// <summary>How far to the sides a survey sample reaches, in blocks. It reaches twice as far down.</summary>
        public int SurveyRange = 48;
        /// <summary>How far the close-up mode of the pick reaches, in blocks. 0 turns the mode off.</summary>
        public int CloseUpRange = 8;
        /// <summary>Samples at most this far apart are combined into direction hints.</summary>
        public int CombineRange = 96;
        /// <summary>Readings are shared with the members of your player groups.</summary>
        public bool ShareWithGroups = true;
        /// <summary>Greatest distance between two sounding rods.</summary>
        public int SoundingRange = 96;
    }
}

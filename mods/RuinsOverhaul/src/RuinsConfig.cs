namespace RuinsOverhaul
{
    /// <summary>ModConfig/ruinsoverhaul.json. World generation settings only change land that is made afterwards.</summary>
    public class RuinsConfig
    {
        /// <summary>Chance that a 768 by 768 block square holds a ruined town, where the land allows one.</summary>
        public float TownChance = 0.6f;
        /// <summary>Chance that a 1536 by 1536 block square hides a buried town.</summary>
        public float BuriedTownChance = 0.6f;
        /// <summary>No town closer to the world spawn than this many blocks.</summary>
        public int MinSpawnDistance = 250;
        /// <summary>Old roads between towns.</summary>
        public bool Roads = true;
        /// <summary>Share of towns with an old mine, 0 to 1.</summary>
        public float MineChance = 0.45f;

        /// <summary>Leave out the game's own ruined villages, towns and cities (loose groups of single ruins).</summary>
        public bool ReplaceVanillaVillages = true;
        /// <summary>How many of the game's lone surface ruins stay. 1 = all, 0 = none. Rare lore ruins, traders and translocators always stay.</summary>
        public float LoneSurfaceRuins = 0.5f;
        /// <summary>How many of the game's scattered underground ruins stay.</summary>
        public float LoneUndergroundRuins = 0.5f;

        /// <summary>Ceilings that come down when someone walks over the grit below them.</summary>
        public bool FallingCeilings = true;
        /// <summary>Damage factor of a falling ceiling.</summary>
        public float FallingCeilingDamage = 1f;
        /// <summary>Tell players the name of a town when they first enter it.</summary>
        public bool AnnounceTowns = true;
    }
}

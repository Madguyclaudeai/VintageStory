namespace HarshSeasons
{
    /// <summary>ModConfig/harshseasons.json. Read by the server; the client only shows what the server tells it.</summary>
    public class HarshConfig
    {
        /// <summary>Deepest snow, in layers of an eighth of a block. 16 is two blocks; 3 is the vanilla depth.</summary>
        public int MaxSnowLayers = 16;

        /// <summary>Snow gets deeper than vanilla where the middle of winter averages below this (°C).</summary>
        public float DeepSnowStartsBelow = -15f;

        /// <summary>Snow can reach MaxSnowLayers where the middle of winter averages this or colder (°C).</summary>
        public float FullDepthBelow = -28f;

        /// <summary>How fast deep snow builds up compared with vanilla. Only used where snow can get deep.</summary>
        public float SnowfallMultiplier = 1.5f;

        /// <summary>Fireplaces also warm rooms that share a wall or door with theirs.</summary>
        public bool HeatNeighbourRooms = true;

        /// <summary>A fireplace lets its fire die down once its room is this warm (°C).</summary>
        public float ComfortTemperature = 21f;

        /// <summary>Hours a full load of firewood burns at full heat. A warm room burns it more slowly.</summary>
        public float FireplaceLoadHours = 24f;

        /// <summary>Multiplies the heat of every fire.</summary>
        public float HeatMultiplier = 1f;

        /// <summary>A fire in an enclosed room without a chimney fills it with smoke, which hurts and finally smothers the fire.</summary>
        public bool Smoke = true;

        /// <summary>Whether that also goes for ordinary firepits.</summary>
        public bool FirepitsSmoke = true;

        public float SmokeDamageMultiplier = 1f;

        /// <summary>Food spoils at the room's temperature in a heated room.</summary>
        public bool WarmRoomsSpoilFood = true;
    }
}

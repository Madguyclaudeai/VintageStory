using ProtoBuf;

namespace TemporalScars
{
    /// <summary>ModConfig/temporalscars.json. The server's settings are sent to clients.</summary>
    [ProtoContract(ImplicitFields = ImplicitFields.AllPublic)]
    public class ScarConfig
    {
        /// <summary>The world is divided into squares of this many blocks; each holds at most one scar. Changing the layout settings of an existing world moves its scars.</summary>
        public int ScarSpacing = 6000;

        /// <summary>Chance that such a square has a scar.</summary>
        public float ScarChance = 0.6f;

        public int ScarMinRadius = 170;
        public int ScarMaxRadius = 450;

        /// <summary>No scars this close to the middle of the map, where players start.</summary>
        public int DistanceFromSpawn = 1500;

        /// <summary>How fast scars wear down stability. 0 makes them harmless.</summary>
        public float Severity = 1f;

        /// <summary>How many creatures scars throw at players. 0 turns that off.</summary>
        public float CreatureMultiplier = 1f;

        /// <summary>How much faster food spoils, hides cure and crops grow in fast time.</summary>
        public float FastTime = 6f;

        /// <summary>Rain falls upward in scars.</summary>
        public bool ReversedRain = true;

        /// <summary>Flowing water in scars pushes against its flow.</summary>
        public bool ReversedCurrents = true;

        /// <summary>Hollows stuck in one season, on their own in ordinary land.</summary>
        public bool SeasonPockets = true;
        public int PocketSpacing = 2500;
        public float PocketChance = 0.5f;

        /// <summary>In-game days a condenser needs for one temporal gear.</summary>
        public float CondenserDaysPerGear = 6f;
    }
}

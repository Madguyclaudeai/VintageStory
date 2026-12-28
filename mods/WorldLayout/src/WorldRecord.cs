using ProtoBuf;

namespace WorldLayout
{
    /// <summary>What a world's save remembers about its planet. Worlds without one keep the game's own maps.</summary>
    [ProtoContract]
    public class WorldRecord
    {
        public const string Key = "worldlayout";

        /// <summary>The <see cref="Plan.PlanetPlan.Version"/> the world was made with.</summary>
        [ProtoMember(1)] public int PlanVersion;
        [ProtoMember(2)] public int StartX;
        [ProtoMember(3)] public int StartZ;
        /// <summary>The start has been picked on the planet map, or the default kept. Until then it can still move.</summary>
        [ProtoMember(4)] public bool StartSettled;
        /// <summary>Story places have been moved from the middle of the map to the start.</summary>
        [ProtoMember(5)] public bool StoryPlaced;
        /// <summary>The start's height has been checked against real ground.</summary>
        [ProtoMember(6)] public bool SpawnChecked;
        /// <summary>Land, in percent of the planet.</summary>
        [ProtoMember(7)] public int LandPercent = 35;
        /// <summary>The <see cref="Plan.DriftPattern"/> picked in the world settings, by name. Empty: the seed picks.</summary>
        [ProtoMember(8)] public string Drift = "";
    }
}

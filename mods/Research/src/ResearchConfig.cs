using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using ProtoBuf;

namespace Research
{
    public enum HintStrength { Off, Mild, Strong }

    /// <summary>ModConfig/research.json on the server; clients get a copy when they join.</summary>
    [ProtoContract]
    public class ResearchConfig
    {
        /// <summary>Open the journal instead of the survival handbook in survival mode.</summary>
        [ProtoMember(1, IsRequired = true)] public bool ReplaceHandbook = true;
        /// <summary>Hide knapping recipes until the player has worked the shape out by chipping freely.</summary>
        [ProtoMember(2, IsRequired = true)] public bool FreeKnapping = true;
        [ProtoMember(3, IsRequired = true)] [JsonConverter(typeof(StringEnumConverter))] public HintStrength KnappingHints = HintStrength.Strong;
        /// <summary>How close (blocks) a player must be to a fire, forge or kiln to learn from it.</summary>
        [ProtoMember(4, IsRequired = true)] public int ObserveRange = 12;
        /// <summary>Readings of heat are rounded outward to steps of this many degrees.</summary>
        [ProtoMember(5, IsRequired = true)] public int HeatStep = 50;
        /// <summary>Chance to forget each fact on death when the world setting researchDeathLoss is "some".</summary>
        [ProtoMember(6, IsRequired = true)] public float SomeLossChance = 0.25f;
        /// <summary>In survival mode, item texts show the melting point only as far as the player has found it out.</summary>
        [ProtoMember(7, IsRequired = true)] public bool HideMeltingPoints = true;
        /// <summary>A library desk only works in an enclosed room with bookshelves.</summary>
        [ProtoMember(8, IsRequired = true)] public bool LibraryNeedsRoom = true;
        /// <summary>How many bookshelves or scroll racks that room needs.</summary>
        [ProtoMember(9, IsRequired = true)] public int LibraryShelves = 1;
    }
}

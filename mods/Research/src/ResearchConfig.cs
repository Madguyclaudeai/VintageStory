using ProtoBuf;

namespace Research
{
    /// <summary>ModConfig/research.json on the server; clients get a copy when they join.</summary>
    [ProtoContract]
    public class ResearchConfig
    {
        /// <summary>Open the journal instead of the survival handbook in survival mode.</summary>
        [ProtoMember(1, IsRequired = true)] public bool ReplaceHandbook = true;
        /// <summary>With the journal in its place, still offer the handbook from there, and for things the player has no notes on.</summary>
        [ProtoMember(10, IsRequired = true)] public bool HandbookInJournal = true;
        // 2 and 3 were the knapping settings of versions up to 0.3.2
        /// <summary>How close (blocks) a player must be to a fire, forge or kiln to learn from it.</summary>
        [ProtoMember(4, IsRequired = true)] public int ObserveRange = 12;
        /// <summary>Readings of heat are rounded outward to steps of this many degrees.</summary>
        [ProtoMember(5, IsRequired = true)] public int HeatStep = 50;
        /// <summary>Chance to forget each fact on death when the world setting researchDeathLoss is "some".</summary>
        [ProtoMember(6, IsRequired = true)] public float SomeLossChance = 0.25f;
        // 7 hid melting points in item texts in 0.2.1 to 0.3.2
        /// <summary>A library desk only works in an enclosed room with bookshelves.</summary>
        [ProtoMember(8, IsRequired = true)] public bool LibraryNeedsRoom = true;
        /// <summary>How many bookshelves or scroll racks that room needs.</summary>
        [ProtoMember(9, IsRequired = true)] public int LibraryShelves = 1;
        /// <summary>Where the journal's symbol is on the screen: bottomright, bottomleft, topright, topleft or off.</summary>
        [ProtoMember(11)] public string JournalSymbol = "bottomright";
        /// <summary>Shows on every page how it got its category, for testing how the things of other mods are sorted: on, off, or auto for those who have the Debug Export mod.</summary>
        [ProtoMember(12)] public string ShowSorting = "auto";
    }
}

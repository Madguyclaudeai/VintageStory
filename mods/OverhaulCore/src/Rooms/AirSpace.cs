using System.Collections.Generic;
using Vintagestory.API.MathTools;

namespace OverhaulCore.Rooms
{
    public enum PlaceKind
    {
        /// <summary>Open to the sky, or with too little roof to matter.</summary>
        Outdoors,
        /// <summary>Not sealed, but with a roof over it: a porch, a cave, an open barn.</summary>
        Sheltered,
        /// <summary>Sealed on all sides.</summary>
        Room
    }

    /// <summary>What <see cref="RoomFinder.Look"/> says about a position.</summary>
    public readonly struct Place
    {
        public readonly PlaceKind Kind;

        /// <summary>The connected air around the position. Null outdoors, and when only part of an open space was needed.</summary>
        public readonly AirSpace Space;

        /// <summary>Part of the space is in chunks that aren't loaded, so the answer may still change.</summary>
        public bool Unsure => Space != null && Space.Incomplete;

        public Place(PlaceKind kind, AirSpace space)
        {
            Kind = kind;
            Space = space;
        }
    }

    /// <summary>A block in a space, or in its walls, that has a "roomFeature" attribute.</summary>
    public readonly struct RoomFeature
    {
        public readonly string Code;
        public readonly BlockPos Pos;

        public RoomFeature(string code, BlockPos pos)
        {
            Code = code;
            Pos = pos;
        }
    }

    /// <summary>
    /// Connected air, as facts and never as a type of room: what a mechanic does with it is up to the mechanic.
    /// If it isn't sealed, the search stopped early and only <see cref="Sealed"/> and <see cref="Contains"/> mean anything.
    /// </summary>
    public class AirSpace
    {
        public bool Sealed { get; internal set; }
        public bool Incomplete { get; internal set; }

        /// <summary>Blocks of air.</summary>
        public int Volume { get; internal set; }

        /// <summary>Wall faces of stone, earth and ceramics, and of anything else. Counted like the game counts them.</summary>
        public int CoolingFaces { get; internal set; }
        public int OtherFaces { get; internal set; }

        /// <summary>Columns of the space that get full daylight, and those that don't.</summary>
        public int SunnyColumns { get; internal set; }
        public int DarkColumns { get; internal set; }

        /// <summary>First and last block on each axis.</summary>
        public Cuboidi Box { get; internal set; }

        /// <summary>One bit per block of <see cref="Box"/>, in the order the game's own Room uses.</summary>
        public byte[] Cells { get; internal set; }

        /// <summary>Doors that seal but let a draft through, such as the crude door.</summary>
        public IReadOnlyList<BlockPos> DraftyDoors { get; internal set; }
        public IReadOnlyList<RoomFeature> Features { get; internal set; }

        /// <summary>Free for mods to remember what they worked out about this space. A new search starts with an empty one.</summary>
        public readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> Memo = new();

        public float SunnyShare => (float)SunnyColumns / System.Math.Max(1, SunnyColumns + DarkColumns);
        public int SizeX => Box.X2 - Box.X1 + 1;
        public int SizeY => Box.Y2 - Box.Y1 + 1;
        public int SizeZ => Box.Z2 - Box.Z1 + 1;

        internal long[] Chunks;
        internal volatile bool Dirty;
        internal long SearchedMs, RecheckMs;
        internal double CostMs;

        public bool Contains(BlockPos pos)
        {
            int x = pos.X - Box.X1, y = pos.InternalY - Box.Y1, z = pos.Z - Box.Z1;
            if (x < 0 || y < 0 || z < 0 || pos.X > Box.X2 || pos.InternalY > Box.Y2 || pos.Z > Box.Z2) return false;
            int index = (y * SizeZ + z) * SizeX + x;
            return (Cells[index >> 3] & (1 << (index & 7))) != 0;
        }
    }

    /// <summary>Where air gets out of a place, for things that drift towards a leak.</summary>
    public readonly struct Leak
    {
        /// <summary>The opening itself.</summary>
        public readonly BlockPos Pos;

        /// <summary>A spot a few blocks along the way there, so round a corner the draft goes round it too.</summary>
        public readonly BlockPos Towards;

        /// <summary>Steps through the air to the opening.</summary>
        public readonly int Distance;

        public Leak(BlockPos pos, BlockPos towards, int distance)
        {
            Pos = pos;
            Towards = towards;
            Distance = distance;
        }
    }
}

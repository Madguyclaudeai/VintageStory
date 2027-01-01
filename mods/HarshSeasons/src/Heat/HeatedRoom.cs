using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>The warmth and smoke of one room. Saved with the world; the room itself is looked up again from its anchor.</summary>
    [ProtoContract]
    public class HeatedRoom
    {
        [ProtoMember(1)] public int X;
        [ProtoMember(2)] public int Y;
        [ProtoMember(3)] public int Z;
        [ProtoMember(4)] public float Temperature;

        /// <summary>0 is clear air, 1 is so thick that fires go out.</summary>
        [ProtoMember(5)] public float Smoke;
        [ProtoMember(6)] public double LastHours;

        public Room Room;
        public RoomEnvelope Envelope;
        public long MeasuredMs;
        public readonly List<IRoomFire> Fires = new List<IRoomFire>();

        /// <summary>Catching up on time nobody was here, when only fires that burn while away count.</summary>
        public bool WasAway;

        /// <summary>Temperature outside, last time it was worked out.</summary>
        public float Outside;

        public BlockPos Anchor
        {
            get => new BlockPos(X, Y, Z, 0);
            set { X = value.X; Y = value.Y; Z = value.Z; }
        }

        public bool Enclosed => Room != null && Room.ExitCount == 0;
    }

    /// <summary>What clients are told, so tooltips and food spoilage show the right numbers.</summary>
    [ProtoContract]
    public class RoomStates
    {
        [ProtoMember(1)] public List<HeatedRoom> Rooms = new List<HeatedRoom>();
    }
}

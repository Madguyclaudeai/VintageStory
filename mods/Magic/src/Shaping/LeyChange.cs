using System;
using Magic.Ley;
using ProtoBuf;

namespace Magic.Shaping
{
    /// <summary>One thing players did to a line. The savegame keeps them in order; done again in that order they give the same lines.</summary>
    [ProtoContract]
    public class LeyChange
    {
        /// <summary>Points to each side of a bend that move with it: a longer curve for a harder pull.</summary>
        const double PointsPerBlock = 2.5 / LeyLine.Step;
        const double LeastReach = 8;

        [ProtoMember(1)] public long LineId;
        /// <summary>Where the line's own nexus is, to find it by.</summary>
        [ProtoMember(2)] public double AnchorX;
        [ProtoMember(3)] public double AnchorZ;
        /// <summary>Place along the line, in points.</summary>
        [ProtoMember(4)] public double At;
        /// <summary>How far it was pulled there.</summary>
        [ProtoMember(5)] public double Dx;
        [ProtoMember(6)] public double Dz;
        /// <summary>How much stronger it was made there.</summary>
        [ProtoMember(7)] public double Boost;

        public double Reach => Math.Max(LeastReach, Math.Sqrt(Dx * Dx + Dz * Dz) * PointsPerBlock);

        public static LeyChange On(LeyLine line, double at) => new LeyChange { LineId = line.Id, AnchorX = line.X[line.Anchor], AnchorZ = line.Z[line.Anchor], At = at };

        public LeyLine Apply(LeyLine line) => Boost > 0 ? line.Boosted(At, Boost) : line.Bent(At, Dx, Dz, Reach);
    }

    /// <summary>A nexus that players made by crossing lines. Its landscape spreads from the heart over some weeks and then stops.</summary>
    [ProtoContract]
    public class NewNexus
    {
        [ProtoMember(1)] public long Id;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Z;
        /// <summary>Day it came to be.</summary>
        [ProtoMember(4)] public double Day;
        /// <summary>Blocks around the middle that are done.</summary>
        [ProtoMember(5)] public int Grown = -1;
        [ProtoMember(6)] public string Palette;
        [ProtoMember(7)] public bool HasHeart;
    }
}

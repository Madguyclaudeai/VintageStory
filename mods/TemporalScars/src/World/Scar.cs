using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.MathTools;

namespace TemporalScars
{
    public enum ScarOrigin { Device, Battle, Wound }

    public enum AnomalyKind { Fast, Still, Echo }

    /// <summary>A small area inside a scar where time misbehaves in one particular way.</summary>
    [ProtoContract]
    public class Anomaly
    {
        [ProtoMember(1)] public AnomalyKind Kind;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Z;
        [ProtoMember(4)] public float Radius;

        public bool Contains(double x, double z)
        {
            double dx = x - X, dz = z - Z;
            return dx * dx + dz * dz < Radius * Radius;
        }
    }

    /// <summary>A region where time is broken. It never moves, grows or spreads.</summary>
    [ProtoContract]
    public class Scar
    {
        [ProtoMember(1)] public long Key;
        [ProtoMember(2)] public int X;
        [ProtoMember(3)] public int Z;
        [ProtoMember(4)] public float Radius;
        [ProtoMember(5)] public ScarOrigin Origin;
        /// <summary>The time of year this scar is stuck in, 0 to 1. It is calmest then and worst half a year away.</summary>
        [ProtoMember(6)] public float LockedSeason;
        [ProtoMember(7)] public int Seed;
        [ProtoMember(8)] public List<Anomaly> Anomalies = new List<Anomaly>();
        /// <summary>Height of the heart, or 0 while the middle of the scar has not been generated.</summary>
        [ProtoMember(9)] public int HeartY;
        [ProtoMember(10)] public bool Contained;

        /// <summary>The furthest the wavy rim gets from the middle.</summary>
        public float Reach => Radius * 1.25f;

        public BlockPos HeartPos => new BlockPos(X, HeartY, Z, 0);

        /// <summary>0 outside and at the rim, 1 at the heart.</summary>
        public double Depth(double x, double z)
        {
            double dx = x - X, dz = z - Z, distSq = dx * dx + dz * dz;
            if (distSq >= Reach * Reach) return 0;
            double angle = Math.Atan2(dz, dx), phase = (Seed & 0xffff) / 65536.0 * GameMath.TWOPI;
            double rim = Radius * (1 + 0.14 * Math.Sin(3 * angle + phase) + 0.07 * Math.Sin(7 * angle + phase * 5) + 0.04 * Math.Sin(13 * angle + phase * 11));
            return Math.Max(0, 1 - Math.Sqrt(distSq) / rim);
        }

        public Anomaly AnomalyAt(double x, double z)
        {
            foreach (var a in Anomalies) if (a.Contains(x, z)) return a;
            return null;
        }
    }

    /// <summary>A hollow stuck in one season, on its own in ordinary land.</summary>
    [ProtoContract]
    public class SeasonPocket
    {
        [ProtoMember(1)] public long Key;
        [ProtoMember(2)] public int X;
        [ProtoMember(3)] public int Z;
        [ProtoMember(4)] public float Radius;
        [ProtoMember(5)] public float LockedSeason;

        /// <summary>0 outside, 1 in the middle.</summary>
        public double Depth(double x, double z)
        {
            double dx = x - X, dz = z - Z;
            return Math.Max(0, 1 - Math.Sqrt(dx * dx + dz * dz) / Radius);
        }
    }

    /// <summary>What has changed about a scar since the world was made. Saved with the world.</summary>
    [ProtoContract]
    public class ScarState
    {
        [ProtoMember(1)] public int HeartY;
        [ProtoMember(2)] public bool Contained;
    }

    [ProtoContract]
    public class ScarSave
    {
        [ProtoMember(1)] public Dictionary<long, ScarState> Scars = new Dictionary<long, ScarState>();
        [ProtoMember(2)] public List<Vec3i> Anchors = new List<Vec3i>();
    }

    /// <summary>What a client is told: everything near its player.</summary>
    [ProtoContract]
    public class ScarPacket
    {
        [ProtoMember(1)] public List<Scar> Scars = new List<Scar>();
        [ProtoMember(2)] public List<SeasonPocket> Pockets = new List<SeasonPocket>();
        [ProtoMember(3)] public List<Vec3i> Anchors = new List<Vec3i>();
        [ProtoMember(4)] public ScarConfig Config;
    }
}

using System;
using System.Collections.Generic;
using Magic.Ley;
using ProtoBuf;

namespace Magic.Creatures
{
    public enum Temperament { Neutral, Hostile }
    public enum Bond { None, Bonded, Dominated }

    /// <summary>What has happened at a nexus with a guardian. Kept in the savegame; a nexus nobody touched has none.</summary>
    [ProtoContract]
    public class NexusState
    {
        [ProtoMember(1)] public long Id;
        /// <summary>How many guardians it has had before this one.</summary>
        [ProtoMember(2)] public int Generation;
        [ProtoMember(3)] public bool Slain;
        /// <summary>When its guardian fell or its last tap went, in days.</summary>
        [ProtoMember(4)] public double UnusedSince;
        /// <summary>Never forgotten, not even by the next guardian.</summary>
        [ProtoMember(5)] public int Offerings;
        [ProtoMember(6)] public Bond Bond;
        [ProtoMember(7)] public string Owner;
        /// <summary>The groups the owner was last known to be in.</summary>
        [ProtoMember(8)] public List<int> OwnerGroups = new List<int>();
        /// <summary>Health left when it was last seen, 0 to 1.</summary>
        [ProtoMember(9)] public float Health = 1;
        /// <summary>Places of the taps on this nexus. Known even while the land isn't loaded.</summary>
        [ProtoMember(10)] public HashSet<string> Taps = new HashSet<string>();

        /// <summary>Overgrown crystal cut away here, for an overloaded nexus.</summary>
        [ProtoMember(11)] public int Cleared;
        /// <summary>Refined crystals of each aspect given to mend it. Null when none were.</summary>
        [ProtoMember(12)] public int[] Mended;
        /// <summary>It was overloaded, and has been repaired.</summary>
        [ProtoMember(13)] public bool Restored;

        /// <summary>Seconds of being drawn from too hard. Not saved: a restart calms everybody.</summary>
        public double Anger;
        public bool Angry;

        /// <summary>An overloaded nexus always has a hostile guardian. Elsewhere it is a coin toss for each new one.</summary>
        public Temperament TemperOf(Nexus n) => n.Tier == NexusTier.Overloaded || new Hash(n.Id, Generation, 77).Next() < 0.5 ? Temperament.Hostile : Temperament.Neutral;

        /// <summary>Share of the nexus's energy that can be drawn before the guardian minds. 1 or more is no limit.</summary>
        public double Tolerance(Nexus n, MagicConfig config)
            => Slain || Bond != Bond.None ? double.PositiveInfinity : (n.Tier == NexusTier.Major ? config.ToleranceMajor : config.ToleranceGreat) + Offerings * config.TolerancePerOffering;

        /// <summary>A guardian comes back to a nexus that nobody has used for a while.</summary>
        public bool TryRespawn(double today, double days)
        {
            if (!Slain || Taps.Count > 0 || today - UnusedSince < days) return false;
            Slain = false;
            Generation++;
            Bond = Bond.None;
            Owner = null;
            OwnerGroups.Clear();
            Health = 1;
            Anger = 0;
            Angry = false;
            return true;
        }
    }
}

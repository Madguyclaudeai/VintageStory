using System;
using System.Collections.Generic;
using System.Linq;

namespace Magic.Ley
{
    public enum NexusTier { Minor, Major, Great, Overloaded }

    /// <summary>A place where leylines of different aspects cross.</summary>
    public class Nexus
    {
        public readonly long Id;
        public readonly double X, Z;
        public readonly NexusTier Tier;
        /// <summary>The colliding aspects, strongest first. The first two decide the landmark.</summary>
        public readonly int[] Aspects;
        /// <summary>Added strength of the lines that meet here.</summary>
        public readonly double LineStrength;

        /// <summary>It is where it is because players bent a line.</summary>
        public readonly bool Made;

        public Nexus(long id, double x, double z, NexusTier tier, IEnumerable<(int aspect, double strength)> lines, bool made = false)
        {
            Id = id; X = x; Z = z; Tier = tier; Made = made;
            var sorted = lines.OrderByDescending(l => l.strength).ThenBy(l => l.aspect).ToArray();
            Aspects = sorted.Select(l => l.aspect).ToArray();
            LineStrength = sorted.Sum(l => l.strength);
        }

        /// <summary>1 for a minor nexus, more for stronger ones: how much bigger its landmark is.</summary>
        public double Size => Tier == NexusTier.Minor ? 1 : Tier == NexusTier.Major ? 1.45 : Tier == NexusTier.Great ? 1.9 : 2.4;

        /// <summary>How far its landscape reaches.</summary>
        public double Radius => 30 * Size;

        /// <summary>0 to 1 at a place: full in the middle, nothing at twice the radius.</summary>
        public double Influence(double x, double z)
        {
            double d = Math.Sqrt((x - X) * (x - X) + (z - Z) * (z - Z)) / (2 * Radius);
            return d >= 1 ? 0 : (1 - d * d) * (1 - d * d);
        }

        public string TierCode => Tier.ToString().ToLowerInvariant();
    }
}

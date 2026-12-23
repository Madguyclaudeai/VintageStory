using System;
using System.Linq;
using Vintagestory.API.MathTools;

namespace ModularGear
{
    /// <summary>Which part of the body a hit lands on.</summary>
    public static class ArmorZones
    {
        public static readonly int Count = Enum.GetValues<EnumBodyZone>().Length;

        /// <summary>
        /// Chances in percent for a hit from ahead, in the order of the enum. Head, body and legs add up to 20, 50 and 30 like in vanilla,
        /// with the hips counted as body.
        /// </summary>
        private static readonly float[] weights = { 10, 6, 4, 14, 5, 4, 4, 3.5f, 3.5f, 4, 4, 2, 2, 4, 7, 7, 5.5f, 5.5f, 2.5f, 2.5f };

        public static EnumBodySide SideOf(EnumBodyZone zone) => SideOf(zone.ToString());
        public static EnumBodySide SideOf(EnumArmorSlot slot) => SideOf(slot.ToString());

        private static EnumBodySide SideOf(string name)
        {
            return name.EndsWith("Right") ? EnumBodySide.Right : name.EndsWith("Left") ? EnumBodySide.Left : EnumBodySide.None;
        }

        /// <summary>0 = head, 1 = body, 2 = legs: the vanilla armour slot for this zone, counted from the first one.</summary>
        public static int GroupOf(EnumBodyZone zone) => zone <= EnumBodyZone.Neck ? 0 : zone <= EnumBodyZone.Hips ? 1 : 2;

        /// <summary>Chance of each zone. The angle is where the attacker stands: 0 = ahead, positive = to the left, null = unknown.</summary>
        public static float WeightOf(EnumBodyZone zone, double? angle)
        {
            float weight = weights[(int)zone];
            if (angle == null) return weight;

            float behind = (float)(1 - Math.Cos(angle.Value)) / 2;
            switch (zone)
            {
                case EnumBodyZone.TorsoFront: return GameMath.Lerp(weight, weights[(int)EnumBodyZone.TorsoBack] - 3, behind);
                case EnumBodyZone.TorsoBack: return GameMath.Lerp(weight, weights[(int)EnumBodyZone.TorsoFront] + 3, behind);
                case EnumBodyZone.Face: return GameMath.Lerp(weight, 0, behind);
                case EnumBodyZone.Head: return GameMath.Lerp(weight, weight + weights[(int)EnumBodyZone.Face], behind);
            }

            // The near arm and leg take most of what comes from the side
            float left = (float)Math.Sin(angle.Value);
            return SideOf(zone) switch
            {
                EnumBodySide.Left => weight * (1 + 0.7f * left),
                EnumBodySide.Right => weight * (1 - 0.7f * left),
                _ => weight
            };
        }

        /// <param name="roll">0 to 1</param>
        public static EnumBodyZone Pick(double roll, double? angle)
        {
            EnumBodyZone[] zones = Enum.GetValues<EnumBodyZone>();
            double left = roll * zones.Sum(z => WeightOf(z, angle));
            foreach (EnumBodyZone zone in zones)
            {
                left -= WeightOf(zone, angle);
                if (left < 0) return zone;
            }
            return EnumBodyZone.TorsoFront;
        }

        /// <summary>"Shoulder" on the left is ShoulderLeft; "Hips" is the same on both sides.</summary>
        public static EnumBodyZone[] Resolve(string[] names, EnumBodySide side)
        {
            return names.Select(name => Enum.TryParse(name, out EnumBodyZone zone) ? zone : Enum.Parse<EnumBodyZone>(name + side)).ToArray();
        }

        /// <summary>Garments cover both sides, so an unsided name stands for the pair.</summary>
        public static bool CoversPair(string[] names, EnumBodyZone zone)
        {
            string name = zone.ToString();
            EnumBodySide side = SideOf(zone);
            string bare = side == EnumBodySide.None ? name : name.Substring(0, name.Length - side.ToString().Length);
            return names.Contains(name) || names.Contains(bare);
        }
    }
}

using System;
using System.Linq;
using Magic.Ley;
using Magic.Worldgen;
using Vintagestory.API.Config;

namespace Magic
{
    /// <summary>Puts readings of leylines into words, in the player's language.</summary>
    public static class LeyText
    {
        static readonly string[] compass = { "east", "southeast", "south", "southwest", "west", "northwest", "north", "northeast" };

        public static string Direction(string lang, double dx, double dz)
            => Lang.GetL(lang, "magic:dir-" + compass[(int)Math.Round(Math.Atan2(dz, dx) / (Math.PI / 4) + 8) % 8]);

        public static string Aspect(string lang, int aspect) => Lang.GetL(lang, "magic:aspect-" + Aspects.Codes[aspect]);

        public static string Describe(string lang, Nexus nexus, NexusTheme theme, LeyPlanner planner, bool restored = false)
            => Lang.GetL(lang, "magic:read-nexus-" + (restored ? "restored" : nexus.TierCode), Lang.GetL(lang, "magic:nexus-" + theme.Code), string.Join(", ", nexus.Aspects.Select(a => Aspect(lang, a))), Round(planner.NexusPower(nexus)));

        /// <summary>A pendulum gives a feeling for the power, not a measurement.</summary>
        public static int Round(double power) => (int)Math.Round(power / 10) * 10;
    }
}

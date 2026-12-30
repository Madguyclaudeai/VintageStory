using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SmithingExpansion
{
    /// <summary>
    /// Quality is one int on the item stack, so other mods can read or set it without referencing this one:
    /// "smithingquality" = 1 good, 2 fine, 3 masterwork. Plain work carries no attribute and stacks with vanilla items.
    /// </summary>
    public static class SmithingQuality
    {
        public const string Attribute = "smithingquality";
        public const int Max = 3;

        public static int Get(ItemStack stack) => Math.Clamp(stack?.Attributes.GetInt(Attribute) ?? 0, 0, Max);

        public static void Set(ItemStack stack, int quality)
        {
            quality = Math.Clamp(quality, 0, Max);
            if (quality == 0) stack.Attributes.RemoveAttribute(Attribute);
            else stack.Attributes.SetInt(Attribute, quality);
        }

        public static string Name(int quality) => Lang.Get("smithingexpansion:quality-" + quality);

        /// <summary>The bonus for a quality from a config array that starts at "good".</summary>
        public static float Bonus(float[] perQuality, int quality)
        {
            return quality < 1 || perQuality == null || perQuality.Length < quality ? 0 : perQuality[quality - 1];
        }

        /// <summary>Most strikes that still count as this quality, for a shape of so many voxels.</summary>
        public static int StrikeLimit(SmithingConfig config, int quality, int voxels)
        {
            int index = Max - quality;
            return index < 0 || index >= config.QualityStrikeLimits.Length ? 0 : (int)(config.QualityStrikeLimits[index] * voxels);
        }

        public static int FromStrikes(SmithingConfig config, int strikes, int voxels)
        {
            for (int quality = Max; quality > 0; quality--)
            {
                if (strikes <= StrikeLimit(config, quality, voxels)) return quality;
            }
            return 0;
        }
    }
}

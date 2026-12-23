using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Ley;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;

namespace Magic.Alchemy
{
    /// <summary>What petals do to a brew. The order is that of <see cref="PotionDesign.Palettes"/>.</summary>
    [Flags]
    public enum Trait { None = 0, Strong = 1, Lasting = 2, Plenty = 4, Shared = 8, Clear = 16 }

    /// <summary>What is in a potion: one or two aspects from ley shards, and up to two traits from glowpetals.</summary>
    public class PotionDesign
    {
        public const int MaxEffects = 2, MaxTraits = 2;
        const string EffectsKey = "effects", TraitsKey = "traits";

        /// <summary>The petals that give each trait.</summary>
        public static readonly string[] Palettes = { "amber", "aqua", "teal", "violet", "ice" };

        /// <summary>Aspect numbers in rising order, so that equal potions stack.</summary>
        public readonly int[] Effects;
        public readonly Trait Traits;

        public PotionDesign(IEnumerable<int> effects, Trait traits)
        {
            Effects = effects.Distinct().Where(e => e >= 0 && e < Aspects.Count).OrderBy(e => e).Take(MaxEffects).ToArray();
            Traits = traits;
        }

        public static Trait TraitOf(string palette)
        {
            int at = Array.IndexOf(Palettes, palette);
            return at < 0 ? Trait.None : (Trait)(1 << at);
        }

        public bool Has(Trait trait) => (Traits & trait) != 0;

        /// <summary>Two effects at once are each a bit weaker.</summary>
        public float Strength => (Effects.Length > 1 ? 0.7f : 1) * (Has(Trait.Strong) ? 1.5f : 1);

        public int Servings => Has(Trait.Plenty) ? 6 : 4;

        public double Seconds(MagicConfig config) => config.PotionMinutes * 60 * (Has(Trait.Lasting) ? 2 : 1);

        public void Write(ITreeAttribute tree)
        {
            tree[EffectsKey] = new IntArrayAttribute(Effects);
            // Plenty has done its work in the cauldron. Leaving it out lets the potions stack with others.
            tree.SetInt(TraitsKey, (int)(Traits & ~Trait.Plenty));
        }

        /// <summary>The potion in an item or saved data. An item without a brew, as in the creative inventory, is the plain potion of its aspect.</summary>
        public static PotionDesign Read(ITreeAttribute tree, string aspect = null)
            => new PotionDesign((tree?[EffectsKey] as IntArrayAttribute)?.value ?? new[] { Aspects.IndexOf(aspect) }, (Trait)(tree?.GetInt(TraitsKey) ?? 0));

        public string Name(string lang) => Effects.Length == 0 ? "?" : Effects.Length == 1
            ? Lang.GetL(lang, "magic:potion-" + Aspects.Codes[Effects[0]])
            : Lang.GetL(lang, "magic:potion-double", Lang.GetL(lang, "magic:draught-" + Aspects.Codes[Effects[0]]), Lang.GetL(lang, "magic:draught-" + Aspects.Codes[Effects[1]]));
    }
}

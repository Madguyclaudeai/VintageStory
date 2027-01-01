using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace ModularGear
{
    public enum EnumHarness { None, Half, ThreeQuarter, Full }

    /// <summary>What a hit on one zone does to the armour there and to the one wearing it.</summary>
    public class ArmorHit
    {
        public const int FirstGarmentSlot = (int)EnumCharacterDressType.ArmorHead;

        private readonly ArmorSystem system;
        private readonly IInventory worn;
        private readonly EntityAgent wearer;
        private readonly Random random;

        public ArmorHit(ArmorSystem system, IInventory worn, EntityAgent wearer, Random random)
        {
            this.system = system;
            this.worn = worn;
            this.wearer = wearer;
            this.random = random;
        }

        public ItemSlotArmor PieceOver(EnumBodyZone zone)
        {
            return worn.OfType<ItemSlotArmor>().FirstOrDefault(s => s.Piece?.ZonesIn(s.ArmorSlot).Contains(zone) == true);
        }

        /// <summary>The slot of the garment that covers a zone, or null.</summary>
        public ItemSlot GarmentUnder(EnumBodyZone zone)
        {
            for (int i = 0; i < 3; i++)
            {
                ItemSlot slot = worn[FirstGarmentSlot + i];
                if (slot?.Itemstack == null || StatsOf(slot.Itemstack.Collectible)?.IsArmorType(slot) != true) continue;

                GarmentStats garment = system.GetGarment(slot.Itemstack.Collectible);
                // Armour from other mods covers what it does in vanilla
                if (garment == null ? ArmorZones.GroupOf(zone) == i : ArmorZones.CoversPair(garment.Zones, zone)) return slot;
            }
            return null;
        }

        /// <summary>Chance that a hit misses the plate and finds the joint.</summary>
        public static float GapOf(ItemArmorPiece piece, ItemStack stack, float fit, ArmorTuning tuning)
        {
            float gap = piece.Stats.Gap * fit * (1 - 0.1f * GameMath.Clamp(stack.Attributes.GetInt("smithingquality"), 0, 3));
            if (piece.GetRemainingDurability(stack) <= 0) gap *= tuning.BatteredGap;
            return Math.Min(1, gap);
        }

        /// <param name="covered">False if no armour was in the way at all.</param>
        /// <returns>The damage that gets through.</returns>
        public float Apply(EnumBodyZone zone, float damage, DamageSource source, out bool covered)
        {
            ItemSlotArmor outer = PieceOver(zone);
            ItemSlot inner = GarmentUnder(zone);
            covered = outer != null || inner != null;

            bool inGap = outer != null && random.NextDouble() < GapOf(outer.Piece, outer.Itemstack, system.Tuning.FitOf(HarnessOf(worn)), system.Tuning);
            if (outer != null && !inGap) damage = Layer(outer, outer.Piece.GetProtectionModifiers(outer), damage, source, 1);

            if (inner != null && damage > 0)
            {
                float share = outer != null && !inGap ? system.Tuning.UnderPlateShare : 1;
                if (inner.Itemstack.Collectible.GetCollectibleInterface<ICustomArmor>() is { } layered) return LayeredSuit(inner, layered, damage, source, share);

                GarmentStats garment = system.GetGarment(inner.Itemstack.Collectible);
                IProtectionModifiers guard = StatsOf(inner.Itemstack.Collectible).GetProtectionModifiers(inner);
                if (garment?.Mail != null && (inGap || ArmorZones.CoversPair(garment.MailZones, zone)))
                {
                    guard = system.ProtectionOf(garment.Mail) ?? guard;
                }
                damage = Layer(inner, guard, damage, source, share);
            }
            return damage;
        }

        /// <summary>A suit from the game's armour stand is made of bits, and picks the one that was hit by itself.</summary>
        private float LayeredSuit(ItemSlot slot, ICustomArmor suit, float damage, DamageSource source, float share)
        {
            IProtectionModifiers guard = suit.GetProtectionModifiers(slot, out string bit);
            if (guard == null) return damage;

            float left = Share(guard, damage, source, share, out float wear);
            if (wearer != null) suit.DamageArmor(wearer.World, wearer, slot, GameMath.RoundRandom(random, wear), bit);
            return left;
        }

        /// <summary>What the game's own rules let through, if the armour counts for only a share.</summary>
        private float Share(IProtectionModifiers guard, float damage, DamageSource source, float share, out float wear)
        {
            float through = damage;
            guard.Apply(ref through, out int loss, wearer, source);
            wear = loss * share;
            return damage - (damage - through) * share;
        }

        /// <summary>The vanilla formula, with a share for the second layer and for armour that is worn out.</summary>
        private float Layer(ItemSlot slot, IProtectionModifiers modifiers, float damage, DamageSource source, float share)
        {
            if (modifiers == null) return damage;
            if (modifiers is not LegacyProtectionModifiers guard)
            {
                // Armour that is rated for each kind of attack
                int durability = slot.Itemstack.Collectible.GetRemainingDurability(slot.Itemstack);
                if (durability <= 0) share *= system.Tuning.BatteredProtection;
                float after = Share(modifiers, damage, source, share, out float loss);
                Wear(slot, durability, GameMath.RoundRandom(random, loss));
                return after;
            }

            int tier = source.DamageTier;
            float flat = guard.FlatDamageReduction;
            float percent = guard.RelativeProtection;
            for (int i = 1; i <= tier; i++)
            {
                bool above = i > guard.ProtectionTier;
                float resist = above && guard.HighDamageTierResistant ? 0.5f : 1;
                flat -= (guard.PerTierFlatDamageReductionLoss?[above ? 1 : 0] ?? 0) * resist;
                percent *= 1 - (guard.PerTierRelativeProtectionLoss?[above ? 1 : 0] ?? 0) * resist;
            }

            CollectibleObject item = slot.Itemstack.Collectible;
            int left = item.GetRemainingDurability(slot.Itemstack);
            if (left <= 0) share *= system.Tuning.BatteredProtection;

            float wear = (0.5f + damage * Math.Max(0.5f, (tier - guard.ProtectionTier) * 3)) * share;
            Wear(slot, left, GameMath.RoundRandom(random, wear));

            damage = Math.Max(0, damage - Math.Max(0, flat) * share);
            return damage * (1 - GameMath.Clamp(percent, 0, 1) * share);
        }

        private void Wear(ItemSlot slot, int left, int amount)
        {
            if (left <= 0 || amount <= 0) return;

            CollectibleObject item = slot.Itemstack.Collectible;
            if (item is not ItemArmorPiece)
            {
                // Vanilla armour takes care of itself, and stays when it is worn out
                if (wearer != null) item.DamageItem(wearer.World, wearer, slot, amount);
                return;
            }

            if (wearer != null) amount = GameMath.RoundRandom(random, amount * wearer.Stats.GetBlended("armorDurabilityLoss"));
            item.SetDurability(slot.Itemstack, Math.Max(0, left - amount));
            slot.MarkDirty();
            if (left - amount <= 0) wearer?.World.PlaySoundAt(new AssetLocation("sounds/effect/toolbreak"), wearer);
        }

        private static IWearableStatsSupplier StatsOf(CollectibleObject item) => item.GetCollectibleInterface<IWearableStatsSupplier>();

        // --- Named sets ---

        private static readonly EnumBodyZone[] half =
        {
            EnumBodyZone.Head, EnumBodyZone.TorsoFront, EnumBodyZone.TorsoBack, EnumBodyZone.ShoulderLeft, EnumBodyZone.ShoulderRight,
            EnumBodyZone.ForearmLeft, EnumBodyZone.ForearmRight, EnumBodyZone.Hips
        };
        private static readonly EnumBodyZone[] threeQuarter = half.Append(EnumBodyZone.ThighLeft).Append(EnumBodyZone.ThighRight).ToArray();
        private static readonly EnumBodyZone[] full = threeQuarter.Append(EnumBodyZone.ShinLeft).Append(EnumBodyZone.ShinRight).ToArray();

        /// <summary>Pieces that belong together fit better. Judged by what is covered, so any construction and metal counts.</summary>
        public static EnumHarness HarnessOf(IInventory worn)
        {
            HashSet<EnumBodyZone> covered = worn.OfType<ItemSlotArmor>().Where(s => s.Piece != null).SelectMany(s => s.Piece.ZonesIn(s.ArmorSlot)).ToHashSet();
            if (full.All(covered.Contains)) return EnumHarness.Full;
            if (threeQuarter.All(covered.Contains)) return EnumHarness.ThreeQuarter;
            return half.All(covered.Contains) ? EnumHarness.Half : EnumHarness.None;
        }
    }

    /// <summary>ModConfig/modulargear-armor.json. The server's copy counts.</summary>
    public class ArmorTuning
    {
        /// <summary>How much a garment adds to the piece above it. In a joint it counts in full.</summary>
        public float UnderPlateShare = 0.35f;
        /// <summary>Share of its protection that worn-out armour still gives.</summary>
        public float BatteredProtection = 0.4f;
        /// <summary>How many times wider the joints of a worn-out piece are.</summary>
        public float BatteredGap = 2f;
        /// <summary>Share of the durability one mending restores.</summary>
        public float MendShare = 0.5f;
        /// <summary>Joint chance multiplier when wearing a half, three-quarter or full harness.</summary>
        public float HalfHarnessGap = 0.85f;
        public float ThreeQuarterHarnessGap = 0.75f;
        public float FullHarnessGap = 0.65f;

        public float FitOf(EnumHarness harness) => harness switch
        {
            EnumHarness.Half => HalfHarnessGap,
            EnumHarness.ThreeQuarter => ThreeQuarterHarnessGap,
            EnumHarness.Full => FullHarnessGap,
            _ => 1
        };
    }
}

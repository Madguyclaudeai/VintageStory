using System;
using Magic.Alchemy;
using Magic.Creatures;
using Magic.Energy;
using Magic.Items;
using Magic.Ley;
using Magic.Shaping;
using Magic.Spells;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Magic
{
    /// <summary>
    /// The numbers in this mod's wiki pages (config/wiki/en/magic.txt), under the names used there. The world's settings bring them
    /// to every player, so the pages show what this server really uses. The Research mod reads them; without it nothing does.
    /// </summary>
    static class WikiNumbers
    {
        const string Tree = "wikinumbers";

        public static void Publish(ICoreAPI api, MagicConfig config, NexusThemes themes)
        {
            ITreeAttribute numbers = api.World.Config.GetOrAddTreeAttribute(Tree);
            void Set(string name, double value) => numbers.SetDouble("magic:" + name, Math.Round(value, 2));

            Set("nexus-apart", LeyPlanner.MinNexusSpacing);
            Set("growth-days", Math.Ceiling(LeyShaping.GrowthDays));
            Set("pendulum-reach", ItemPendulum.BaseRange);
            Set("conduit-loss", config.LossPerConduit * 100);
            Set("refine-shards", BlockEntityRefiner.ShardsPerCrystal);
            Set("refine-energy", config.RefineEnergy);
            Set("refine-other", config.OtherAspectCost);
            Set("ward-reach", config.WardRadius);
            Set("ward-energy", config.WardPowerPerHour);
            Set("table-reach", BlockEntitySpellTable.Radius);
            Set("table-energy", config.SpellTablePowerPerHour);
            Set("focus-spells", ItemFocus.MaxSpells);
            Set("focus-gain", config.FocusChargePerHour);
            Set("focus-saves", (1 - SpellDesign.AttunedCost) * 100);
            for (int i = 0; i < Aspects.Count; i++) Set("cost-" + Aspects.Codes[i], SpellDesign.effectCost[i]);

            Set("cauldron-litres", BlockEntityCauldron.Litres);
            Set("cauldron-shards", BlockEntityCauldron.ShardsPerEffect);
            Set("cauldron-petals", BlockEntityCauldron.PetalsPerTrait);
            Set("cauldron-hours", config.BrewHours);
            Set("cauldron-vials", new PotionDesign(Array.Empty<int>(), Trait.None).Servings);
            Set("cauldron-energy", config.CauldronPowerPerHour);
            Set("potion-minutes", config.PotionMinutes);

            Set("bend-reach", config.BendReach);
            Set("bend-crystals", LeyShaping.BendCost(LeyLine.Step));
            Set("bend-step", LeyLine.Step);
            Set("boost-crystals", LeyShaping.BoostCrystals);
            Set("boost-energy", LeyShaping.BoostStep * config.LinePowerPerHour);
            Set("repair-cut", config.OvergrowthToClear);
            Set("repair-crystals", config.CrystalsToMend);

            Set("guardian-major", config.ToleranceMajor * 100);
            Set("guardian-great", config.ToleranceGreat * 100);
            Set("guardian-offering", config.TolerancePerOffering * 100);
            Set("guardian-offerings", config.OfferingsToBond);
            Set("guardian-blessing", GuardianKeeper.BlessingSeconds / 60);
            Set("guardian-warns", GuardianKeeper.WatchAfter);
            Set("guardian-attacks", GuardianKeeper.AttackAfter);
            Set("guardian-days", config.GuardianRespawnDays);
            Set("dominate-below", GuardianKeeper.WeakBelow * 100);
            foreach (NexusTier tier in new[] { NexusTier.Major, NexusTier.Great, NexusTier.Overloaded }) Set("dominate-" + tier.ToString().ToLowerInvariant(), GuardianKeeper.PriceToDominate(tier));

            foreach (NexusTheme theme in themes.All) Set("height-" + theme.Code, theme.Height);
        }
    }
}

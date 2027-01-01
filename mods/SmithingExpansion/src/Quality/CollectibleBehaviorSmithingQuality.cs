using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace SmithingExpansion
{
    /// <summary>
    /// Sits on every smithed part that becomes a tool, and on those tools. Hands the part's quality on to
    /// the tool and gives the tool its bonus. Attached in <see cref="SmithingExpansionModSystem"/>.
    /// </summary>
    public class CollectibleBehaviorSmithingQuality : CollectibleBehavior
    {
        private SmithingConfig config = new SmithingConfig();

        public CollectibleBehaviorSmithingQuality(CollectibleObject collObj) : base(collObj) { }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            config = api.ModLoader.GetModSystem<SmithingExpansionModSystem>().Config;
        }

        /// <summary>
        /// The anvil makes its output inside one long method, and warming the new stack is the first thing it
        /// does with it. That makes this the place to put the quality on before the stack is handed out.
        /// </summary>
        public override void SetTemperature(IWorldAccessor world, ItemStack itemstack, float temperature, bool delayCooldown, ref EnumHandling handling)
        {
            if (AnvilCare.FinishedQuality is int quality)
            {
                AnvilCare.FinishedQuality = null;
                SmithingQuality.Set(itemstack, quality);
            }
        }

        public override void OnCreatedByCrafting(ItemSlot[] allInputSlots, ItemSlot outputSlot, IRecipeBase byRecipe, ref EnumHandling bhHandling)
        {
            if (outputSlot.Empty) return;
            // Only from parts: a fine hammer used in the recipe says nothing about the thing it makes. A tool that is
            // itself worked on (clay covering, repair) comes out as the same item and keeps its quality.
            int quality = allInputSlots
                .Where(s => !s.Empty && (s.Itemstack.Collectible.Durability <= 1 || s.Itemstack.Collectible == outputSlot.Itemstack.Collectible))
                .Select(s => SmithingQuality.Get(s.Itemstack))
                .DefaultIfEmpty(0).Max();
            if (quality > 0) SmithingQuality.Set(outputSlot.Itemstack, quality);
        }

        public override int GetMaxDurability(ItemStack itemstack, int durability, ref EnumHandling bhHandling)
        {
            float bonus = SmithingQuality.Bonus(config.DurabilityBonus, SmithingQuality.Get(itemstack));
            if (bonus == 0 || durability <= 1) return durability;
            bhHandling = EnumHandling.Handled;
            return (int)Math.Round(durability * (1 + bonus));
        }

        public override float GetAttackPower(ItemStack itemstack, float attackPower, ref EnumHandling bhHandling)
        {
            float bonus = PowerBonus(itemstack);
            if (bonus == 0) return attackPower;
            bhHandling = EnumHandling.Handled;
            return attackPower * (1 + bonus);
        }

        public override float GetMiningSpeed(ItemStack itemstack, BlockSelection blockSel, Block block, IPlayer forPlayer, ref EnumHandling bhHandling)
        {
            float bonus = PowerBonus(itemstack);
            if (bonus == 0) return 1;
            bhHandling = EnumHandling.Handled;
            return 1 + bonus;
        }

        private float PowerBonus(ItemStack stack)
        {
            return stack == null || collObj.Durability <= 1 ? 0 : SmithingQuality.Bonus(config.PowerBonus, SmithingQuality.Get(stack));
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            int quality = SmithingQuality.Get(inSlot.Itemstack);
            if (quality == 0) return;
            dsc.AppendLine(Lang.Get("smithingexpansion:quality-info", SmithingQuality.Name(quality),
                (int)Math.Round(100 * SmithingQuality.Bonus(config.DurabilityBonus, quality)),
                (int)Math.Round(100 * SmithingQuality.Bonus(config.PowerBonus, quality))));
        }
    }
}

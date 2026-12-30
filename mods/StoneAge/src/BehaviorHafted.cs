using System;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace StoneAge
{
    /// <summary>
    /// Stone tools bound with cord and tar last half as long again. Binding one again later repairs it by the same amount.
    /// </summary>
    public class BehaviorHafted : CollectibleBehavior
    {
        const string Attribute = "stoneageHafted";
        const float Bonus = 0.5f;

        public BehaviorHafted(CollectibleObject collObj) : base(collObj) { }

        public static bool IsHafted(ItemStack stack) => stack?.Attributes?.GetBool(Attribute) == true;

        public override int GetMaxDurability(ItemStack itemstack, int durability, ref EnumHandling bhHandling)
        {
            if (!IsHafted(itemstack)) return base.GetMaxDurability(itemstack, durability, ref bhHandling);
            bhHandling = EnumHandling.Handled;
            return (int)(durability * (1 + Bonus));
        }

        public override void OnCreatedByCrafting(ItemSlot[] allInputSlots, ItemSlot outputSlot, IRecipeBase byRecipe, ref EnumHandling bhHandling)
        {
            ItemStack tool = null;
            bool cord = false;
            foreach (ItemSlot slot in allInputSlots)
            {
                if (slot.Empty) continue;
                if (slot.Itemstack.Collectible == collObj) tool = slot.Itemstack;
                else if (slot.Itemstack.Collectible.Code.PathStartsWith("cord-") && slot.Itemstack.Collectible.Code.Domain == "stoneage") cord = true;
            }
            if (tool == null || !cord) return;

            // Worked out from the tool that went in, so the preview can be made any number of times
            int before = collObj.GetRemainingDurability(tool);
            outputSlot.Itemstack.Attributes.SetBool(Attribute, true);
            int max = collObj.GetMaxDurability(outputSlot.Itemstack);
            int added = max - (int)Math.Round(max / (1 + Bonus));
            collObj.SetDurability(outputSlot.Itemstack, Math.Min(max, before + added));
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            if (IsHafted(inSlot.Itemstack)) dsc.AppendLine(Lang.Get("stoneage:hafted"));
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>A loose tool head. Remembers how sharp it is and how much of it is left after being taken off a tool.</summary>
    public class CollectibleBehaviorModularHead : CollectibleBehavior
    {
        private ModularGearSystem system;

        public CollectibleBehaviorModularHead(CollectibleObject collObj) : base(collObj)
        {
        }

        public override void OnLoaded(ICoreAPI api)
        {
            system = api.ModLoader.GetModSystem<ModularGearSystem>();
        }

        public override void OnCreatedByCrafting(ItemSlot[] allInputSlots, ItemSlot outputSlot, IRecipeBase byRecipe, ref EnumHandling bhHandling)
        {
            if (GearRecipes.GetOp(byRecipe) != GearOp.Disassemble) return;
            ItemStack tool = FindTool(allInputSlots)?.Itemstack;
            if (tool == null) return;

            GearState state = new GearState(tool);
            state.HeadToLoose(outputSlot.Itemstack, tool.Collectible.GetBehavior<CollectibleBehaviorModularTool>().GetEdge(tool));
            if (!state.KnowsQuenching) RecoverQuenching(tool, outputSlot.Itemstack);
        }

        /// <summary>
        /// For quenched tools made before this mod: only the buffs are left, so work back to the head's own values.
        /// Without them a head could be quenched from scratch on top of a bonus it already has.
        /// </summary>
        private static void RecoverQuenching(ItemStack tool, ItemStack head)
        {
            var buffable = tool.Collectible.GetBehavior<CollectibleBehaviorBuffable>();
            List<AppliedCollectibleBuff> buffs = buffable?.GetItemBuffs(tool).Where(b => b.Code == "hardened").ToList();
            if (buffs == null || buffs.Count == 0) return;

            float power = (buffs.FirstOrDefault(b => b.StatCode == "attackpower")?.Multiplier ?? 1f) - 1f;
            float duration = (buffs.FirstOrDefault(b => b.StatCode == "maxdurability")?.Multiplier ?? 1f) - 1f;
            if (power > 0f) head.Attributes.SetFloat("powervalue", power);
            if (duration > 0f) head.Attributes.SetFloat("durationbonus", duration);

            // The first quench gives 0.1 power or 0.2 durability, later ones a little less
            int quenches = Math.Max(1, (int)Math.Ceiling(power / 0.1f) + (int)Math.Ceiling(duration / 0.2f));
            head.Attributes.SetInt("quenchIteration", quenches);
            head.Attributes.SetInt("temperIteration", quenches);
        }

        /// <summary>Leaves the handle and binding in the grid if they can be used again.</summary>
        public override bool ConsumeCraftingIngredients(ItemSlot[] slots, ItemSlot outputSlot, IRecipeBase matchingRecipe, ref EnumHandling handling)
        {
            if (GearRecipes.GetOp(matchingRecipe) != GearOp.Disassemble) return false;
            ItemSlot toolSlot = FindTool(slots);
            if (toolSlot == null) return false;

            ItemStack tool = toolSlot.Itemstack;
            var modular = tool.Collectible.GetBehavior<CollectibleBehaviorModularTool>();
            toolSlot.Itemstack = null;
            toolSlot.MarkDirty();

            foreach (string kind in modular.Setup.Parts)
            {
                ItemStack part = modular.TakeOut(tool, kind);
                ItemSlot free = part == null ? null : slots.FirstOrDefault(s => s.Empty);
                if (free == null) continue;
                free.Itemstack = part;
                free.MarkDirty();
            }

            handling = EnumHandling.PreventSubsequent;
            return true;
        }

        private static ItemSlot FindTool(ItemSlot[] slots)
        {
            return slots.FirstOrDefault(s => s.Itemstack?.Collectible.HasBehavior<CollectibleBehaviorModularTool>() == true);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            GearState state = new GearState(inSlot.Itemstack);
            if (state.HeadLife >= 1f && state.LooseEdge >= 1f) return;

            float crackedAt = system?.Tuning.CrackedAt ?? 0.25f;
            int left = (int)Math.Ceiling(100f * Math.Clamp((state.HeadLife - crackedAt) / (1f - crackedAt), 0f, 1f));
            dsc.AppendLine(Lang.Get("modulargear:info-loosehead", left, (int)Math.Ceiling(100f * state.LooseEdge)));
        }
    }

    /// <summary>Shows what an item is worth as a tool part.</summary>
    public class CollectibleBehaviorModularPart : CollectibleBehavior
    {
        private PartStats stats;

        public CollectibleBehaviorModularPart(CollectibleObject collObj) : base(collObj)
        {
        }

        public override void OnLoaded(ICoreAPI api)
        {
            stats = api.ModLoader.GetModSystem<ModularGearSystem>().GetPart(collObj.Code.ToString());
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            if (stats == null) return;

            if (stats.Is(PartKind.Whetstone))
            {
                dsc.AppendLine(Lang.Get("modulargear:part-whetstone", (int)Math.Round(stats.SharpenLoss * 100f)));
                return;
            }

            foreach (string kind in stats.Kinds) dsc.AppendLine(Lang.Get("modulargear:part-" + kind, stats.Life.ToString("0.##")));
            if (stats.Speed > 1f) dsc.AppendLine(Lang.Get("modulargear:part-speed", (int)Math.Round((stats.Speed - 1f) * 100f)));
            if (stats.Attack > 1f) dsc.AppendLine(Lang.Get("modulargear:part-attack", (int)Math.Round((stats.Attack - 1f) * 100f)));

            float wear = new GearState(inSlot.Itemstack).LooseWear;
            if (wear > 0f) dsc.AppendLine(Lang.Get("modulargear:part-worn", (int)Math.Ceiling(100f * (1f - wear))));
        }
    }
}

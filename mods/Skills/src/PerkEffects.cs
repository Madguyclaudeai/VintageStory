using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Skills
{
    /// <summary>
    /// Player stats this mod adds to the vanilla ones. Like those they are 1 when nothing changes them, so any mod can set or read them:
    /// the perks only set stats, and the patches below only read them.
    /// </summary>
    public static class SkillStats
    {
        /// <summary>Followed by a tool, e.g. toolSpeed-axe: how fast it breaks blocks.</summary>
        public const string ToolSpeed = "toolSpeed-";
        /// <summary>Followed by a tool: 1.2 means that one in five uses doesn't wear it.</summary>
        public const string ToolCare = "toolCare-";
        public const string CropYield = "cropYield";
        public const string MilkYield = "milkYield";
        public const string MealServings = "mealServings";
        public const string ClayVoxels = "clayVoxels";
        public const string CharcoalYield = "charcoalYield";
        /// <summary>1.3 means a 30% chance of getting a metal bit back from each smithed piece.</summary>
        public const string MetalRecovery = "metalRecovery";
        /// <summary>Degrees above 1 that every hammer strike gives back to the piece.</summary>
        public const string ForgeHeat = "forgeHeat";
        /// <summary>1.2 means that one in five strikes doesn't count towards Smithing Expansion's workmanship.</summary>
        public const string SureStrikes = "sureStrikes";
        public const string XpGain = "skillsXpGain";
        public const string GeneralShare = "skillsGeneralShare";

        public static float Of(IPlayer player, string stat) => player?.Entity?.Stats.GetBlended(stat) ?? 1;

        /// <summary>True with the chance that a stat has above 1.</summary>
        public static bool Lucky(IWorldAccessor world, float stat) => stat > 1 && world.Rand.NextDouble() < stat - 1;
    }

    static class PerkEffects
    {
        public static void AddServings(IWorldAccessor world, ItemStack meal, float stat)
        {
            float servings = (float)meal.Attributes.GetDecimal("quantityServings");
            int extra = GameMath.RoundRandom(world.Rand, servings * (stat - 1));
            if (extra > 0) meal.Attributes.SetFloat("quantityServings", servings + extra);
        }

        public static void RecoverMetal(BlockEntityAnvil anvil, IPlayer player, ItemStack work, Activities activities)
        {
            IWorldAccessor world = anvil.Api.World;
            if (!SkillStats.Lucky(world, activities.Stat(player.PlayerUID, SkillStats.MetalRecovery))) return;
            Item bit = world.GetItem(new AssetLocation("game:metalbit-" + work.Collectible.Variant["metal"]));
            if (bit == null) return;
            var stack = new ItemStack(bit);
            if (!player.InventoryManager.TryGiveItemstack(stack)) world.SpawnItemEntity(stack, anvil.Pos.ToVec3d().Add(0.5, 1, 0.5));
        }
    }

    [HarmonyPatch(typeof(CollectibleObject))]
    static class ToolPatches
    {
        [HarmonyPostfix, HarmonyPatch(nameof(CollectibleObject.GetMiningSpeed))]
        static void AfterSpeed(CollectibleObject __instance, IItemStack itemstack, Block block, IPlayer forPlayer, ref float __result)
        {
            EnumTool? tool = __instance.GetTool(new DummySlot(itemstack as ItemStack));
            // Only for what the tool is made for
            if (tool == null || __result <= 1) return;
            __result *= SkillStats.Of(forPlayer, SkillStats.ToolSpeed + Name(tool.Value));
        }

        [HarmonyPrefix, HarmonyPatch(nameof(CollectibleObject.DamageItem))]
        static void BeforeWear(CollectibleObject __instance, IWorldAccessor world, Entity byEntity, ItemSlot itemSlot, ref int amount)
        {
            // The server decides; it sends the slot back afterwards, which corrects the client
            if (amount <= 0 || byEntity is not EntityPlayer player || world.Side != EnumAppSide.Server) return;
            EnumTool? tool = __instance.GetTool(itemSlot);
            if (tool != null && SkillStats.Lucky(world, player.Stats.GetBlended(SkillStats.ToolCare + Name(tool.Value)))) amount = 0;
        }

        static readonly string[] Names = Array.ConvertAll(Enum.GetNames<EnumTool>(), name => name.ToLowerInvariant());
        static string Name(EnumTool tool) => (int)tool >= 0 && (int)tool < Names.Length ? Names[(int)tool] : tool.ToString().ToLowerInvariant();
    }

    [HarmonyPatch(typeof(BlockCrop), nameof(BlockCrop.GetDrops))]
    static class CropYieldPatch
    {
        static void Prefix(BlockCrop __instance, IWorldAccessor world, BlockPos pos, IPlayer byPlayer, ref float dropQuantityMultiplier)
        {
            if (byPlayer == null || __instance.CropProps == null || __instance.CurrentStage() < __instance.CropProps.GrowthStages) return;
            if (world.BlockAccessor.GetBlockEntity(pos.DownCopy()) is BlockEntityFarmland) dropQuantityMultiplier *= SkillStats.Of(byPlayer, SkillStats.CropYield);
        }
    }

    [HarmonyPatch(typeof(EntityBehaviorMilkable), nameof(EntityBehaviorMilkable.MilkingComplete))]
    static class MilkPatch
    {
        static readonly AccessTools.FieldRef<EntityBehaviorMilkable, float> Yield = AccessTools.FieldRefAccess<EntityBehaviorMilkable, float>("yieldLitres");

        static void Prefix(EntityBehaviorMilkable __instance, EntityAgent byEntity, out float __state)
        {
            __state = Yield(__instance);
            Yield(__instance) = __state * byEntity.Stats.GetBlended(SkillStats.MilkYield);
        }

        static void Finalizer(EntityBehaviorMilkable __instance, float __state) => Yield(__instance) = __state;

        static void Postfix(EntityBehaviorMilkable __instance, ItemSlot slot, EntityAgent byEntity)
        {
            if (byEntity is EntityPlayer player && slot.Itemstack?.Collectible is BlockLiquidContainerBase) Activities.On(player.Api)?.Did(player.PlayerUID, "milk", __instance.entity.Code.ToString());
        }
    }

    [HarmonyPatch(typeof(BlockEntityClayForm), nameof(BlockEntityClayForm.PutClay))]
    static class ClayPatch
    {
        static void Prefix(BlockEntityClayForm __instance, out int __state) => __state = __instance.AvailableVoxels;

        static void Postfix(BlockEntityClayForm __instance, ItemSlot slot, int __state)
        {
            int added = __instance.AvailableVoxels - __state;
            if (added > 0 && slot.Inventory is InventoryBasePlayer inventory) __instance.AvailableVoxels += (int)Math.Round(added * (SkillStats.Of(inventory.Player, SkillStats.ClayVoxels) - 1));
        }
    }

    [HarmonyPatch(typeof(BlockEntityAnvil), "OnUseOver", typeof(IPlayer), typeof(Vec3i), typeof(BlockSelection))]
    static class StrikePatch
    {
        /// <summary>Smithing Expansion counts strikes on the work item under this name.</summary>
        const string StrikesAttribute = "smithingstrikes";
        const float HottestForWork = 1200;

        /// <summary>First, so that the count is read before Smithing Expansion adds this strike.</summary>
        [HarmonyPriority(Priority.First)]
        static void Prefix(BlockEntityAnvil __instance, out (ItemStack work, int strikes) __state) =>
            __state = __instance.Api.Side == EnumAppSide.Server && __instance.WorkItemStack != null && __instance.CanWorkCurrent
                ? (__instance.WorkItemStack, __instance.WorkItemStack.Attributes.GetInt(StrikesAttribute))
                : default;

        static void Postfix(BlockEntityAnvil __instance, IPlayer byPlayer, (ItemStack work, int strikes) __state)
        {
            ItemStack work = __state.work;
            if (work == null || work != __instance.WorkItemStack) return;
            IWorldAccessor world = __instance.Api.World;

            if (work.Attributes.GetInt(StrikesAttribute) > __state.strikes && SkillStats.Lucky(world, SkillStats.Of(byPlayer, SkillStats.SureStrikes)))
            {
                work.Attributes.SetInt(StrikesAttribute, __state.strikes);
            }

            float degrees = SkillStats.Of(byPlayer, SkillStats.ForgeHeat) - 1;
            float temperature = work.Collectible.GetTemperature(world, work);
            if (degrees > 0 && temperature < HottestForWork) work.Collectible.SetTemperature(world, work, temperature + degrees, false);
        }
    }
}

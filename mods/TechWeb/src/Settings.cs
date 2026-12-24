using System;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace TechWeb
{
    /// <summary>
    /// What a ley shard set into a tool does. Always a bonus. The effects patch the base methods, so they reach the tools
    /// of every mod that calls them.
    /// </summary>
    public static class ToolSetting
    {
        public const string Attribute = "techwebSetting";

        public const float FireDamage = 1.15f, AirSpeed = 1.15f, EarthSpared = 0.25f, LifeMends = 0.15f;
        static readonly byte[] Glow = { 8, 2, 14 };

        public static string On(IItemStack stack) => stack?.Attributes?.GetString(Attribute);

        public static bool CanHold(ItemStack stack) =>
            stack?.Collectible.Tool != null && stack.Collectible.GetMaxDurability(stack) > 1 && stack.Collectible is not ItemWindingKey;

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetAttackPower))]
        static class FirePatch
        {
            static void Postfix(ItemStack itemStack, ref float __result)
            {
                if (On(itemStack) == "fire") __result *= FireDamage;
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetMiningSpeed))]
        static class AirPatch
        {
            static void Postfix(IItemStack itemstack, ref float __result)
            {
                if (On(itemstack) == "air") __result *= AirSpeed;
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.DamageItem))]
        static class WearPatch
        {
            static void Prefix(IWorldAccessor world, ItemSlot itemSlot, ref int amount)
            {
                ItemStack stack = itemSlot?.Itemstack;
                string setting = On(stack);
                // The server decides; it corrects the client's guess right after
                if (setting == null || amount <= 0 || world.Side != EnumAppSide.Server) return;

                if (setting == "earth" && world.Rand.NextDouble() < EarthSpared) amount = 0;
                else if (setting == "life" && world.Rand.NextDouble() < LifeMends)
                {
                    // Mended here, since not every mod's tools take negative wear
                    amount = 0;
                    int left = stack.Collectible.GetRemainingDurability(stack);
                    if (left < stack.Collectible.GetMaxDurability(stack)) stack.Collectible.SetDurability(stack, left + 1);
                }
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetLightHsv))]
        static class LightPatch
        {
            static void Postfix(ItemStack stack, ref byte[] __result)
            {
                if (On(stack) == "light" && (__result == null || __result[2] < Glow[2])) __result = Glow;
            }
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetHeldItemInfo))]
        static class InfoPatch
        {
            static void Postfix(ItemSlot inSlot, StringBuilder dsc)
            {
                string setting = On(inSlot?.Itemstack);
                if (setting != null) dsc.AppendLine(Lang.Get("techweb:setting-on-tool", Lang.Get("techweb:setting-effect-" + setting)));
            }
        }
    }

    /// <summary>A mounted ley shard. Used, it goes into the tool in the hotbar slot to its left.</summary>
    public class ItemSetting : Item
    {
        const float UseSeconds = 1.5f;

        string Aspect => Variant["aspect"];

        public ItemSlot FindTarget(IPlayer player)
        {
            int left = player.InventoryManager.ActiveHotbarSlotNumber - 1;
            if (left < 0) return null;
            ItemSlot slot = player.InventoryManager.GetHotbarInventory()[left];
            return ToolSetting.CanHold(slot.Itemstack) && ToolSetting.On(slot.Itemstack) != Aspect ? slot : null;
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (byEntity is not EntityPlayer { Player: IPlayer player }) return;
            handling = EnumHandHandling.PreventDefault;
            if (FindTarget(player) != null) return;
            handling = EnumHandHandling.PreventDefaultAction;
            if (firstEvent) (api as ICoreClientAPI)?.TriggerIngameError(this, "setting-notool", Lang.Get("techweb:setting-notool"));
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) => secondsUsed < UseSeconds;

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < UseSeconds - 0.1f || api.Side != EnumAppSide.Server || byEntity is not EntityPlayer { Player: IPlayer player }) return;
            ItemSlot target = FindTarget(player);
            if (target == null) return;
            TechWebSystem.Of(api).Server.Sources.Observe(player, FactSources.SubjectOf(this), "used");
            SetInto(slot, target);
            api.World.PlaySoundAt(new AssetLocation("game:sounds/tool/reinforce"), byEntity, null, true, 16);
        }

        public void SetInto(ItemSlot setting, ItemSlot target)
        {
            target.Itemstack.Attributes.SetString(ToolSetting.Attribute, Aspect);
            target.MarkDirty();
            setting.TakeOut(1);
            setting.MarkDirty();
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(Lang.Get("techweb:setting-effect-" + Aspect));
            dsc.AppendLine(Lang.Get("techweb:setting-info"));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot) =>
            new[] { new WorldInteraction { ActionLangCode = "techweb:help-setting", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}

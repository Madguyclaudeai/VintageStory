using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace TechWeb
{
    /// <summary>Tells how steady time is here, where the closest rift lies and when the next storm comes.</summary>
    public class ItemChronometer : Item
    {
        const double RiftRange = 150;

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            handling = EnumHandHandling.PreventDefault;
            if (!firstEvent || byEntity is not EntityPlayer { Player: IServerPlayer player }) return;

            foreach (string line in Read(byEntity.Pos.XYZ, player.LanguageCode)) player.SendMessage(GlobalConstants.GeneralChatGroup, line, EnumChatType.Notification);
            TechWebSystem.Of(api).Server.Sources.Observe(player, FactSources.SubjectOf(this), "used");
        }

        public IEnumerable<string> Read(Vec3d pos, string language)
        {
            var stability = api.ModLoader.GetModSystem<SystemTemporalStability>();
            yield return Lang.GetL(language, "techweb:chrono-stability", (int)Math.Round(stability.GetTemporalStability(pos) * 100));

            Rift rift = api.ModLoader.GetModSystem<ModSystemRifts>().ServerRifts.Where(rift => rift.Position.DistanceTo(pos) <= RiftRange).MinBy(rift => rift.Position.DistanceTo(pos));
            yield return rift == null
                ? Lang.GetL(language, "techweb:chrono-norift", (int)RiftRange)
                : Lang.GetL(language, "techweb:chrono-rift", (int)rift.Position.DistanceTo(pos), Lang.GetL(language, "techweb:dir-" + Direction(rift.Position.X - pos.X, rift.Position.Z - pos.Z)));

            if (api.World.Config.GetString("temporalStorms") == "off") yield break;
            TemporalStormRunTimeData storm = stability.StormData;
            double days = storm.nextStormTotalDays - api.World.Calendar.TotalDays;
            yield return storm.nowStormActive ? Lang.GetL(language, "techweb:chrono-storm-now") : Lang.GetL(language, "techweb:chrono-storm", Math.Max(0, Math.Round(days, 1)));
        }

        /// <summary>Compass point of an offset; north is -z.</summary>
        public static string Direction(double dx, double dz)
        {
            string[] points = { "n", "ne", "e", "se", "s", "sw", "w", "nw" };
            return points[GameMath.Mod((int)Math.Round(Math.Atan2(dx, -dz) / (Math.PI / 4)), 8)];
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot) =>
            new[] { new WorldInteraction { ActionLangCode = "techweb:help-chronometer", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
    }

    /// <summary>Winds back the wear of the most worn tool in the hotbar. Run down, it takes a new temporal gear.</summary>
    public class ItemWindingKey : Item
    {
        const float UseSeconds = 2;

        /// <summary>Share of its full durability a tool gets back.</summary>
        float Restores => Attributes["restores"].AsFloat(0.5f);

        public ItemSlot FindTarget(IPlayer player)
        {
            ItemSlot worst = null;
            float worstLeft = 0.99f;
            foreach (ItemSlot slot in player.InventoryManager.GetHotbarInventory())
            {
                ItemStack stack = slot.Itemstack;
                if (stack == null || stack.Collectible is ItemWindingKey || stack.Collectible.GetTool(slot) == null) continue;
                int max = stack.Collectible.GetMaxDurability(stack);
                if (max <= 1) continue;
                float left = (float)stack.Collectible.GetRemainingDurability(stack) / max;
                if (left >= worstLeft) continue;
                worst = slot;
                worstLeft = left;
            }
            return worst;
        }

        public bool IsRunDown(ItemStack stack) => GetRemainingDurability(stack) <= 0;

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            if (byEntity is not EntityPlayer { Player: IPlayer player }) return;
            handling = EnumHandHandling.PreventDefault;
            string problem = IsRunDown(slot.Itemstack) ? "windingkey-rundown" : FindTarget(player) == null ? "windingkey-notool" : null;
            if (problem == null)
            {
                if (api.Side == EnumAppSide.Client) api.World.PlaySoundAt(new AssetLocation("game:sounds/effect/gears"), byEntity, player, true, 16, 0.6f);
                return;
            }
            handling = EnumHandHandling.PreventDefaultAction;
            if (firstEvent) (api as ICoreClientAPI)?.TriggerIngameError(this, problem, Lang.Get("techweb:" + problem));
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) =>
            !IsRunDown(slot.Itemstack) && secondsUsed < UseSeconds;

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            if (secondsUsed < UseSeconds - 0.1f || api.Side != EnumAppSide.Server || byEntity is not EntityPlayer { Player: IPlayer player }) return;
            ItemSlot target = FindTarget(player);
            if (target != null && !IsRunDown(slot.Itemstack)) Wind(slot, target);
        }

        public void Wind(ItemSlot key, ItemSlot target)
        {
            ItemStack tool = target.Itemstack;
            int max = tool.Collectible.GetMaxDurability(tool);
            tool.Collectible.SetDurability(tool, Math.Min(max, tool.Collectible.GetRemainingDurability(tool) + (int)Math.Ceiling(max * Restores)));
            target.MarkDirty();

            SetDurability(key.Itemstack, GetRemainingDurability(key.Itemstack) - 1);
            key.MarkDirty();
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(IsRunDown(inSlot.Itemstack) ? Lang.Get("techweb:windingkey-rundown") : Lang.Get("techweb:windingkey-info", (int)(Restores * 100)));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot) =>
            new[] { new WorldInteraction { ActionLangCode = "techweb:help-windingkey", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}

using System.Linq;
using System.Text;
using Magic.Ley;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace Magic.Alchemy
{
    /// <summary>A vial with a potion in it. Hold the right mouse button to drink.</summary>
    public class ItemPotion : Item
    {
        const float DrinkSeconds = 1.2f;

        public static PotionDesign Of(ItemStack stack) => PotionDesign.Read(stack.Attributes, stack.Collectible.Variant["aspect"]);

        public static ItemStack Make(IWorldAccessor world, PotionDesign potion, int amount)
        {
            var stack = new ItemStack(world.GetItem(new AssetLocation("magic:potion-" + Aspects.Codes[potion.Effects[0]])), amount);
            potion.Write(stack.Attributes);
            return stack;
        }

        public override string GetHeldItemName(ItemStack itemStack) => Of(itemStack).Name(Lang.CurrentLocale);

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling != EnumHandHandling.NotHandled || !firstEvent) return;
            handling = EnumHandHandling.PreventDefault;
            byEntity.AnimManager?.StartAnimation("eat");
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel) => secondsUsed < DrinkSeconds;

        public override bool OnHeldInteractCancel(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, EnumItemUseCancelReason cancelReason)
        {
            byEntity.AnimManager?.StopAnimation("eat");
            return true;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            byEntity.AnimManager?.StopAnimation("eat");
            if (secondsUsed < DrinkSeconds - 0.1f || api.Side != EnumAppSide.Server || slot.Empty) return;
            var potion = Of(slot.Itemstack);
            var player = (byEntity as EntityPlayer)?.Player;
            api.ModLoader.GetModSystem<PotionKeeper>().Drink(byEntity, potion);
            foreach (int effect in potion.Effects) api.ModLoader.GetModSystem<MagicModSystem>().Learn(player, "potion:" + Aspects.Codes[effect], "drunk", 2);
            if (player?.WorldData.CurrentGameMode == EnumGameMode.Creative) return;
            slot.TakeOut(1);
            slot.MarkDirty();
            var vial = new ItemStack(api.World.GetItem(new AssetLocation("magic:vial")));
            if (player?.InventoryManager.TryGiveItemstack(vial, true) != true) api.World.SpawnItemEntity(vial, byEntity.Pos.XYZ);
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            var potion = Of(inSlot.Itemstack);
            foreach (int effect in potion.Effects) dsc.AppendLine(Lang.Get("magic:drink-" + Aspects.Codes[effect]));
            foreach (var trait in new[] { Trait.Strong, Trait.Lasting, Trait.Shared, Trait.Clear }.Where(potion.Has)) dsc.AppendLine(Lang.Get("magic:trait-" + trait.ToString().ToLowerInvariant()));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot)
            => new[] { new WorldInteraction { ActionLangCode = "magic:heldhelp-drink", MouseButton = EnumMouseButton.Right } }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}

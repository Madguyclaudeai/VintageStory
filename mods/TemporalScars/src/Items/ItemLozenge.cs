using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace TemporalScars
{
    /// <summary>Eaten to steady yourself: some stability back at once, and scars take none for a while.</summary>
    public class ItemLozenge : Item
    {
        private const float SecondsToEat = 1f;

        private double Hours => Attributes["steadyHours"].AsDouble(2);
        private double Restores => Attributes["restoresStability"].AsDouble(0.25);

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling == EnumHandHandling.PreventDefault || byEntity is not EntityPlayer) return;
            byEntity.AnimManager?.StartAnimation("eat");
            handling = EnumHandHandling.PreventDefault;
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            return byEntity.World.Side == EnumAppSide.Server || secondsUsed < SecondsToEat;
        }

        public override void OnHeldInteractStop(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel)
        {
            byEntity.AnimManager?.StopAnimation("eat");
            if (secondsUsed < SecondsToEat - 0.05f || byEntity.World.Side != EnumAppSide.Server || byEntity is not EntityPlayer player) return;
            ScarSystem.Server?.Steady(player, Hours, Restores);
            slot.TakeOut(1);
            slot.MarkDirty();
        }

        public override bool OnHeldInteractCancel(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, EnumItemUseCancelReason cancelReason)
        {
            byEntity.AnimManager?.StopAnimation("eat");
            return true;
        }

        public override void GetHeldItemInfo(ItemSlot inSlot, StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            dsc.AppendLine(Lang.Get("temporalscars:lozenge-info", (int)(Restores * 100), Hours));
        }
    }
}

using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Irrigation
{
    /// <summary>On shovels: sneak + right-click soil or farmland to dig an irrigation ditch.</summary>
    public class BehaviorDigDitch : CollectibleBehavior
    {
        const float DigSeconds = 0.8f;
        const string Done = "irrigationDug";

        public BehaviorDigDitch(CollectibleObject collObj) : base(collObj) { }

        static bool Wants(EntityAgent byEntity, BlockSelection sel) =>
            sel != null && byEntity.Controls.ShiftKey && !byEntity.Controls.CtrlKey && DitchFor(byEntity.World, sel.Position) != null;

        /// <summary>The ditch this block would become, or null if it can't be dug (not soil, or covered).</summary>
        public static Block DitchFor(IWorldAccessor world, BlockPos pos)
        {
            Block block = world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
            if (block.Code == null || block.Code.Domain != "game") return null;
            string fertility = block.Variant["fertility"];
            if (fertility == null) return null;
            // Worked farmland gives back poor soil when a ditch is dug up again (vanilla farmland gives back nothing).
            if (block is BlockFarmland) fertility = fertility == "verylow" ? "verylow" : "low";
            else if (!block.Code.PathStartsWith("soil-")) return null;
            Block above = world.BlockAccessor.GetBlock(pos.UpCopy());
            if (above.Id != 0 && (above.Replaceable < 6000 || above.IsLiquid())) return null;
            return world.GetBlock(new AssetLocation("irrigation", "ditch-" + fertility + "-dry-none"));
        }

        public static bool Dig(IWorldAccessor world, BlockPos pos)
        {
            Block ditch = DitchFor(world, pos);
            if (ditch == null) return false;
            BlockPos up = pos.UpCopy();
            if (world.BlockAccessor.GetBlock(up).Id != 0) world.BlockAccessor.SetBlock(0, up);
            world.BlockAccessor.SetBlock(ditch.Id, pos);
            world.BlockAccessor.TriggerNeighbourBlockUpdate(pos);
            return true;
        }

        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handHandling, ref EnumHandling handling)
        {
            if (!Wants(byEntity, blockSel)) return;
            byEntity.Attributes.SetBool(Done, false);
            handHandling = EnumHandHandling.PreventDefault;
            handling = EnumHandling.PreventSubsequent;
        }

        public override bool OnHeldInteractStep(float secondsUsed, ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, ref EnumHandling handling)
        {
            bool done = byEntity.Attributes.GetBool(Done);
            if (!done && !Wants(byEntity, blockSel)) return false;
            handling = EnumHandling.PreventSubsequent;
            IWorldAccessor world = byEntity.World;
            IPlayer player = (byEntity as EntityPlayer)?.Player;
            if (world.Side == EnumAppSide.Client)
            {
                if (secondsUsed < DigSeconds) world.SpawnCubeParticles(blockSel.Position, blockSel.Position.ToVec3d().Add(0.5, 1.02, 0.5), 0.4f, 2, 0.5f, player);
            }
            else if (secondsUsed >= DigSeconds && !done)
            {
                byEntity.Attributes.SetBool(Done, true);
                if (player != null && !world.Claims.TryAccess(player, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return false;
                if (Dig(world, blockSel.Position))
                {
                    world.PlaySoundAt(new AssetLocation("game:sounds/block/dirt"), blockSel.Position, 0.5);
                    slot.Itemstack?.Collectible.DamageItem(world, byEntity, slot);
                }
            }
            return secondsUsed < DigSeconds + 0.2f;
        }

        public override string GetHeldTpUseAnimation(ItemSlot activeHotbarSlot, Entity forEntity, ref EnumHandling bhHandling)
        {
            if (!(forEntity is EntityAgent agent) || !agent.Controls.ShiftKey || agent.Controls.CtrlKey) return null;
            bhHandling = EnumHandling.PreventDefault;
            return "shoveldig";
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot, ref EnumHandling handling) => new[]
        {
            new WorldInteraction { ActionLangCode = "irrigation:blockhelp-dig-ditch", HotKeyCode = "shift", MouseButton = EnumMouseButton.Right }
        };
    }
}

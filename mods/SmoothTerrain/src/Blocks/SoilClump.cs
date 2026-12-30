using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace SmoothTerrain.Blocks
{
    /// <summary>An eighth of a soil block. Right click adds one layer.</summary>
    public class SoilClump : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling);
            if (handling != EnumHandHandling.NotHandled || blockSel == null || !(byEntity is EntityPlayer entityPlayer)) return;
            var world = byEntity.World;
            var player = entityPlayer.Player;
            var next = Next(world, blockSel, out var pos);
            if (next == null) return;
            handling = EnumHandHandling.PreventDefaultAction;
            if (!world.Claims.TryAccess(player, pos, EnumBlockAccessFlags.BuildOrBreak))
            {
                slot.MarkDirty();
                return;
            }
            if (world.Side != EnumAppSide.Server) return;
            world.BlockAccessor.SetBlock(next.Id, pos);
            world.PlaySoundAt(next.Sounds.Place, pos, -0.5, player);
            if (player.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(1);
                slot.MarkDirty();
            }
        }

        /// <summary>The block a clump makes where the player points, or null if it can't go there.</summary>
        public Block Next(IWorldAccessor world, BlockSelection sel, out BlockPos pos)
        {
            pos = sel.Position.Copy();
            var next = Raise(world, pos);
            if (next != null) return next;
            if (LayerTable.Rides(world.BlockAccessor.GetBlock(pos).Id)) pos.Down();
            else pos.Add(sel.Face);
            next = Raise(world, pos);
            if (next != null) return next;

            if (sel.Face != BlockFacing.UP && world.BlockAccessor.GetBlock(pos).Id != 0) return null;
            var here = world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
            if (here.Id != 0 || world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) return null;
            var ground = world.BlockAccessor.GetBlock(pos.DownCopy(), BlockLayersAccess.Solid);
            if (!ground.SideSolid[BlockFacing.indexUP] || LayerTable.Height(ground.Id) > 0) return null;
            return world.GetBlock(new AssetLocation(Code.Domain, "soillayer-1-" + Variant["fertility"] + "-none"));
        }

        private Block Raise(IWorldAccessor world, BlockPos pos)
        {
            var block = world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid);
            int layer = LayerTable.Height(block.Id);
            if (layer == 0) return null;
            string fertility = block is ForestFloorLayer ? "low" : (block as SoilLayer)?.Variant["fertility"];
            if (fertility != Variant["fertility"]) return null;
            return layer == 7
                ? world.GetBlock(new AssetLocation("game", "soil-" + fertility + "-none"))
                : world.GetBlock(new AssetLocation(Code.Domain, "soillayer-" + (layer + 1) + "-" + fertility + "-none"));
        }

        public override WorldInteraction[] GetHeldInteractionHelp(ItemSlot inSlot) => new[]
        {
            new WorldInteraction { ActionLangCode = "smoothterrain:heldhelp-addlayer", MouseButton = EnumMouseButton.Right }
        }.Append(base.GetHeldInteractionHelp(inSlot));
    }
}

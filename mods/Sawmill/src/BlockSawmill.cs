using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent.Mechanics;

namespace Sawmill
{
    /// <summary>
    /// Variant "side" is the way timber leaves the mill. Axles join on the two sides across from that.
    /// </summary>
    public class BlockSawmill : BlockMPBase
    {
        public BlockFacing OutputFace => BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock)
        {
            return face.IsHorizontal && face.Axis != OutputFace.Axis;
        }

        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            // Timber comes out towards the player, unless an axle next to the mill asks for a quarter turn.
            // SuggestedHVOrientation says which way the player looks, so the front is the other way.
            BlockFacing output = SuggestedHVOrientation(byPlayer, blockSel)[0].Opposite;
            BlockFacing axle = FindAxle(world, blockSel.Position);
            if (axle != null && axle.Axis == output.Axis)
            {
                // Of the two sides that are left, the one nearest the player.
                Vec3d player = byPlayer.Entity.Pos.XYZ;
                output = axle.Axis == EnumAxis.X
                    ? (player.Z < blockSel.Position.Z + 0.5 ? BlockFacing.NORTH : BlockFacing.SOUTH)
                    : (player.X < blockSel.Position.X + 0.5 ? BlockFacing.WEST : BlockFacing.EAST);
            }

            Block oriented = world.GetBlock(CodeWithVariant("side", output.Code));
            if (oriented == null || !oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;

            if (axle != null) (oriented as BlockMPBase)?.tryConnect(world, byPlayer, blockSel.Position, axle);
            return true;
        }

        private BlockFacing FindAxle(IWorldAccessor world, BlockPos pos)
        {
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                BlockPos npos = pos.AddCopy(face);
                if (world.BlockAccessor.GetBlock(npos) is IMechanicalPowerBlock block
                    && block.HasMechPowerConnectorAt(world, npos, face.Opposite, this)) return face;
            }
            return null;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            return new ItemStack(world.GetBlock(CodeWithVariant("side", "north")));
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel != null && !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;

            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntitySawmill be)
            {
                return be.OnPlayerRightClick(byPlayer, blockSel);
            }
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = "blockhelp-quern-addremoveitems", MouseButton = EnumMouseButton.Right }
            }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }
}

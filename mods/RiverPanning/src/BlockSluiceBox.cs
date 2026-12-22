using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RiverPanning
{
    /// <summary>A wooden trough that stands in moving water. "side" is the end the gravel leaves by.</summary>
    public class BlockSluiceBox : Block
    {
        /// <summary>Water runs through it, so it never pushes the river aside.</summary>
        public override bool DisplacesLiquids(IBlockAccessor blockAccess, BlockPos pos) => false;

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            // Line up with the current if there is one, else with the player.
            Vec3f push = Current.PushAt(world.BlockAccessor, blockSel.Position);
            BlockFacing side = Current.Strength(push) > 0
                ? BlockFacing.FromVector(push)
                : SuggestedHVOrientation(byPlayer, blockSel)[0];
            Block oriented = world.GetBlock(CodeWithVariant("side", side.Code));
            return oriented != null && oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            return new ItemStack(world.GetBlock(CodeWithVariant("side", "north")));
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntitySluiceBox be) return be.OnPlayerInteract(byPlayer);
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = "riverpanning:blockhelp-sluice-add", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "riverpanning:blockhelp-sluice-take", MouseButton = EnumMouseButton.Right, RequireFreeHand = true }
            }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }
}

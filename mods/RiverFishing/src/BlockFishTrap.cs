using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RiverFishing
{
    /// <summary>A block that stands in the water without holding it up.</summary>
    public abstract class BlockInRiver : Block
    {
        public override bool DisplacesLiquids(IBlockAccessor blockAccess, BlockPos pos) => false;

        /// <summary>The way the water runs, or the way the player looks where it stands still.</summary>
        protected BlockFacing Downstream(IWorldAccessor world, IPlayer player, BlockSelection blockSel)
        {
            Vec3f push = RiverSpot.PushAt(world.BlockAccessor, blockSel.Position);
            return RiverSpot.Strength(push) > 0 ? BlockFacing.FromVector(push) : SuggestedHVOrientation(player, blockSel)[0];
        }

        protected bool Place(string variant, string value, IWorldAccessor world, IPlayer player, ItemStack stack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, player, blockSel, ref failureCode)) return false;
            Block oriented = world.GetBlock(CodeWithVariant(variant, value));
            return oriented != null && oriented.DoPlaceBlock(world, player, blockSel, stack);
        }
    }

    /// <summary>Wicker basket trap. "side" is the way its closed end points, downstream.</summary>
    public class BlockFishTrap : BlockInRiver
    {
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            return Place("side", Downstream(world, byPlayer, blockSel).Code, world, byPlayer, itemstack, blockSel, ref failureCode);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => new ItemStack(world.GetBlock(CodeWithVariant("side", "north")));

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityFishTrap trap && !trap.Empty)
            {
                trap.GiveTo(byPlayer);
                return true;
            }
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = "riverfishing:blockhelp-trap-empty", MouseButton = EnumMouseButton.Right }
            }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }

    /// <summary>A panel of stakes and wattle across the current that leads fish into a trap.</summary>
    public class BlockWeir : BlockInRiver
    {
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            bool alongZ = Downstream(world, byPlayer, blockSel).Axis == EnumAxis.Z;
            return Place("across", alongZ ? "we" : "ns", world, byPlayer, itemstack, blockSel, ref failureCode);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => new ItemStack(world.GetBlock(CodeWithVariant("across", "we")));
    }
}

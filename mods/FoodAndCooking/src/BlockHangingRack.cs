using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace FoodAndCooking
{
    public class BlockHangingRack : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;

            return world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityHangingRack rack && rack.OnInteract(byPlayer)
                || base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = "foodandcooking:blockhelp-rack-hang", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "foodandcooking:blockhelp-rack-take", MouseButton = EnumMouseButton.Right, RequireFreeHand = true }
            }.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }
}

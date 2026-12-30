using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    /// <summary>Hearth of the blast furnace, and the finery forge. Variant "side" is the front, where the metal comes out.</summary>
    public class BlockFurnace : Block, IIgnitable
    {
        private static BlockEntityFurnace Furnace(IWorldAccessor world, BlockPos pos) => world.BlockAccessor.GetBlockEntity(pos) as BlockEntityFurnace;

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            BlockFacing front = SuggestedHVOrientation(byPlayer, blockSel)[0];
            return world.GetBlock(CodeWithVariant("side", front.Code))?.DoPlaceBlock(world, byPlayer, blockSel, itemstack) == true;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            return new ItemStack(world.GetBlock(CodeWithVariants(new[] { "state", "side" }, new[] { "cold", "north" })));
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel == null || !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            return Furnace(world, blockSel.Position)?.OnInteract(byPlayer) == true || base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public EnumIgniteState OnTryIgniteBlock(EntityAgent byEntity, BlockPos pos, float secondsIgniting)
        {
            if (Furnace(byEntity.World, pos)?.CanIgnite != true) return EnumIgniteState.NotIgnitablePreventDefault;
            return secondsIgniting > 3 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
        }

        public void OnTryIgniteBlockOver(EntityAgent byEntity, BlockPos pos, float secondsIgniting, ref EnumHandling handling)
        {
            handling = EnumHandling.PreventDefault;
            Furnace(byEntity.World, pos)?.Ignite();
        }

        public EnumIgniteState OnTryIgniteStack(EntityAgent byEntity, BlockPos pos, ItemSlot slot, float secondsIgniting) => EnumIgniteState.NotIgnitable;

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            var help = new[]
            {
                new WorldInteraction { ActionLangCode = "smithingexpansion:help-put", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "smithingexpansion:help-putall", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" },
                new WorldInteraction { ActionLangCode = "smithingexpansion:help-take", MouseButton = EnumMouseButton.Right, RequireFreeHand = true },
                new WorldInteraction { ActionLangCode = "smithingexpansion:help-takecharge", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift", RequireFreeHand = true }
            };
            return help.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }
}

using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace StoneAge
{
    public class BlockDryingRack : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityDryingRack rack && rack.OnInteract(byPlayer, blockSel)) return true;
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            WorldInteraction[] help = base.GetPlacedBlockInteractionHelp(world, selection, forPlayer);
            if (world.BlockAccessor.GetBlockEntity(selection.Position) is not BlockEntityDryingRack rack) return help;
            int slot = rack.SlotAt(selection);
            if (slot < 0) return help;
            var hint = rack.Inventory[slot].Empty
                ? new WorldInteraction { ActionLangCode = "stoneage:blockhelp-rack-hang", MouseButton = EnumMouseButton.Right, Itemstacks = Hangable(world) }
                : new WorldInteraction { ActionLangCode = "stoneage:blockhelp-rack-take", MouseButton = EnumMouseButton.Right };
            return new[] { hint }.Append(help);
        }

        ItemStack[] Hangable(IWorldAccessor world) => ObjectCacheUtil.GetOrCreate(api, "stoneage-hangable", () =>
        {
            RackRecipes recipes = api.ModLoader.GetModSystem<StoneAgeMod>().RackRecipes;
            return world.Collectibles
                .Where(c => c.Code != null && (recipes.Find(RackMode.Dry, c) != null || recipes.Find(RackMode.Smoke, c) != null))
                .Select(c => new ItemStack(c)).ToArray();
        });
    }
}

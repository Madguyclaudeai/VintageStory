using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace CraftingBench
{
    /// <summary>
    /// Two wide and two high. The lower half is the work surface, the upper half a tool wall of two racks with four spots each.
    /// This block is the lower left corner; the other three cells are the game's multiblock fillers and forward to it.
    /// </summary>
    public class BlockCraftingBench : Block, IMultiBlockColSelBoxes, IMultiBlockInteract
    {
        public const int SpotsPerCell = 4;

        Cuboidf[] spotBoxes, wallBoxes;
        WorldInteraction[] openHelp, wallHelp;

        public BlockFacing Facing => BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;
        /// <summary>From the lower left corner to the right half, for someone standing in front.</summary>
        public Vec3i ToTheRight => Facing.GetCW().Normali;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);

            // As on the tool rack: upper left, upper right, lower left, lower right
            int angle = Facing == BlockFacing.EAST ? 270 : Facing == BlockFacing.SOUTH ? 180 : Facing == BlockFacing.WEST ? 90 : 0;
            var middle = new Vec3d(0.5, 0.5, 0.5);
            spotBoxes = Enumerable.Range(0, SpotsPerCell).Select(spot =>
            {
                float x = spot % 2 * 0.5f, y = spot < 2 ? 0.5f : 0;
                return new Cuboidf(x, y, 0, x + 0.5f, y + 0.5f, 0.1875f).RotatedCopy(0, angle, 0, middle);
            }).ToArray();
            wallBoxes = [new Cuboidf(0, 0, 0, 1, 1, 0.125f).RotatedCopy(0, angle, 0, middle)];

            if (api is not ICoreClientAPI capi) return;
            openHelp = [new WorldInteraction { ActionLangCode = "craftingbench:blockhelp-open", MouseButton = EnumMouseButton.Right }];
            wallHelp = ObjectCacheUtil.GetOrCreate(api, "craftingbenchWallHelp", () =>
            {
                var tools = new List<ItemStack>();
                foreach (CollectibleObject collectible in api.World.Collectibles)
                {
                    if (collectible.Tool == null && collectible.Attributes?["rackable"].AsBool() != true) continue;
                    tools.AddRange(collectible.GetHandBookStacks(capi) ?? []);
                }
                return new[]
                {
                    new WorldInteraction { ActionLangCode = "blockhelp-toolrack-place", MouseButton = EnumMouseButton.Right, Itemstacks = tools.ToArray() },
                    new WorldInteraction { ActionLangCode = "blockhelp-toolrack-take", MouseButton = EnumMouseButton.Right }
                };
            });
        }

        /// <summary>Which hanging spot was pointed at, or -1 for the work surface. The offset leads from the clicked cell back to the corner.</summary>
        public int SpotAt(Vec3i offset, Vec3d hit)
        {
            if (offset == null || offset.Y == 0) return -1;
            double x = Facing.Index switch
            {
                BlockFacing.indexEAST => hit.Z,
                BlockFacing.indexSOUTH => 1 - hit.X,
                BlockFacing.indexWEST => 1 - hit.Z,
                _ => hit.X
            };
            bool rightCell = offset.X != 0 || offset.Z != 0;
            return (rightCell ? SpotsPerCell : 0) + (hit.Y < 0.5 ? 2 : 0) + (x > 0.5 ? 1 : 0);
        }

        /// <summary>For the block info text, which only gets the corner's position.</summary>
        public int SpotAt(BlockPos corner, BlockSelection selection)
            => selection?.Position == null || selection.HitPosition == null ? -1
                : SpotAt(new Vec3i(corner.X - selection.Position.X, corner.Y - selection.Position.Y, corner.Z - selection.Position.Z), selection.HitPosition);

        bool Interact(IWorldAccessor world, IPlayer byPlayer, BlockPos corner, BlockSelection blockSel, Vec3i offset)
        {
            if (!world.Claims.TryAccess(byPlayer, corner, EnumBlockAccessFlags.Use)) return false;
            if (world.Api.ModLoader.GetModSystem<ModSystemBlockReinforcement>()?.IsLockedForInteract(corner, byPlayer) == true)
            {
                (world.Api as ICoreClientAPI)?.TriggerIngameError(this, "locked", Vintagestory.API.Config.Lang.Get("ingameerror-locked"));
                return false;
            }
            if (world.BlockAccessor.GetBlockEntity(corner) is not BlockEntityCraftingBench bench) return false;
            int spot = SpotAt(offset, blockSel.HitPosition);
            return spot < 0 ? bench.OnPlayerRightClick(byPlayer, blockSel) : bench.UseSpot(byPlayer, spot);
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel) => Interact(world, byPlayer, blockSel.Position, blockSel, null);
        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) => openHelp.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));

        // ---- The other three cells ----

        public bool MBOnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) => Interact(world, byPlayer, blockSel.Position.AddCopy(offset), blockSel, offset);
        public bool MBOnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) => false;
        public void MBOnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, Vec3i offset) { }
        public bool MBOnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason, Vec3i offset) => true;
        public bool MBDoPartialSelection(IWorldAccessor world, BlockPos pos, Vec3i offset) => offset.Y != 0;
        public ItemStack MBOnPickBlock(IWorldAccessor world, BlockPos pos, Vec3i offset) => OnPickBlock(world, pos.AddCopy(offset));
        public BlockSounds MBGetSounds(IBlockAccessor blockAccessor, BlockSelection blockSel, ItemStack stack, Vec3i offset) => Sounds;
        public WorldInteraction[] MBGetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection blockSel, IPlayer forPlayer, Vec3i offset) => offset.Y != 0 ? wallHelp : openHelp;

        public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos, Vec3i offset) => offset.Y != 0 ? wallBoxes : CollisionBoxes;
        public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos, Vec3i offset) => offset.Y != 0 ? spotBoxes : SelectionBoxes;
    }
}

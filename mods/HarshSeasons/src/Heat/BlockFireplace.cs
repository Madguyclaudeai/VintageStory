using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>Open at the front, closed to the sides and back, with its smoke going out of the top.</summary>
    public class BlockFireplace : Block, IIgnitable, ISmokeEmitter
    {
        private WorldInteraction[] interactions;

        public bool Lit => Variant["state"] == "lit";

        /// <summary>The side variant is the way the player looked while placing it, so the opening faces back at them.</summary>
        public BlockFacing Front => (BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH).Opposite;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            if (api.Side != EnumAppSide.Client) return;

            interactions = ObjectCacheUtil.GetOrCreate(api, "harshseasons-fireplaceInteractions", () => new[]
            {
                new WorldInteraction { ActionLangCode = "harshseasons:blockhelp-fireplace-addfuel", MouseButton = EnumMouseButton.Right },
                new WorldInteraction { ActionLangCode = "harshseasons:blockhelp-fireplace-addall", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" },
                new WorldInteraction
                {
                    ActionLangCode = "blockhelp-firepit-ignite",
                    MouseButton = EnumMouseButton.Right,
                    Itemstacks = BlockBehaviorCanIgnite.CanIgniteStacks(api, true).ToArray(),
                    GetMatchingStacks = (wi, bs, es) =>
                    {
                        var be = api.World.BlockAccessor.GetBlockEntity(bs.Position) as BlockEntityFireplace;
                        return be != null && be.CanIgnite ? wi.Itemstacks : null;
                    }
                }
            });
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return interactions.Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }

        /// <summary>All six sides close the room, including the open front and top.</summary>
        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type)
        {
            return type == EnumRetentionType.Sound ? 10 : -1;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            var be = world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityFireplace;
            if (be == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);

            Block held = byPlayer.InventoryManager.ActiveHotbarSlot?.Itemstack?.Block;
            if (held != null && held.HasBehavior<BlockBehaviorCanIgnite>() && be.CanIgnite) return false;
            return be.OnInteract(byPlayer) || base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public EnumIgniteState OnTryIgniteBlock(EntityAgent byEntity, BlockPos pos, float secondsIgniting)
        {
            var be = api.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityFireplace;
            if (be == null || !be.CanIgnite) return EnumIgniteState.NotIgnitablePreventDefault;
            return secondsIgniting > 3 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
        }

        public void OnTryIgniteBlockOver(EntityAgent byEntity, BlockPos pos, float secondsIgniting, ref EnumHandling handling)
        {
            handling = EnumHandling.PreventDefault;
            (api.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityFireplace)?.Ignite();
        }

        /// <summary>A burning fireplace lights torches.</summary>
        public EnumIgniteState OnTryIgniteStack(EntityAgent byEntity, BlockPos pos, ItemSlot slot, float secondsIgniting)
        {
            if (!Lit) return EnumIgniteState.NotIgnitable;
            return secondsIgniting > 2 ? EnumIgniteState.IgniteNow : EnumIgniteState.Ignitable;
        }

        public bool EmitsSmoke(BlockPos pos) => Lit;
    }
}

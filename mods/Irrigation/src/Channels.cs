using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Irrigation
{
    /// <summary>
    /// A channel that carries water: ditch, aqueduct or gate. The water is a block state ("dry"/"wet"), not liquid blocks, so
    /// channels never spill, never make new water sources, and cost nothing while nothing changes.
    /// <see cref="ChannelNetwork"/> works out which channels are wet and which sides are open.
    /// </summary>
    public class BlockChannel : Block
    {
        public static readonly BlockFacing[] Sides = { BlockFacing.NORTH, BlockFacing.EAST, BlockFacing.SOUTH, BlockFacing.WEST };

        Block[] states;

        public bool Wet => Variant["water"] == "wet";

        /// <summary>Can water enter or leave through this side?</summary>
        public virtual bool Joins(BlockFacing side) => true;

        /// <summary>Does water run on from here? (false: a closed gate)</summary>
        public virtual bool Passes => true;

        /// <summary>Does it water farmland around it?</summary>
        public bool WatersFarmland { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            WatersFarmland = Attributes?["watersFarmland"].AsBool() ?? false;
        }

        public static string ConnCode(int mask)
        {
            if (mask == 0) return "none";
            var sb = new StringBuilder(4);
            for (int i = 0; i < 4; i++) if ((mask >> i & 1) != 0) sb.Append("nesw"[i]);
            return sb.ToString();
        }

        /// <summary>This channel with the given water state and open sides (bit 0 north, 1 east, 2 south, 3 west).</summary>
        public virtual Block InState(bool wet, int mask)
        {
            states ??= new Block[32];
            int i = mask + (wet ? 16 : 0);
            return states[i] ??= api.World.GetBlock(CodeWithVariants(new[] { "water", "conn" }, new[] { wet ? "wet" : "dry", ConnCode(mask) })) ?? this;
        }

        static ChannelNetwork Net(IWorldAccessor world) =>
            world.Side == EnumAppSide.Server ? world.Api.ModLoader.GetModSystem<ChannelNetwork>() : null;

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);
            Net(world)?.Changed(blockPos);
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            base.OnBlockRemoved(world, pos);
            Net(world)?.Changed(pos);
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            Net(world)?.Changed(pos);
        }

        // Water can change without telling its neighbours (thawing ice, other mods), so channels re-check themselves now and then.
        public override bool ShouldReceiveServerGameTicks(IWorldAccessor world, BlockPos pos, System.Random offThreadRandom, out object extra)
        {
            extra = null;
            return true;
        }

        public override void OnServerGameTick(IWorldAccessor world, BlockPos pos, object extra = null) => Net(world)?.Recheck(pos);

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer) =>
            Lang.Get(Wet ? "irrigation:channel-wet" : "irrigation:channel-dry") + "\n" + base.GetPlacedBlockInfo(world, pos, forPlayer);
    }

    /// <summary>Earth ditch. Keeps heat in cellars and soil behaviour like the soil it was dug from.</summary>
    public class BlockDitch : BlockChannel
    {
        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type) => facing == BlockFacing.UP ? 0 : 3;
    }

    public class BlockDitchGate : BlockChannel
    {
        public bool IsOpen => Variant["state"] == "open";
        public override bool Passes => IsOpen;
        public override bool Joins(BlockFacing side) => Variant["side"].Contains(side.Code[0]);

        public override Block InState(bool wet, int mask) =>
            wet == Wet ? this : api.World.GetBlock(CodeWithVariant("water", wet && IsOpen ? "wet" : "dry")) ?? this;

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            Block block = world.GetBlock(CodeWithVariants(new[] { "side", "state", "water" }, new[] { SideFor(world, byPlayer, blockSel.Position), "open", "dry" }));
            return block.DoPlaceBlock(world, byPlayer, blockSel, itemstack);
        }

        /// <summary>In line with the channels beside it, else the way the player looks.</summary>
        static string SideFor(IWorldAccessor world, IPlayer player, BlockPos pos)
        {
            int ns = 0, ew = 0;
            foreach (BlockFacing f in BlockFacing.HORIZONTALS)
            {
                if (world.BlockAccessor.GetBlock(pos.AddCopy(f), BlockLayersAccess.Solid) is BlockChannel c && c.Joins(f.Opposite))
                {
                    if (f.Axis == EnumAxis.Z) ns++; else ew++;
                }
            }
            if (ns != ew) return ns > ew ? "ns" : "ew";
            Vec3f view = player.Entity.Pos.GetViewVector();
            return System.Math.Abs(view.X) > System.Math.Abs(view.Z) ? "ew" : "ns";
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            Toggle(world, blockSel.Position);
            world.PlaySoundAt(new AssetLocation("game:sounds/block/planks"), blockSel.Position, 0, byPlayer);
            return true;
        }

        public void Toggle(IWorldAccessor world, BlockPos pos)
        {
            if (world.Side != EnumAppSide.Server) return;
            Block next = world.GetBlock(CodeWithVariants(new[] { "state", "water" }, new[] { IsOpen ? "closed" : "open", "dry" }));
            world.BlockAccessor.ExchangeBlock(next.Id, pos);
            world.Api.ModLoader.GetModSystem<ChannelNetwork>().Changed(pos);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer) => new[]
        {
            new WorldInteraction { ActionLangCode = IsOpen ? "irrigation:blockhelp-gate-close" : "irrigation:blockhelp-gate-open", MouseButton = EnumMouseButton.Right }
        };
    }
}

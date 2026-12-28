using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmoothTerrain.Blocks
{
    /// <summary>
    /// Soil 1 to 7 eighths high. The code is soillayer-{layer}-{fertility}-{grasscoverage}: grass growth and the hoe
    /// read the last two parts, so grass spreads on layers and a tilled layer becomes farmland.
    /// </summary>
    public class SoilLayer : BlockSoil, ILayerBlock
    {
        public int Layer { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Layer = LayerTable.LayerOf(this);
        }

        public Block FullBlock(IWorldAccessor world) =>
            world.GetBlock(new AssetLocation("game", "soil-" + Variant["fertility"] + "-" + Variant["grasscoverage"]));

        public Block WithLayer(IWorldAccessor world, int layer) =>
            layer >= 8 ? world.GetBlock(new AssetLocation("game", "soil-" + Variant["fertility"] + "-none"))
                : world.GetBlock(new AssetLocation(Code.Domain, "soillayer-" + layer + "-" + Variant["fertility"] + "-none"));

        public override bool ShouldMergeFace(int side, Block neighbour, int index3d) => LayerRules.MergeFace(Layer, side, neighbour);
        public override bool IsReplacableBy(Block block) => LayerRules.ReplacableBy(Layer, block);

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            if (LayerRules.NeighbourChanged(world, pos, neibpos, this, () => base.OnBlockBroken(world, pos, null))) return;
            base.OnNeighbourBlockChange(world, pos, neibpos);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f) =>
            LayerDigging.Clumps(world, Variant["fertility"], Layer);

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            if (!LayerDigging.DigOne(world, pos, byPlayer, this, Variant["fertility"], Layer > 1 ? WithLayer(world, Layer - 1) : null))
                base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }
    }

    /// <summary>Forest floor 1 to 7 eighths high: forestfloorlayer-{layer}-{grass}.</summary>
    public class ForestFloorLayer : BlockForestFloor, ILayerBlock
    {
        private const string SoilFertility = "low";
        public int Layer { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Layer = LayerTable.LayerOf(this);
        }

        public Block FullBlock(IWorldAccessor world) => world.GetBlock(new AssetLocation("game", "forestfloor-" + Variant["grass"]));

        private static Block Soil(IWorldAccessor world, int layer) =>
            world.GetBlock(new AssetLocation("smoothterrain", "soillayer-" + layer + "-" + SoilFertility + "-none"));

        public override bool ShouldMergeFace(int side, Block neighbour, int index3d) => LayerRules.MergeFace(Layer, side, neighbour);
        public override bool IsReplacableBy(Block block) => LayerRules.ReplacableBy(Layer, block);

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            if (LayerRules.NeighbourChanged(world, pos, neibpos, this, () => base.OnBlockBroken(world, pos, null))) return;
            base.OnNeighbourBlockChange(world, pos, neibpos);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f) =>
            LayerDigging.Clumps(world, SoilFertility, Layer);

        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            if (!LayerDigging.DigOne(world, pos, byPlayer, this, SoilFertility, Layer > 1 ? Soil(world, Layer - 1) : null))
                base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }
    }

    public static class LayerDigging
    {
        public static ItemStack[] Clumps(IWorldAccessor world, string fertility, int count)
        {
            var item = world.GetItem(new AssetLocation("smoothterrain", "soilclump-" + fertility));
            return item == null || count < 1 ? Array.Empty<ItemStack>() : new[] { new ItemStack(item, count) };
        }

        /// <summary>A player digs one layer at a time. Returns false when the block should break as a whole.</summary>
        public static bool DigOne(IWorldAccessor world, BlockPos pos, IPlayer player, Block block, string fertility, Block next)
        {
            if (next == null || player == null || player.WorldData.CurrentGameMode == EnumGameMode.Creative) return false;
            if (world.Side == EnumAppSide.Server)
            {
                foreach (var stack in Clumps(world, fertility, 1)) world.SpawnItemEntity(stack, pos);
                world.PlaySoundAt(block.Sounds.GetBreakSound(player), pos, -0.5, player);
            }
            block.SpawnBlockBrokenParticles(pos, player);
            world.BlockAccessor.SetBlock(next.Id, pos);
            return true;
        }
    }
}

using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace SmoothTerrain.Blocks
{
    /// <summary>The game's own sand and gravel layers, with the rules layers need once they are part of the land.</summary>
    public class LooseLayer : BlockVariheight, ILayerBlock
    {
        public int Layer { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Layer = LayerTable.LayerOf(this);
            // Snow, grass and stones may lie on top, and falling blocks don't pass through.
            SideSolid[BlockFacing.indexUP] = true;
            Replaceable = 2000;
            // The game gives every height the digging time of a full block.
            if (Layer > 0) Resistance *= Layer / 8f;
        }

        public Block FullBlock(IWorldAccessor world) => world.GetBlock(new AssetLocation("game", FirstCodePart() + "-" + Variant["rock"]));

        public override bool ShouldMergeFace(int side, Block neighbour, int index3d) => LayerRules.MergeFace(Layer, side, neighbour);
        public override bool IsReplacableBy(Block block) => LayerRules.ReplacableBy(Layer, block);

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            // Without ground below, the falling behavior takes over.
            if (neibpos.Y > pos.Y && LayerRules.NeighbourChanged(world, pos, neibpos, this, null)) return;
            base.OnNeighbourBlockChange(world, pos, neibpos);
        }

        /// <summary>The game drops nothing here. A layer gives a full block as often as it holds the material for one.</summary>
        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1f)
        {
            if (world.Rand.NextDouble() * 8 >= Layer * dropQuantityMultiplier) return Array.Empty<ItemStack>();
            var full = FullBlock(world);
            return full == null ? Array.Empty<ItemStack>() : new[] { new ItemStack(full) };
        }
    }
}

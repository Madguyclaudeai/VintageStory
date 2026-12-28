using System;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace SmoothTerrain.Blocks
{
    /// <summary>A block that fills its cell to a height of 1 to 7 eighths.</summary>
    public interface ILayerBlock
    {
        int Layer { get; }
        /// <summary>The full block this layer grows into.</summary>
        Block FullBlock(IWorldAccessor world);
    }

    /// <summary>
    /// What every block id means to this mod, for the places that are asked thousands of times a second.
    /// The client and the server number their blocks alike, so in single player they can share it.
    /// </summary>
    public static class LayerTable
    {
        private static byte[] heights = Array.Empty<byte>();
        private static bool[] rides = Array.Empty<bool>();

        /// <summary>Layers in this block, 0 if it isn't a layer block.</summary>
        public static int Height(int blockId)
        {
            var h = heights;
            return (uint)blockId < (uint)h.Length ? h[blockId] : 0;
        }

        /// <summary>Whether this block sinks down to rest on a layer below it: grass, flowers, loose stones, snow.</summary>
        public static bool Rides(int blockId)
        {
            var r = rides;
            return (uint)blockId < (uint)r.Length && r[blockId];
        }

        public static void Build(ICoreAPI api)
        {
            var blocks = api.World.Blocks;
            var h = new byte[blocks.Count];
            var r = new bool[blocks.Count];
            for (int i = 0; i < blocks.Count; i++)
            {
                var block = blocks[i];
                if (block?.Code == null) continue;
                if (block is ILayerBlock) h[i] = (byte)LayerOf(block);
                else r[i] = CanRide(block);
            }
            heights = h;
            rides = r;
        }

        public static int LayerOf(Block block) =>
            block.Variant != null && int.TryParse(block.Variant["layer"], out int n) && n >= 1 && n <= 7 ? n : 0;

        private static bool CanRide(Block block)
        {
            if (block.EntityClass != null || block.IsLiquid()) return false;
            if (block is BlockSnowLayer || block is BlockLooseRock) return true;
            if (block is BlockPlant) return block.Variant?["side"] == null;
            string first = block.FirstCodePart();
            return first == "looseflints" || first == "looseores" || first == "loosestick" || first == "seashell";
        }
    }
}

using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Worldgen
{
    /// <summary>What block ids mean to the smoothing, looked up once.</summary>
    public class LandBlocks
    {
        /// <summary>Full natural or built blocks that count as ground.</summary>
        public readonly bool[] Ground;
        /// <summary>For ground that can carry layers: the ids for 1 to 7 layers, at index 1 to 7.</summary>
        public readonly int[][] Layers;
        /// <summary>What the full block turns into under a layer, such as soil without grass.</summary>
        public readonly int[] Under;
        /// <summary>What a meteorite leaves: its iron, and the rock of the crater.</summary>
        public readonly bool[] Crater;
        /// <summary>For layers and for pieces: what to put back when the smoothing is undone. -1 for all other blocks.</summary>
        public readonly int[] Restore;
        /// <summary>Half rock blocks. Versions 0.1.0 to 0.4.0 put them on cliffs. They aren't placed any more, only taken away.</summary>
        public readonly bool[] IsPiece;
        /// <summary>For pieces: the whole rock they are cut from.</summary>
        public readonly int[] Rock;

        public LandBlocks(IWorldAccessor world)
        {
            int count = world.Blocks.Count;
            Ground = new bool[count];
            Layers = new int[count][];
            Under = new int[count];
            Restore = new int[count];
            IsPiece = new bool[count];
            Rock = new int[count];
            Crater = new bool[count];

            foreach (var block in world.Blocks)
            {
                if (!(block is RockPiece) || block.Code == null) continue;
                IsPiece[block.Id] = true;
                Rock[block.Id] = Id(world, "game:rock-" + block.Variant["rock"], 0);
            }

            for (int id = 0; id < count; id++)
            {
                var block = world.Blocks[id];
                Under[id] = id;
                Restore[id] = -1;
                if (block?.Code == null || id == 0) continue;
                Ground[id] = IsGround(block);
                if (block.Code.Domain != "game") continue;
                string first = block.FirstCodePart(), rock = block.Variant?["rock"];
                Crater[id] = first == "meteorite" || first == "rock" && rock == "suevite";
                switch (first)
                {
                    case "soil":
                        string fertility = block.Variant["fertility"], grass = block.Variant["grasscoverage"];
                        Layers[id] = Find(world, n => "smoothterrain:soillayer-" + n + "-" + fertility + "-" + grass);
                        Under[id] = Id(world, "game:soil-" + fertility + "-none", id);
                        break;
                    case "forestfloor":
                        Layers[id] = Find(world, n => "smoothterrain:forestfloorlayer-" + n + "-" + block.Variant["grass"]);
                        Under[id] = Id(world, "game:soil-low-none", id);
                        break;
                    case "sand":
                    case "gravel":
                        if (rock != null && block.Variant["layer"] == null)
                            Layers[id] = Find(world, n => "game:" + first + "-" + rock + (first == "gravel" ? "-land-" : "-") + n);
                        break;
                }
            }
            for (int id = 0; id < count; id++)
            {
                if (Layers[id] != null)
                    for (int n = 1; n < 8; n++) Restore[Layers[id][n]] = id;
                if (IsPiece[id]) Restore[id] = 0;
            }
        }

        private static bool IsGround(Block block)
        {
            switch (block.BlockMaterial)
            {
                case EnumBlockMaterial.Air:
                case EnumBlockMaterial.Plant:
                case EnumBlockMaterial.Leaves:
                case EnumBlockMaterial.Wood:
                case EnumBlockMaterial.Water:
                case EnumBlockMaterial.Lava:
                case EnumBlockMaterial.Fire:
                    return false;
            }
            return !(block is ILayerBlock) && !(block is RockPiece) && block.SideSolid[BlockFacing.indexUP]
                && block.SideSolid[BlockFacing.indexNORTH] && block.SideSolid[BlockFacing.indexEAST];
        }

        private static int Id(IWorldAccessor world, string code, int fallback) => world.GetBlock(new AssetLocation(code))?.Id ?? fallback;

        private static int[] Find(IWorldAccessor world, System.Func<int, string> code)
        {
            var ids = new int[8];
            for (int n = 1; n < 8; n++)
                if ((ids[n] = Id(world, code(n), 0)) == 0) return null;
            return ids;
        }
    }
}

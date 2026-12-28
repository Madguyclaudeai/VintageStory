using System.Collections.Generic;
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
        /// <summary>For rock: the piece for each set of corners, 0 where there is none.</summary>
        public readonly int[][] Pieces;
        /// <summary>For layers and for pieces: what to put back when the smoothing is undone. -1 for all other blocks.</summary>
        public readonly int[] Restore;
        public readonly bool[] IsPiece;
        /// <summary>For pieces: their corners, and all pieces of the same rock.</summary>
        public readonly int[] Corners;
        public readonly int[][] PieceSet;
        /// <summary>Natural rock, with or without ore in it.</summary>
        public readonly bool[] IsRock;
        /// <summary>For pieces: the whole rock they are cut from.</summary>
        public readonly int[] Rock;
        /// <summary>Blocks that stay up on a piece: rock, soil and the like, but nothing that falls.</summary>
        public readonly bool[] Carried;

        public LandBlocks(IWorldAccessor world)
        {
            int count = world.Blocks.Count;
            Ground = new bool[count];
            Layers = new int[count][];
            Under = new int[count];
            Pieces = new int[count][];
            Restore = new int[count];
            IsPiece = new bool[count];
            Corners = new int[count];
            PieceSet = new int[count][];
            Rock = new int[count];
            Carried = new bool[count];
            IsRock = new bool[count];

            var pieces = new Dictionary<string, int[]>();
            foreach (var block in world.Blocks)
            {
                if (!(block is RockPiece) || block.Code == null) continue;
                IsPiece[block.Id] = true;
                string rock = block.Variant["rock"];
                if (!pieces.TryGetValue(rock, out var set)) pieces[rock] = set = new int[16];
                set[RockPiece.CornersOf(block)] = block.Id;
                Corners[block.Id] = RockPiece.CornersOf(block);
                PieceSet[block.Id] = set;
                Rock[block.Id] = Id(world, "game:rock-" + rock, 0);
            }

            for (int id = 0; id < count; id++)
            {
                var block = world.Blocks[id];
                Under[id] = id;
                Restore[id] = -1;
                if (block?.Code == null || id == 0) continue;
                Ground[id] = IsGround(block);
                IsRock[id] = Ground[id] && (block.BlockMaterial == EnumBlockMaterial.Stone || block.BlockMaterial == EnumBlockMaterial.Ore);
                Carried[id] = IsPiece[id] || (Ground[id] || block is ILayerBlock)
                    && block.BlockMaterial != EnumBlockMaterial.Sand && block.BlockMaterial != EnumBlockMaterial.Gravel;
                if (block.Code.Domain != "game") continue;
                string first = block.FirstCodePart(), rock = block.Variant?["rock"];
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
                    case "rock":
                        if (rock != null) pieces.TryGetValue(rock, out Pieces[id]);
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

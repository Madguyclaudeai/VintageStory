using System;
using RuinsOverhaul.Building;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>Reads and writes single blocks while land is being made. Can reach one chunk beyond the one being made.</summary>
    public class Stamper
    {
        readonly IWorldGenBlockAccessor ba;
        readonly IWorldAccessor world;
        readonly BlockPos pos = new BlockPos(Dimensions.NormalWorld);
        readonly int height, clutterId;

        public Stamper(IWorldGenBlockAccessor ba, IWorldAccessor world)
        {
            this.ba = ba; this.world = world;
            height = ba.MapSizeY;
            clutterId = world.GetBlock(new AssetLocation("clutter"))?.Id ?? 0;
        }

        public Block Find(string code) => world.GetBlock(new AssetLocation(code));

        /// <summary>Height of the topmost ground block.</summary>
        public int Ground(int x, int z) => ba.GetTerrainMapheightAt(pos.Set(x, 0, z));
        public Block Get(int x, int y, int z) => ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Solid);
        public bool Wet(int x, int y, int z) => ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Fluid).Id != 0;
        /// <summary>Water on or in the ground here.</summary>
        public bool Flooded(int x, int z) { int y = Ground(x, z); return Wet(x, y, z) || Wet(x, y + 1, z); }

        /// <summary>The ground, or the water level where the ground is below it.</summary>
        public int AboveWater(int x, int z) { int y = Ground(x, z); while (y < height - 2 && Wet(x, y + 1, z)) y++; return y; }

        public void Set(int x, int y, int z, int id, bool keepFluid = false)
        {
            if (y < 1 || y >= height) return;
            pos.Set(x, y, z);
            if (ba.GetBlock(pos, BlockLayersAccess.Solid).EntityClass != null) ba.RemoveBlockEntity(pos);
            ba.SetBlock(id, pos, BlockLayersAccess.Solid);
            if (!keepFluid) ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
        }

        public void Air(int x, int y, int z) => Set(x, y, z, 0);

        public void Water(int x, int y, int z, int id)
        {
            Air(x, y, z);
            ba.SetBlock(id, pos.Set(x, y, z), BlockLayersAccess.Fluid);
        }

        /// <param name="turn">Quarter turns counter-clockwise of the building the piece belongs to.</param>
        public void Put(int x, int y, int z, Piece piece, int turn = 0)
        {
            if (piece == null || y < 1 || y >= height) return;
            var block = piece.Blocks[turn];
            Set(x, y, z, block.Id);
            if (block.EntityClass == null) return;
            // Block entities aren't made by themselves this early; they start up when the chunk is first loaded.
            ba.SpawnBlockEntity(block.EntityClass, pos.Set(x, y, z));
            if (piece.Clutter == null) return;
            var be = ba.GetBlockEntity(pos);
            if (be == null) return;
            var tree = new TreeAttribute();
            tree.SetString("type", piece.Clutter);
            tree.SetFloat("meshAngle", (piece.Angle + turn) % 4 * GameMath.PIHALF);
            tree.SetInt("posx", x); tree.SetInt("posy", y); tree.SetInt("posz", z);
            be.FromTreeAttributes(tree, world);
        }

        /// <summary>Ground as the land made it, as opposed to something built or a hole.</summary>
        public static bool Natural(Block b) => b.BlockMaterial == EnumBlockMaterial.Stone && (b.Code.Path.StartsWith("rock-", StringComparison.Ordinal) || b.Code.Path.StartsWith("regolith", StringComparison.Ordinal))
            || b.BlockMaterial == EnumBlockMaterial.Soil || b.BlockMaterial == EnumBlockMaterial.Gravel || b.BlockMaterial == EnumBlockMaterial.Sand || b.BlockMaterial == EnumBlockMaterial.Ore;
    }
}

using Vintagestory.API.Common;

namespace SmoothTerrain.Worldgen
{
    /// <summary>Reads one chunk column and its eight neighbours. Coordinates are blocks from the middle column's corner, -32 to 63.</summary>
    public class ChunkWindow
    {
        private readonly IWorldChunk[][] columns = new IWorldChunk[9][];
        private readonly IMapChunk[] maps = new IMapChunk[9];
        private readonly bool[] cut = new bool[9];
        private readonly byte[][] plans = new byte[9][];
        public readonly int Height;

        /// <param name="middle">The chunks of the middle column, or null to read them like the others.</param>
        public ChunkWindow(IBlockAccessor accessor, int chunkX, int chunkZ, IWorldChunk[] middle)
        {
            Height = accessor.MapSizeY;
            for (int i = 0; i < 9; i++)
            {
                int cx = chunkX + i % 3 - 1, cz = chunkZ + i / 3 - 1;
                var column = i == 4 && middle != null ? middle : new IWorldChunk[Height / 32];
                for (int y = 0; y < column.Length; y++)
                {
                    if (column[y] == null) column[y] = accessor.GetChunk(cx, y, cz);
                    if (column[y] == null) return;
                    column[y].Unpack_ReadOnly();
                }
                columns[i] = column;
                maps[i] = column[0].MapChunk;
                if (maps[i]?.WorldGenTerrainHeightMap == null) return;
                cut[i] = IsCut(maps[i]);
                plans[i] = maps[i].GetModdata(PlanKey);
                if (plans[i]?.Length != 2 * 32 * 32) plans[i] = null;
            }
            Complete = true;
        }

        /// <summary>False when a neighbour isn't loaded.</summary>
        public bool Complete { get; }
        public IMapChunk Map => maps[4];

        private const string CutKey = "smoothterrain:cut";

        /// <summary>
        /// Since 0.2.0 layers 5 to 7 are cut from the ground, and layers 1 to 4 lie on it. In 0.1.0 all layers lay on it.
        /// Chunks smoothed the new way are marked, so land from 0.1.0 is still read right.
        /// </summary>
        public static bool IsCut(IMapChunk map) => map.GetModdata<bool>(CutKey);
        public static void MarkCut(IMapChunk map)
        {
            map.SetModdata(CutKey, true);
            map.MarkDirty();
        }

        /// <summary>Whether a layer of this height at x, z was cut from the ground.</summary>
        public bool IsCutLayer(int x, int z, int layer) => layer > Smoother.HighestAdded && cut[Column(x, z)];

        /// <summary>
        /// Overhaul Core's plan of the ground (PlannedGround there): 64ths of a block, two bytes a column, 0 for unknown.
        /// Read straight from the map chunk, so that this mod doesn't need that one.
        /// </summary>
        private const string PlanKey = "overhaulcore:plannedground";

        /// <summary>The planned height of the top block with its fraction, or NaN.</summary>
        public float Planned(int x, int z)
        {
            var plan = plans[Column(x, z)];
            if (plan == null) return float.NaN;
            int at = 2 * ((z & 31) * 32 + (x & 31)), parts = plan[at] | plan[at + 1] << 8;
            return parts == 0 ? float.NaN : parts / 64f;
        }

        private static int Column(int x, int z) => ((z >> 5) + 1) * 3 + (x >> 5) + 1;
        private static int Index(int x, int y, int z) => ((y & 31) * 32 + (z & 31)) * 32 + (x & 31);

        public int Solid(int x, int y, int z) => columns[Column(x, z)][y >> 5].Data.GetBlockId(Index(x, y, z), BlockLayersAccess.Solid);
        public int Fluid(int x, int y, int z) => columns[Column(x, z)][y >> 5].Data.GetFluid(Index(x, y, z));
        public int TerrainHeight(int x, int z) => maps[Column(x, z)].WorldGenTerrainHeightMap[(z & 31) * 32 + (x & 31)];
    }
}

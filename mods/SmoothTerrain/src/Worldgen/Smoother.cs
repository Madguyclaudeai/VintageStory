using System;
using System.Linq;
using SmoothTerrain.Blocks;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Worldgen
{
    /// <summary>
    /// Decides where layers and cliff pieces go in one chunk column. It only looks at how high the finished ground is,
    /// so it works on any land, whichever mods made it. The same land always gives the same result.
    /// </summary>
    public class Smoother
    {
        /// <summary>x, y and z from the chunk's corner, and the block id for the solid layer.</summary>
        public delegate void Place(int x, int y, int z, int blockId);

        private const int Margin = 8;
        private const int Size = 32 + 2 * Margin;
        /// <summary>A step of this many blocks is a wall. The ground doesn't rise towards it.</summary>
        private const int Wall = 3;

        private readonly LandBlocks blocks;
        private readonly SmoothTerrainConfig config;
        private readonly int reach;
        private readonly (int dx, int dz, float distance)[] around;
        private readonly int[] ground = new int[Size * Size];

        public Smoother(LandBlocks blocks, SmoothTerrainConfig config)
        {
            this.blocks = blocks;
            this.config = config;
            reach = GameMath.Clamp(config.RampLength, 1, Margin);
            around = (from dx in Enumerable.Range(-reach, 2 * reach + 1)
                      from dz in Enumerable.Range(-reach, 2 * reach + 1)
                      let d = (float)Math.Sqrt(dx * dx + dz * dz)
                      where d > 0 && d <= reach
                      orderby d
                      select (dx, dz, d)).ToArray();
            BuildKernel();
        }

        private int H(int x, int z) => ground[(z + Margin) * Size + x + Margin];

        /// <param name="blocked">Columns to leave alone, such as inside structures.</param>
        public void Smooth(ChunkWindow land, System.Func<int, int, int, bool> blocked, Place place)
        {
            for (int z = -Margin; z < 32 + Margin; z++)
                for (int x = -Margin; x < 32 + Margin; x++)
                    ground[(z + Margin) * Size + x + Margin] = GroundHeight(land, x, z);

            for (int z = 0; z < 32; z++)
                for (int x = 0; x < 32; x++)
                {
                    int h = H(x, z);
                    if (h < 1 || h >= land.Height - 3 || blocked != null && blocked(x, h, z)) continue;
                    bool pieceAtFoot = config.CliffPieces && PlacePieces(land, x, z, h, place);
                    if (config.Layers && !pieceAtFoot) PlaceLayer(land, x, z, h, place);
                }
        }

        /// <summary>The topmost full block of the ground. Plants, trees, water and our own blocks don't count.</summary>
        public int GroundHeight(ChunkWindow land, int x, int z)
        {
            int y = Math.Min(land.TerrainHeight(x, z), land.Height - 2);
            if (y < 1) return 0;
            if (blocks.Ground[land.Solid(x, y, z)])
            {
                while (y < land.Height - 2 && blocks.Ground[land.Solid(x, y + 1, z)]) y++;
                return y;
            }
            while (y > 0 && !blocks.Ground[land.Solid(x, y, z)]) y--;
            return y;
        }

        // ---- Layers

        /// <summary>
        /// How far the ground has risen towards the next step, 0 to 1. Steps are treated like contour lines on a map, and
        /// the height between two lines is the share of the way from the lower to the higher one.
        /// </summary>
        public float Rise(int x, int z, int h)
        {
            float up = 0, down = 0;
            foreach (var (dx, dz, distance) in around)
            {
                int other = H(x + dx, z + dz);
                if (up == 0 && other > h && other - h < Wall) up = distance;
                else if (down == 0 && other < h) down = distance;
                if (up > 0 && down > 0) break;
            }
            if (up == 0) return 0;
            float room = reach + 1 - up;
            if (down == 0 || down > room) down = room;
            return down / (down + up);
        }

        private void PlaceLayer(ChunkWindow land, int x, int z, int h, Place place)
        {
            int top = land.Solid(x, h, z);
            var layers = blocks.Layers[top];
            if (layers == null || land.Fluid(x, h, z) != 0) return;
            int plant = land.Solid(x, h + 1, z);
            if (plant != 0 && (!LayerTable.Rides(plant) || land.Solid(x, h + 2, z) != 0)) return;
            if (land.Fluid(x, h + 1, z) != 0 || land.Fluid(x, h + 2, z) != 0) return;
            if (land.Fluid(x - 1, h + 1, z) != 0 || land.Fluid(x + 1, h + 1, z) != 0
                || land.Fluid(x, h + 1, z - 1) != 0 || land.Fluid(x, h + 1, z + 1) != 0) return;

            int layer = Math.Min(7, (int)(Rise(x, z, h) * 8 + 0.5f));
            if (layer == 0) return;
            if (blocks.Under[top] != top) place(x, h, z, blocks.Under[top]);
            place(x, h + 1, z, layers[layer]);
            if (plant != 0) place(x, h + 2, z, plant);
        }

        // ---- Cliff pieces

        private const int KernelReach = 2;
        private const int KernelSize = 2 * KernelReach + 1;
        private const float Spread = 1.1f;
        private readonly float[][] kernel = new float[4][];

        /// <summary>Weights that blur the outline of the rock, seen from the middle of each corner of a block.</summary>
        private void BuildKernel()
        {
            for (int corner = 0; corner < 4; corner++)
            {
                double cx = (corner & 1) == 0 ? -0.25 : 0.25, cz = (corner & 2) == 0 ? -0.25 : 0.25;
                var weights = new float[KernelSize * KernelSize];
                float sum = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    double dx = i % KernelSize - KernelReach - cx, dz = i / KernelSize - KernelReach - cz;
                    sum += weights[i] = (float)Math.Exp(-(dx * dx + dz * dz) / (2 * Spread * Spread));
                }
                for (int i = 0; i < weights.Length; i++) weights[i] /= sum;
                kernel[corner] = weights;
            }
        }

        /// <summary>The top of the highest sheer face next to this column, or 0: 2 blocks up for each one across, over at least 4 blocks.</summary>
        private int SheerTop(int x, int z, int h)
        {
            int top = 0;
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                int dx = face.Normali.X, dz = face.Normali.Z;
                int near = H(x + dx, z + dz);
                if (near - h >= 4 || near - h >= 2 && H(x + 2 * dx, z + 2 * dz) - h >= 4) top = Math.Max(top, near);
            }
            return top;
        }

        /// <summary>Fills the hollows of a sheer face. Returns true if a piece is where a layer would go, or just above it.</summary>
        private bool PlacePieces(ChunkWindow land, int x, int z, int h, Place place)
        {
            int top = Math.Min(SheerTop(x, z, h), land.Height - 2);
            bool atFoot = false;
            for (int y = h + 1; y <= top; y++)
            {
                if (land.Solid(x, y, z) != 0 || land.Fluid(x, y, z) != 0) continue;
                // Rock on each side: north, east, south, west.
                int[] pieces = null;
                int touching = 0;
                foreach (var face in BlockFacing.HORIZONTALS)
                {
                    int bx = x + face.Normali.X, bz = z + face.Normali.Z;
                    var set = blocks.Pieces[land.Solid(bx, y, bz)];
                    if (land.Fluid(bx, y, bz) != 0) { touching = 0; break; }
                    if (set == null) continue;
                    pieces = pieces ?? set;
                    touching |= CornersAt(face);
                }
                if (touching == 0) continue;
                int id = pieces[Corners(x, y, z, touching)];
                if (id == 0) continue;
                place(x, y, z, id);
                atFoot |= y <= h + 2;
            }
            return atFoot;
        }

        private static int CornersAt(BlockFacing face)
        {
            if (face == BlockFacing.NORTH) return RockPiece.NW | RockPiece.NE;
            if (face == BlockFacing.SOUTH) return RockPiece.SW | RockPiece.SE;
            return face == BlockFacing.WEST ? RockPiece.NW | RockPiece.SW : RockPiece.NE | RockPiece.SE;
        }

        /// <summary>Which corners of an open cell the smoothed cliff reaches into. Never all four, and never two that only meet at an edge.</summary>
        private int Corners(int x, int y, int z, int touching)
        {
            int corners = 0, weakest = 0;
            float least = float.MaxValue;
            for (int corner = 0; corner < 4; corner++)
            {
                float filled = 0;
                var weights = kernel[corner];
                for (int i = 0; i < weights.Length; i++)
                {
                    int height = H(x + i % KernelSize - KernelReach, z + i / KernelSize - KernelReach);
                    // The rows above and below count too, so a face doesn't flicker from one row to the next.
                    filled += weights[i] * (height > y ? 1f : height == y ? 0.75f : height == y - 1 ? 0.25f : 0f);
                }
                if (filled < 0.5f) continue;
                corners |= 1 << corner;
                if (filled < least)
                {
                    least = filled;
                    weakest = 1 << corner;
                }
            }
            if (corners == 15) corners &= ~weakest;
            if (corners == (RockPiece.NW | RockPiece.SE) || corners == (RockPiece.NE | RockPiece.SW)) return 0;
            return (corners & touching) == 0 ? 0 : corners;
        }
    }
}

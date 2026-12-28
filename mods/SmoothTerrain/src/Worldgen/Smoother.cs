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
        /// <summary>A step of this many blocks is a wall. The ground is level up to its foot and its edge.</summary>
        private const int Wall = 3;

        private readonly LandBlocks blocks;
        private readonly SmoothTerrainConfig config;
        private readonly int reach;
        private readonly (int dx, int dz, float distance)[] around;
        private readonly int[] ground = new int[Size * Size];
        private short[] targets;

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
            targets = ShapeWorldgen.Targets(land.Map);
            for (int z = -Margin; z < 32 + Margin; z++)
                for (int x = -Margin; x < 32 + Margin; x++)
                    ground[(z + Margin) * Size + x + Margin] = GroundHeight(land, x, z);

            for (int z = 0; z < 32; z++)
                for (int x = 0; x < 32; x++)
                {
                    int h = H(x, z);
                    if (h < 1 || h >= land.Height - 3 || blocked != null && blocked(x, h, z)) continue;
                    bool pieceAtFoot = config.CliffPieces && PlacePieces(land, x, z, h, place);
                    if (config.CliffPieces) CutRock(land, x, z, h, place);
                    if (config.Layers) PlaceLayer(land, x, z, h, pieceAtFoot, place);
                }
        }

        /// <summary>The topmost full block of the ground, as it was before smoothing. Plants, trees and water don't count.</summary>
        public int GroundHeight(ChunkWindow land, int x, int z)
        {
            int y = Math.Min(land.TerrainHeight(x, z), land.Height - 2);
            if (y < 1) return 0;
            if (IsGround(land, x, y, z))
            {
                while (y < land.Height - 2 && IsGround(land, x, y + 1, z)) y++;
                return y;
            }
            while (y > 0 && !IsGround(land, x, y, z)) y--;
            return y;
        }

        private bool IsGround(ChunkWindow land, int x, int y, int z)
        {
            int id = land.Solid(x, y, z);
            return blocks.Ground[id] || land.IsCutLayer(x, z, LayerTable.Height(id));
        }

        // ---- Layers

        /// <summary>Layers up to this height are added on the ground. Higher ones are what is left of a cut block.</summary>
        public const int HighestAdded = 4;

        /// <summary>
        /// How far the ground should move, from half a block down to half a block up. Steps are treated like contour lines
        /// on a map: the ground is at its old height halfway between two lines, and each line itself is a slope that is
        /// half cut from the upper block and half laid on the lower one. So the land keeps its height on the whole.
        /// </summary>
        public float Offset(int x, int z, int h)
        {
            float up = 0, down = 0;
            foreach (var (dx, dz, distance) in around)
            {
                int other = H(x + dx, z + dz);
                if (up == 0 && other > h && other - h < Wall) up = distance;
                else if (down == 0 && other < h && h - other < Wall) down = distance;
                if (up > 0 && down > 0) break;
            }
            // The step itself is at the edge of the block, half a block before its middle.
            up -= 0.5f;
            down -= 0.5f;
            if (up < 0 && down < 0) return 0;
            if (up < 0) return -0.5f * (1 - down / reach);
            if (down < 0) return 0.5f * (1 - up / reach);
            return down / (down + up) - 0.5f;
        }

        private void PlaceLayer(ChunkWindow land, int x, int z, int h, bool pieceAtFoot, Place place)
        {
            int top = land.Solid(x, h, z);
            var layers = blocks.Layers[top];
            if (pieceAtFoot || layers == null || land.Fluid(x, h, z) != 0) return;
            int plant = land.Solid(x, h + 1, z);
            if (plant != 0 && (!LayerTable.Rides(plant) || land.Solid(x, h + 2, z) != 0)) return;
            if (land.Fluid(x, h + 1, z) != 0 || land.Fluid(x, h + 2, z) != 0) return;

            int eighths = Target(x, z, h) ?? (int)Math.Round(Offset(x, z, h) * 8);
            if (eighths > 0)
            {
                if (WaterBeside(land, x, h + 1, z)) return;
                if (blocks.Under[top] != top) place(x, h, z, blocks.Under[top]);
                place(x, h + 1, z, layers[Math.Min(eighths, HighestAdded)]);
                if (plant != 0) place(x, h + 2, z, plant);
            }
            else if (eighths < 0)
            {
                // A cut block next to water would let it out, and one without ground below would fall.
                if (WaterBeside(land, x, h, z) || WaterBeside(land, x, h + 1, z) || !blocks.Ground[land.Solid(x, h - 1, z)]) return;
                if (config.CliffPieces && blocks.Pieces[land.Solid(x, h - 1, z)] != null && RockCorners(land, x, h - 1, z) != 15) return;
                place(x, h, z, layers[Math.Max(8 + eighths, HighestAdded + 1)]);
            }
        }

        /// <summary>How far the surface should be from the top of block h, in eighths, or null if the land was changed since or never planned.</summary>
        private int? Target(int x, int z, int h)
        {
            if (targets == null || targets[z * 32 + x] == ShapeWorldgen.NoTarget) return null;
            int eighths = targets[z * 32 + x] - (h + 1) * 8;
            return eighths >= HighestAdded + 1 - 8 && eighths <= HighestAdded ? eighths : (int?)null;
        }

        private static bool WaterBeside(ChunkWindow land, int x, int y, int z) =>
            land.Fluid(x - 1, y, z) != 0 || land.Fluid(x + 1, y, z) != 0 || land.Fluid(x, y, z - 1) != 0 || land.Fluid(x, y, z + 1) != 0;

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

        /// <summary>
        /// Fills the hollows of a sheer face. CutRock takes off its bumps, so the wall runs straight.
        /// Returns true if a piece is where a layer would go, or just above it.
        /// </summary>
        private bool PlacePieces(ChunkWindow land, int x, int z, int h, Place place)
        {
            int top = Math.Min(SheerTop(x, z, h), land.Height - 2);
            bool atFoot = false, plant = LayerTable.Rides(land.Solid(x, h + 1, z));
            for (int y = h + 1; y <= top; y++)
            {
                // Snow doesn't melt off a plant with a piece right above it. The plant may still move up onto a layer.
                if (plant && y <= h + 3) continue;
                if (land.Solid(x, y, z) != 0 || land.Fluid(x, y, z) != 0) continue;
                int[] pieces = null;
                int touching = 0;
                // The game breaks pieces that no whole side holds.
                bool held = y == h + 1;
                foreach (var face in BlockFacing.HORIZONTALS)
                {
                    int bx = x + face.Normali.X, bz = z + face.Normali.Z;
                    if (land.Fluid(bx, y, bz) != 0) { touching = 0; break; }
                    var set = RockAt(land, bx, y, bz);
                    if (set == null) continue;
                    pieces = pieces ?? set;
                    int side = Across(face, RockCorners(land, bx, y, bz));
                    held |= side == CornersAt(face);
                    touching |= side;
                }
                if (touching == 0 || !held) continue;
                int corners = Corners(x, y, z);
                if ((corners & touching) == 0) continue;
                int id = pieces[corners];
                if (id == 0) continue;
                place(x, y, z, id);
                atFoot |= y <= h + 2;
            }
            return atFoot;
        }

        /// <summary>Cuts corners off the rock of this column where it is part of a sheer face. Its top block stays whole.</summary>
        private void CutRock(ChunkWindow land, int x, int z, int h, Place place)
        {
            int lowest = h;
            foreach (var face in BlockFacing.HORIZONTALS) lowest = Math.Min(lowest, H(x + face.Normali.X, z + face.Normali.Z));
            if (h - lowest < 2) return;
            for (int y = lowest + 1; y < h; y++)
            {
                var pieces = blocks.Pieces[land.Solid(x, y, z)];
                if (pieces == null) continue;
                int id = pieces[RockCorners(land, x, y, z)];
                if (id != 0) place(x, y, z, id);
            }
        }

        /// <summary>The pieces for the rock that is or was at this place, or null. A piece below the top of its column was cut from rock.</summary>
        public int[] RockAt(ChunkWindow land, int x, int y, int z)
        {
            int id = land.Solid(x, y, z);
            return blocks.IsPiece[id] ? y < GroundHeight(land, x, z) ? blocks.PieceSet[id] : null : blocks.Pieces[id];
        }

        /// <summary>Which corners of a rock block the smoothing keeps, 15 for all. It gives the same answer before and after the cut.</summary>
        private int RockCorners(ChunkWindow land, int x, int y, int z)
        {
            const int all = 15;
            int id = land.Solid(x, y, z);
            if (blocks.IsPiece[id]) return blocks.Corners[id];
            if (y >= H(x, z) || blocks.Pieces[id] == null || !blocks.Carried[land.Solid(x, y + 1, z)]) return all;
            int open = 0, held = 0;
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                int bx = x + face.Normali.X, bz = z + face.Normali.Z;
                if (land.Fluid(bx, y, bz) != 0) return all;
                int beside = land.Solid(bx, y, bz), foot = H(bx, bz);
                if (foot >= y)
                {
                    // Rock with a cave right behind it stays whole, or nothing would hold it.
                    if (beside == 0) return all;
                    held |= CornersAt(face);
                    continue;
                }
                // Vines and the like need the whole face.
                if (beside != 0 && !blocks.IsPiece[beside]) return all;
                if (SheerTop(bx, bz, foot) >= y) open |= CornersAt(face);
            }
            if (open == 0) return all;
            int corners = Corners(x, y, z) | all & ~open;
            return corners == 0 || Diagonal(corners) || (corners & held) == 0 ? all : corners;
        }

        private static int CornersAt(BlockFacing face)
        {
            if (face == BlockFacing.NORTH) return RockPiece.NW | RockPiece.NE;
            if (face == BlockFacing.SOUTH) return RockPiece.SW | RockPiece.SE;
            return face == BlockFacing.WEST ? RockPiece.NW | RockPiece.SW : RockPiece.NE | RockPiece.SE;
        }

        /// <summary>The corners of a cell that touch the given corners of its neighbour on that side.</summary>
        private static int Across(BlockFacing face, int corners)
        {
            if (face == BlockFacing.NORTH) return corners >> 2;
            if (face == BlockFacing.SOUTH) return corners << 2 & (RockPiece.SW | RockPiece.SE);
            return face == BlockFacing.WEST ? corners >> 1 & (RockPiece.NW | RockPiece.SW) : corners << 1 & (RockPiece.NE | RockPiece.SE);
        }

        private static bool Diagonal(int corners) =>
            corners == (RockPiece.NW | RockPiece.SE) || corners == (RockPiece.NE | RockPiece.SW);

        /// <summary>Which corners of a cell the smoothed cliff reaches into. 0 if they would only meet at an edge.</summary>
        private int Corners(int x, int y, int z)
        {
            int corners = 0;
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
                if (filled >= 0.5f) corners |= 1 << corner;
            }
            return Diagonal(corners) ? 0 : corners;
        }
    }
}

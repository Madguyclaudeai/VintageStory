using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>A shape on the 16x16 knapping grid, moved into the corner. Bit z of Rows[x] is one voxel.</summary>
    public class VoxelPattern
    {
        public readonly ushort[] Rows;
        public readonly int Width, Depth, Count;

        public VoxelPattern(IEnumerable<(int x, int z)> cells)
        {
            var list = cells.ToList();
            int minX = list.Min(c => c.x), minZ = list.Min(c => c.z);
            Width = list.Max(c => c.x) - minX + 1;
            Depth = list.Max(c => c.z) - minZ + 1;
            Count = list.Count;
            Rows = new ushort[Width];
            foreach (var (x, z) in list) Rows[x - minX] |= (ushort)(1 << (z - minZ));
        }

        public IEnumerable<(int x, int z)> Cells()
        {
            for (int x = 0; x < Width; x++)
                for (int z = 0; z < Depth; z++)
                    if ((Rows[x] >> z & 1) != 0) yield return (x, z);
        }

        /// <summary>The pattern turned and mirrored every way, without repeats.</summary>
        public List<VoxelPattern> Orientations()
        {
            var result = new List<VoxelPattern>();
            var cells = Cells().ToList();
            for (int i = 0; i < 8; i++)
            {
                int turn = i;
                var turned = new VoxelPattern(cells.Select(c =>
                {
                    int x = (turn & 1) != 0 ? -c.x : c.x, z = (turn & 2) != 0 ? -c.z : c.z;
                    return (turn & 4) != 0 ? (z, x) : (x, z);
                }));
                if (!result.Any(other => other.Rows.SequenceEqual(turned.Rows))) result.Add(turned);
            }
            return result;
        }
    }

    public class KnapShape
    {
        /// <summary>First part of the output's code, e.g. "knifeblade", so every rock shares one shape.</summary>
        public string Key;
        public KnappingRecipe Recipe;
        public int Count;
        /// <summary>How many voxels may be wrong when a player works this shape out for the first time.</summary>
        public int Tolerance;
        public List<VoxelPattern> Orientations;
        /// <summary>For recipes made of separate pieces (arrowheads), each distinct piece in every orientation.</summary>
        public List<VoxelPattern> Pieces = new();
        public int PieceCount;

        public KnapShape(KnappingRecipe recipe)
        {
            Recipe = recipe;
            Key = KeyOf(recipe);

            var grid = new bool[16, 16];
            for (int x = 0; x < 16; x++)
                for (int z = 0; z < 16; z++)
                    grid[x, z] = recipe.Voxels[x, 0, z];

            var components = KnapGrid.Components(grid);
            var whole = new VoxelPattern(components.SelectMany(piece => piece));
            Count = whole.Count;
            Tolerance = Math.Clamp((int)Math.Round(Count * 0.12), 1, 4);
            Orientations = whole.Orientations();
            PieceCount = components.Count;
            if (PieceCount > 1)
            {
                foreach (var piece in components)
                {
                    foreach (var turned in new VoxelPattern(piece).Orientations())
                    {
                        if (!Pieces.Any(other => other.Rows.SequenceEqual(turned.Rows))) Pieces.Add(turned);
                    }
                }
            }
        }

        public static string KeyOf(KnappingRecipe recipe) => recipe.Output.ResolvedItemstack.Collectible.FirstCodePart();
    }

    /// <summary>How the stone compares with the nearest shape it could still become.</summary>
    public class KnapMatch
    {
        public KnapShape Shape;
        /// <summary>Voxels still to chip away.</summary>
        public int Extra;
        /// <summary>Voxels chipped away that the shape needed.</summary>
        public int Missing;
        /// <summary>From the middle of the shape towards where most of the extra stone sits.</summary>
        public double ExtraX, ExtraZ;
        /// <summary>For multi-piece shapes: finished pieces on the surface.</summary>
        public int FinishedPieces;

        public bool Complete(bool known) =>
            FinishedPieces > 0 || Extra + Missing <= (known ? 0 : Shape.Tolerance);
    }

    public static class KnapGrid
    {
        /// <summary>A loose piece may be this many voxels bigger than an arrowhead and still count as one in the making.</summary>
        const int LoosePieceSlack = 6;

        static readonly (int x, int z)[] Neighbours = { (1, 0), (-1, 0), (0, 1), (0, -1) };

        public static List<List<(int x, int z)>> Components(bool[,] voxels)
        {
            var result = new List<List<(int x, int z)>>();
            var seen = new bool[16, 16];
            for (int x = 0; x < 16; x++)
            {
                for (int z = 0; z < 16; z++)
                {
                    if (!voxels[x, z] || seen[x, z]) continue;
                    var piece = new List<(int x, int z)> { (x, z) };
                    seen[x, z] = true;
                    for (int i = 0; i < piece.Count; i++)
                    {
                        foreach (var (dx, dz) in Neighbours)
                        {
                            int nx = piece[i].x + dx, nz = piece[i].z + dz;
                            if (nx < 0 || nz < 0 || nx > 15 || nz > 15 || !voxels[nx, nz] || seen[nx, nz]) continue;
                            seen[nx, nz] = true;
                            piece.Add((nx, nz));
                        }
                    }
                    result.Add(piece);
                }
            }
            return result;
        }

        /// <summary>Chips one voxel off. Pieces that come loose fall away, unless a small piece such as an arrowhead can still be made from them. Returns every voxel removed.</summary>
        public static List<(int x, int z)> Chip(bool[,] voxels, int x, int z, List<KnapShape> shapes)
        {
            var removed = new List<(int x, int z)>();
            if (x < 0 || z < 0 || x > 15 || z > 15 || !voxels[x, z]) return removed;
            voxels[x, z] = false;
            removed.Add((x, z));

            var pieces = Components(voxels);
            if (pieces.Count < 2) return removed;

            var main = pieces.MaxBy(piece => piece.Count);
            foreach (var piece in pieces)
            {
                if (piece == main || IsUsefulPiece(piece, shapes)) continue;
                foreach (var (px, pz) in piece) voxels[px, pz] = false;
                removed.AddRange(piece);
            }
            return removed;
        }

        static bool IsUsefulPiece(List<(int x, int z)> piece, List<KnapShape> shapes)
        {
            var pattern = new VoxelPattern(piece);
            return shapes.Any(shape => shape.Pieces.Any(target => pattern.Count <= target.Count + LoosePieceSlack && Contains(pattern, target)));
        }

        static bool Contains(VoxelPattern stone, VoxelPattern target)
        {
            for (int ox = 0; ox <= stone.Width - target.Width; ox++)
            {
                for (int oz = 0; oz <= stone.Depth - target.Depth; oz++)
                {
                    bool fits = true;
                    for (int i = 0; i < target.Width && fits; i++)
                    {
                        int wanted = target.Rows[i] << oz;
                        fits = (stone.Rows[ox + i] & wanted) == wanted;
                    }
                    if (fits) return true;
                }
            }
            return false;
        }

        static bool FitsPiece(VoxelPattern piece, KnapShape shape) =>
            shape.Pieces.Any(target => target.Rows.AsSpan().SequenceEqual(piece.Rows));

        /// <summary>
        /// The shape this stone is closest to, or null if it can no longer become anything.
        /// Shapes the player already knows only count when they are finished exactly, so they never get in the way of finding a new one.
        /// </summary>
        public static KnapMatch Nearest(bool[,] voxels, List<KnapShape> shapes, Func<string, bool> knows)
        {
            var rows = new ushort[16];
            for (int x = 0; x < 16; x++)
                for (int z = 0; z < 16; z++)
                    if (voxels[x, z]) rows[x] |= (ushort)(1 << z);

            var pieces = Components(voxels).Select(piece => new VoxelPattern(piece)).ToList();
            KnapMatch best = null;
            foreach (KnapShape shape in shapes)
            {
                bool known = knows(shape.Key);
                if (shape.PieceCount > 1 && pieces.Count > 0 && pieces.All(piece => FitsPiece(piece, shape)))
                {
                    return new KnapMatch { Shape = shape, FinishedPieces = pieces.Count };
                }

                KnapMatch match = Compare(rows, shape);
                if (match == null || known && !match.Complete(true)) continue;
                if (best == null || match.Extra + match.Missing < best.Extra + best.Missing) best = match;
            }
            return best;
        }

        static KnapMatch Compare(ushort[] rows, KnapShape shape)
        {
            int total = rows.Sum(row => BitOperations.PopCount(row));
            KnapMatch best = null;
            foreach (VoxelPattern pattern in shape.Orientations)
            {
                for (int ox = 0; ox <= 16 - pattern.Width; ox++)
                {
                    for (int oz = 0; oz <= 16 - pattern.Depth; oz++)
                    {
                        int present = 0;
                        for (int i = 0; i < pattern.Width; i++) present += BitOperations.PopCount((uint)(rows[ox + i] & pattern.Rows[i] << oz));

                        int missing = pattern.Count - present;
                        if (missing > shape.Tolerance) continue;
                        int extra = total - present;
                        if (best != null && extra + missing >= best.Extra + best.Missing) continue;

                        best = new KnapMatch { Shape = shape, Extra = extra, Missing = missing };
                        AimAtExtra(best, rows, pattern, ox, oz);
                    }
                }
            }
            return best;
        }

        static void AimAtExtra(KnapMatch match, ushort[] rows, VoxelPattern pattern, int ox, int oz)
        {
            if (match.Extra == 0) return;
            double extraX = 0, extraZ = 0, shapeX = 0, shapeZ = 0;
            for (int x = 0; x < 16; x++)
            {
                int target = x >= ox && x < ox + pattern.Width ? pattern.Rows[x - ox] << oz : 0;
                for (int z = 0; z < 16; z++)
                {
                    if ((target >> z & 1) != 0) { shapeX += x; shapeZ += z; }
                    else if ((rows[x] >> z & 1) != 0) { extraX += x; extraZ += z; }
                }
            }
            match.ExtraX = extraX / match.Extra - shapeX / pattern.Count;
            match.ExtraZ = extraZ / match.Extra - shapeZ / pattern.Count;
        }
    }
}

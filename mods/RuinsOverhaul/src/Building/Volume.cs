using System;

namespace RuinsOverhaul.Building
{
    public enum Part : byte
    {
        /// <summary>Whatever the land has there.</summary>
        Keep,
        Air, Foundation, Floor, Wall, Frame, UpperFloor, Roof, Stair, Furniture, Cellar, Debris
    }

    public struct Cell
    {
        public Part Part;
        public Piece Piece;
    }

    /// <summary>One building as built, front at z = 0, with a rim of one block around it for eaves. y = 0 is the ground floor.</summary>
    public class Volume
    {
        public readonly int W, D, Top, Deep;
        readonly Cell[] cells;
        /// <summary>Blocks of stone and of wood that came down in each column of the building, and in a rim of three around it.</summary>
        public readonly float[] Stone, Wood;
        public const int Rim = 3;

        public Volume(int w, int d, int top, int deep)
        {
            W = w; D = d; Top = top; Deep = deep;
            cells = new Cell[(w + 2) * (d + 2) * (top + deep + 1)];
            Stone = new float[(w + 2 * Rim) * (d + 2 * Rim)];
            Wood = new float[Stone.Length];
        }

        public bool Has(int x, int y, int z) => x >= -1 && x <= W && z >= -1 && z <= D && y >= -Deep && y <= Top;
        public bool Inside(int x, int z) => x > 0 && x < W - 1 && z > 0 && z < D - 1;
        int Index(int x, int y, int z) => ((y + Deep) * (D + 2) + z + 1) * (W + 2) + x + 1;
        public ref Cell this[int x, int y, int z] => ref cells[Index(x, y, z)];

        public Part At(int x, int y, int z) => Has(x, y, z) ? cells[Index(x, y, z)].Part : Part.Keep;
        public bool Open(int x, int y, int z) { var p = At(x, y, z); return p == Part.Air || p == Part.Keep; }

        public void Set(int x, int y, int z, Part part, Piece piece)
        {
            if (piece == null || !Has(x, y, z)) return;
            this[x, y, z] = new Cell { Part = part, Piece = piece };
        }

        public void Clear(int x, int y, int z) { if (Has(x, y, z)) this[x, y, z] = new Cell { Part = Part.Air }; }

        /// <summary>Column in <see cref="Stone"/> and <see cref="Wood"/>, or -1.</summary>
        public int Column(int x, int z) => x < -Rim || z < -Rim || x >= W + Rim || z >= D + Rim ? -1 : (z + Rim) * (W + 2 * Rim) + x + Rim;

        public void Drop(int x, int z, bool wood, float amount)
        {
            int c = Column(Math.Clamp(x, -Rim, W + Rim - 1), Math.Clamp(z, -Rim, D + Rim - 1));
            (wood ? Wood : Stone)[c] += amount;
        }
    }
}

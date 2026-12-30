using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Blocks
{
    /// <summary>
    /// Part of a rock block, full height, that makes a cliff look sheer. Corners are bits:
    /// 1 north west, 2 north east, 4 south west, 8 south east.
    /// </summary>
    public class RockPiece : Block
    {
        public const int NW = 1, NE = 2, SW = 4, SE = 8;
        public int Corners { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Corners = CornersOf(this);
        }

        public static int CornersOf(Block block) => block.Attributes?["corners"].AsInt() ?? 0;

        public override bool ShouldMergeFace(int side, Block neighbour, int index3d)
        {
            if (side == BlockFacing.indexUP || side == BlockFacing.indexDOWN)
                return neighbour is RockPiece other && (other.Corners & Corners) == Corners
                    || neighbour.SideOpaque[BlockFacing.ALLFACES[side].Opposite.Index];
            return !HasInnerFace(Corners, side) && neighbour.SideOpaque[BlockFacing.ALLFACES[side].Opposite.Index];
        }

        /// <summary>Whether a face on this side lies inside the block's cell, where a neighbour can't hide it.</summary>
        public static bool HasInnerFace(int corners, int side)
        {
            int n = corners & (NW | NE), s = (corners & (SW | SE)) >> 2;
            int w = (corners & NW) | (corners & SW) >> 1, e = (corners & NE) >> 1 | (corners & SE) >> 2;
            switch (side)
            {
                case BlockFacing.indexNORTH: return (s & ~n) != 0;
                case BlockFacing.indexSOUTH: return (n & ~s) != 0;
                case BlockFacing.indexWEST: return (e & ~w) != 0;
                case BlockFacing.indexEAST: return (w & ~e) != 0;
                default: return false;
            }
        }
    }
}

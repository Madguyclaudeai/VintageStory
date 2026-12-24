using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace CraftingBench
{
    /// <summary>Hangs an item mesh the way the game's tool rack does, so every tool's own rack position fits here too.</summary>
    public static class ToolPlacement
    {
        public static MeshData Place(MeshData mesh, int spot, BlockFacing side, Vec3i toTheRight, ModelTransform transform, bool flat)
        {
            if (transform != null) mesh.ModelTransform(transform.EnsureDefaultValues());

            int cell = spot / BlockCraftingBench.SpotsPerCell, i = spot % BlockCraftingBench.SpotsPerCell;
            BlockFacing facing = side.GetCCW();
            float lower = i > 1 ? -1.8f / 16f : 0, turn = facing.HorizontalAngleIndex * GameMath.PIHALF;
            bool alongX = facing.Axis == EnumAxis.X;
            if (flat)
            {
                mesh.Scale(0.33f, 0.33f, 0.33f);
                mesh.Translate((i % 2 == 0 ? 0.23f : -0.3f) * (alongX ? 1 : -1), (i > 1 ? 0.2f : -0.3f) + lower, 0.433f * (alongX ? -1 : 1));
                mesh.Rotate(0, turn, 0);
                mesh.Rotate(GameMath.PI, 0, 0);
            }
            else
            {
                mesh.Scale(0.6f, 0.6f, 0.6f);
                mesh.Translate(i > 1 ? -0.2f : 0.3f, 0.433f + lower, i % 2 == 0 ? 0.23f : -0.2f);
                mesh.Rotate(0, turn, GameMath.PIHALF);
                mesh.Rotate(0, GameMath.PIHALF, 0);
            }
            return mesh.Translate(toTheRight.X * cell, 1, toTheRight.Z * cell);
        }
    }
}

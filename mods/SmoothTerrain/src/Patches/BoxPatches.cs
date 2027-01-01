using HarmonyLib;
using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;

namespace SmoothTerrain.Patches
{
    /// <summary>Snow, grass and stones on a layer are drawn lower, so what you bump into and point at moves too.</summary>
    internal static class LoweredBoxes
    {
        internal static void Apply(Block block, IBlockAccessor accessor, BlockPos pos, ref Cuboidf[] boxes)
        {
            if (boxes == null || boxes.Length == 0 || !LayerTable.Rides(block.Id) || pos.Y < 1) return;
            int layer = LayerTable.Height(accessor.GetBlockBelow(pos, 1, BlockLayersAccess.Solid).Id);
            if (layer == 0) return;
            var moved = new Cuboidf[boxes.Length];
            for (int i = 0; i < boxes.Length; i++) moved[i] = boxes[i].OffsetCopy(0, layer / 8f - 1, 0);
            boxes = moved;
        }
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetCollisionBoxes))]
    internal static class CollisionBoxPatch
    {
        private static void Postfix(Block __instance, IBlockAccessor blockAccessor, BlockPos pos, ref Cuboidf[] __result) =>
            LoweredBoxes.Apply(__instance, blockAccessor, pos, ref __result);
    }

    [HarmonyPatch(typeof(Block), nameof(Block.GetSelectionBoxes))]
    internal static class SelectionBoxPatch
    {
        private static void Postfix(Block __instance, IBlockAccessor blockAccessor, BlockPos pos, ref Cuboidf[] __result) =>
            LoweredBoxes.Apply(__instance, blockAccessor, pos, ref __result);
    }
}

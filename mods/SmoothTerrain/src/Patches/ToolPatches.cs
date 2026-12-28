using System;
using HarmonyLib;
using SmoothTerrain.Blocks;
using SmoothTerrain.Worldgen;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace SmoothTerrain.Patches
{
    /// <summary>
    /// The game wears a tool by one for every block it breaks. A dig in a layer moves only part of a block, so it wears the
    /// tool that much less: by chance, an eighth of the time for one layer.
    /// </summary>
    internal static class LayerWear
    {
        /// <summary>Set while a layer is being dug: how much of a block the dig moves. 1 at all other times.</summary>
        [ThreadStatic] private static float? moved;

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.OnBlockBrokenWith))]
        internal static class BreakPatch
        {
            private static void Prefix(IWorldAccessor world, BlockSelection blockSel)
            {
                moved = null;
                if (blockSel == null) return;
                var block = blockSel.Block ?? world.BlockAccessor.GetBlock(blockSel.Position);
                int layer = LayerTable.Height(block.Id);
                if (layer > 0) moved = (block is LooseLayer ? layer : 1) / 8f;
            }

            private static void Finalizer() => moved = null;
        }

        [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.DamageItem))]
        internal static class DamagePatch
        {
            private static bool Prefix(IWorldAccessor world)
            {
                if (moved == null) return true;
                float share = moved.Value;
                moved = null;
                // The server decides and tells the client.
                return world.Side == EnumAppSide.Server && world.Rand.NextDouble() < share;
            }
        }
    }

    /// <summary>
    /// Farmland is a full block. A layer cut from the ground is nearly one, and is tilled as it is. A thin layer lying on the
    /// ground would become soil out of nothing, so the hoe takes it off as clumps and tills the block it lies on.
    /// </summary>
    internal static class LayerTilling
    {
        /// <summary>Whether this is a thin soil layer, and if so whether the ground below it can be tilled.</summary>
        private static bool IsThin(IBlockAccessor accessor, BlockSelection sel, out SoilLayer layer, out bool groundIsSoil)
        {
            groundIsSoil = false;
            layer = accessor.GetBlock(sel.Position, BlockLayersAccess.Solid) as SoilLayer;
            if (layer == null || layer.Layer > Smoother.HighestAdded) return false;
            groundIsSoil = accessor.GetBlock(sel.Position.DownCopy(), BlockLayersAccess.Solid) is BlockSoil ground
                && !(ground is ILayerBlock) && ground.Code.PathStartsWith("soil-");
            return true;
        }

        [HarmonyPatch(typeof(ItemHoe), nameof(ItemHoe.OnHeldInteractStart))]
        internal static class StartPatch
        {
            private static bool Prefix(EntityAgent byEntity, BlockSelection blockSel, ref EnumHandHandling handHandling)
            {
                if (blockSel == null || byEntity.Controls.ShiftKey && byEntity.Controls.CtrlKey) return true;
                if (!IsThin(byEntity.World.BlockAccessor, blockSel, out _, out bool groundIsSoil) || groundIsSoil) return true;
                (byEntity.Api as ICoreClientAPI)?.TriggerIngameError(blockSel, "nosoilbelow", Lang.Get("smoothterrain:ingameerror-nosoilbelow"));
                handHandling = EnumHandHandling.PreventDefault;
                return false;
            }
        }

        [HarmonyPatch(typeof(ItemHoe), nameof(ItemHoe.DoTill))]
        internal static class TillPatch
        {
            private static bool Prefix(EntityAgent byEntity, ref BlockSelection blockSel)
            {
                if (blockSel == null) return true;
                var world = byEntity.World;
                if (!IsThin(world.BlockAccessor, blockSel, out var layer, out bool groundIsSoil)) return true;
                if (!groundIsSoil) return false;
                foreach (var clumps in LayerDigging.Clumps(world, layer.Variant["fertility"], layer.Layer))
                    world.SpawnItemEntity(clumps, blockSel.Position);
                world.BlockAccessor.SetBlock(0, blockSel.Position);
                blockSel = blockSel.Clone();
                blockSel.Position.Down();
                blockSel.Block = null;
                return true;
            }
        }
    }
}

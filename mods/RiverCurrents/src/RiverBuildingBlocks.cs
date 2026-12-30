using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    static class Orientation
    {
        /// <summary>"we" if the axis along x suits, "ns" otherwise.</summary>
        public static string AxisOf(Vec3i flow) => Math.Abs(flow.X) >= Math.Abs(flow.Z) ? "we" : "ns";

        /// <summary>Horizontal axis the player is looking along: "we" or "ns".</summary>
        public static string LookAxis(IPlayer player)
        {
            Vec3f view = player.Entity.Pos.GetViewVector();
            return Math.Abs(view.X) >= Math.Abs(view.Z) ? "we" : "ns";
        }

        public static string Other(string axis) => axis == "we" ? "ns" : "we";

        /// <summary>Flow axis of river water at pos, if it has a horizontal current.</summary>
        public static string RiverAxisAt(IWorldAccessor world, BlockPos pos)
        {
            Block fluid = world.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid);
            if (!RiverFlow.IsRiver(fluid)) return null;
            Vec3i f = RiverRules.FlowVec(RiverFlow.FlowOf(fluid));
            if (f == null || (f.X == 0 && f.Z == 0)) return null;
            return AxisOf(f);
        }

        public static bool Place(Block block, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode, string code)
        {
            if (!block.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            Block toPlace = world.GetBlock(new AssetLocation(block.Code.Domain, code));
            if (toPlace == null) return false;
            world.BlockAccessor.SetBlock(toPlace.BlockId, blockSel.Position);
            world.BlockAccessor.TriggerNeighbourBlockUpdate(blockSel.Position);
            return true;
        }
    }

    /// <summary>
    /// Sluice gate. Placed across the current (in river water it lines up with the flow by itself), open.
    /// Right-click closes or opens it and every gate stacked straight above and below with the same orientation.
    /// Closing empties the water in the gate's own cell and wakes the water around it, so the reach below loses its feed.
    /// </summary>
    public class BlockSluiceGate : Block
    {
        public bool IsOpen => Variant["state"] == "open";

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            // The panel stands across the flow: for water flowing along x, the panel lies along z ("ns").
            string flowAxis = Orientation.RiverAxisAt(world, blockSel.Position) ?? Orientation.LookAxis(byPlayer);
            string side = Orientation.Other(flowAxis);
            return Orientation.Place(this, world, byPlayer, blockSel, ref failureCode, "sluicegate-" + side + "-open");
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (world.Side != EnumAppSide.Server) return true;
            string side = Variant["side"];
            string newState = IsOpen ? "closed" : "open";
            Block target = world.GetBlock(CodeWithVariant("state", newState));
            if (target == null) return true;

            IBlockAccessor ba = world.BlockAccessor;
            BlockPos p = blockSel.Position.Copy();
            while (ba.GetBlock(p.Up()) is BlockSluiceGate g && g.Variant["side"] == side) { }
            p.Down();

            int changed = 0;
            while (ba.GetBlock(p) is BlockSluiceGate g && g.Variant["side"] == side && changed < 16)
            {
                ba.ExchangeBlock(target.BlockId, p);
                if (newState == "closed") ba.SetBlock(0, p, BlockLayersAccess.Fluid);
                ba.MarkBlockDirty(p);
                ba.TriggerNeighbourBlockUpdate(p);
                changed++;
                p.Down();
            }

            world.PlaySoundAt(new AssetLocation("game", "sounds/block/planks"), blockSel.Position, 0, byPlayer);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[]
            {
                new WorldInteraction { ActionLangCode = IsOpen ? "rivercurrents:blockhelp-sluicegate-close" : "rivercurrents:blockhelp-sluicegate-open", MouseButton = EnumMouseButton.Right }
            };
        }
    }

    /// <summary>Flume: placed with its channel along the current (in river water) or along the way the player looks.</summary>
    public class BlockFlume : Block
    {
        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            string axis = Orientation.RiverAxisAt(world, blockSel.Position) ?? Orientation.LookAxis(byPlayer);
            return Orientation.Place(this, world, byPlayer, blockSel, ref failureCode, "flume-" + axis);
        }
    }
}

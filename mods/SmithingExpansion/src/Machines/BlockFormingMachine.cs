using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent.Mechanics;

namespace SmithingExpansion
{
    /// <summary>
    /// Rolling mill and wire drawing bench. Variant "side" is the way the work leaves the machine; axles join
    /// on the two sides across from that.
    /// </summary>
    public class BlockFormingMachine : BlockMPBase
    {
        /// <summary>Which recipes in config/forming/ are for this machine.</summary>
        public string Machine => Attributes?["machine"].AsString();
        /// <summary>Speed while a player cranks it by hand; 0 if it has no crank.</summary>
        public float HandSpeed => Attributes?["handSpeed"].AsFloat() ?? 0;

        public BlockFacing OutputFace => BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock)
        {
            return face.IsHorizontal && face.Axis != OutputFace.Axis;
        }

        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            // Work comes out towards the player, unless an axle next to the machine asks for a quarter turn.
            BlockFacing output = SuggestedHVOrientation(byPlayer, blockSel)[0];
            BlockFacing axle = FindAxle(world, blockSel.Position);
            if (axle != null && axle.Axis == output.Axis) output = output.GetCW();

            Block oriented = world.GetBlock(CodeWithVariant("side", output.Code));
            if (oriented == null || !oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;

            if (axle != null) (oriented as BlockMPBase)?.tryConnect(world, byPlayer, blockSel.Position, axle);
            return true;
        }

        private BlockFacing FindAxle(IWorldAccessor world, BlockPos pos)
        {
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                BlockPos npos = pos.AddCopy(face);
                if (world.BlockAccessor.GetBlock(npos) is IMechanicalPowerBlock block
                    && block.HasMechPowerConnectorAt(world, npos, face.Opposite, this)) return face;
            }
            return null;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
        {
            return new ItemStack(world.GetBlock(CodeWithVariant("side", "north")));
        }

        private static BlockEntityFormingMachine GetMachine(IWorldAccessor world, BlockSelection blockSel)
        {
            return blockSel == null ? null : world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityFormingMachine;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (blockSel != null && !world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            return GetMachine(world, blockSel)?.OnInteractStart(byPlayer) ?? base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override bool OnBlockInteractStep(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            return GetMachine(world, blockSel)?.OnInteractStep(byPlayer) ?? false;
        }

        public override void OnBlockInteractStop(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            GetMachine(world, blockSel)?.StopCranking(byPlayer);
        }

        public override bool OnBlockInteractCancel(float secondsUsed, IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, EnumItemUseCancelReason cancelReason)
        {
            GetMachine(world, blockSel)?.StopCranking(byPlayer);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            var help = new List<WorldInteraction>
            {
                new() { ActionLangCode = "smithingexpansion:help-put", MouseButton = EnumMouseButton.Right },
                new() { ActionLangCode = "smithingexpansion:help-putall", MouseButton = EnumMouseButton.Right, HotKeyCode = "ctrl" },
                new() { ActionLangCode = "smithingexpansion:help-take", MouseButton = EnumMouseButton.Right, RequireFreeHand = true }
            };
            if (GetMachine(world, selection)?.HasChoice == true)
            {
                help.Add(new() { ActionLangCode = "smithingexpansion:help-profile", MouseButton = EnumMouseButton.Right, HotKeyCode = "shift", RequireFreeHand = true });
            }
            if (HandSpeed > 0) help.Add(new() { ActionLangCode = "smithingexpansion:help-crank", MouseButton = EnumMouseButton.Right, RequireFreeHand = true });
            return help.ToArray().Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }
    }
}

using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent.Mechanics;

namespace SawmillRebuild
{
    /// <summary>The variant "side" is the front, where the planks come out. The axle joins on the two sides next to it.</summary>
    public class BlockSawmill : BlockMPBase
    {
        public BlockFacing Front { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            Front = BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;
            base.OnLoaded(api);
        }

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock)
        {
            return face.IsHorizontal && face.Axis != Front.Axis;
        }

        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }

        /// <summary>The first side with an axle, or another moving part, that fits. Null if there is none.</summary>
        public static BlockFacing FindAxle(IWorldAccessor world, BlockPos pos, BlockMPBase forBlock, System.Func<BlockFacing, bool> sideAllowed = null)
        {
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                if (sideAllowed?.Invoke(face) == false) continue;
                BlockPos npos = pos.AddCopy(face);
                if (world.BlockAccessor.GetBlock(npos) is IMechanicalPowerBlock part && part.HasMechPowerConnectorAt(world, npos, face.Opposite, forBlock)) return face;
            }
            return null;
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            // Front towards the player, unless that would leave the axle without a side to join.
            // SuggestedHVOrientation says which way the player looks, so the front is the other way.
            BlockFacing front = SuggestedHVOrientation(byPlayer, blockSel)[0].Opposite;
            BlockFacing axle = FindAxle(world, blockSel.Position, this);
            if (axle != null && axle.Axis == front.Axis)
            {
                double dx = byPlayer.Entity.Pos.X - blockSel.Position.X - 0.5, dz = byPlayer.Entity.Pos.Z - blockSel.Position.Z - 0.5;
                front = axle.Axis == EnumAxis.X ? (dz < 0 ? BlockFacing.NORTH : BlockFacing.SOUTH) : (dx < 0 ? BlockFacing.WEST : BlockFacing.EAST);
            }

            if (world.GetBlock(CodeWithVariant("side", front.Code)) is not BlockSawmill block) return false;
            if (!block.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;

            foreach (BlockFacing side in new[] { front.GetCW(), front.GetCCW() }) block.tryConnect(world, byPlayer, blockSel.Position, side);
            return true;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => new(world.GetBlock(CodeWithVariant("side", "north")));

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[] { new WorldInteraction { ActionLangCode = "sawmillrebuild:help-open", MouseButton = EnumMouseButton.Right } }
                .Append(base.GetPlacedBlockInteractionHelp(world, selection, forPlayer));
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }
    }

    /// <summary>Takes power from the axle, passes it on to the other side, and draws the shaft inside the mill.</summary>
    public class BEBehaviorSawmillPower : BEBehaviorMPConsumer
    {
        public BEBehaviorSawmillPower(BlockEntity blockentity) : base(blockentity) { }

        EnumAxis shaftAxis => (Block as BlockSawmill)?.Front.Axis == EnumAxis.Z ? EnumAxis.X : EnumAxis.Z;

        protected override CompositeShape GetShape() => new()
        {
            Base = new AssetLocation("sawmillrebuild", "block/shaft"),
            rotateY = shaftAxis == EnumAxis.X ? 0 : 90
        };

        public override void Initialize(ICoreAPI api, Vintagestory.API.Datastructures.JsonObject properties)
        {
            base.Initialize(api, properties);
            // The same as the game's axles, so the shaft turns along with them.
            AxisSign = shaftAxis == EnumAxis.X ? new[] { -1, 0, 0 } : new[] { 0, 0, -1 };
            Resistance = Block.Attributes["idleResistance"].AsFloat(0.01f);
        }

        public void SetSawing(bool sawing)
        {
            Resistance = Block.Attributes[sawing ? "sawingResistance" : "idleResistance"].AsFloat(sawing ? 0.12f : 0.01f);
        }
    }
}

using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent.Mechanics;

namespace TechWeb
{
    /// <summary>An axle-driven machine that steadies time around it. Axles join on the two sides across from "side".</summary>
    public class BlockStabilityEngine : BlockMPBase
    {
        BlockFacing Front => BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock) =>
            face.IsHorizontal && face.Axis != Front.Axis;

        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;

            // Faces the player, unless an axle next to it asks for a quarter turn
            BlockFacing front = SuggestedHVOrientation(byPlayer, blockSel)[0];
            BlockFacing axle = FindAxle(world, blockSel.Position);
            if (axle != null && axle.Axis == front.Axis) front = front.GetCW();

            Block oriented = world.GetBlock(CodeWithVariant("side", front.Code));
            if (oriented == null || !oriented.DoPlaceBlock(world, byPlayer, blockSel, itemstack)) return false;
            if (axle != null) ((BlockMPBase)oriented).tryConnect(world, byPlayer, blockSel.Position, axle);
            return true;
        }

        BlockFacing FindAxle(IWorldAccessor world, BlockPos pos)
        {
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                BlockPos beside = pos.AddCopy(face);
                if (world.BlockAccessor.GetBlock(beside) is IMechanicalPowerBlock block && block.HasMechPowerConnectorAt(world, beside, face.Opposite, this)) return face;
            }
            return null;
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos) => new(world.GetBlock(CodeWithVariant("side", "north")));
    }

    public class BEBehaviorMPStabilityEngine : BEBehaviorMPConsumer
    {
        CompositeShape rotorShape;

        public BEBehaviorMPStabilityEngine(BlockEntity blockentity) : base(blockentity) { }

        bool AxleAlongX => BlockFacing.FromCode(Block.Variant["side"])?.Axis == EnumAxis.Z;

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);
            // Same signs as the vanilla axles, so the rotor turns with the axle it is joined to
            AxisSign = AxleAlongX ? new[] { -1, 0, 0 } : new[] { 0, 0, -1 };
            Shape = GetShape();
        }

        // One instance: assigning a different one re-registers the machine with the renderer on every sync
        protected override CompositeShape GetShape() => rotorShape ??= new CompositeShape
        {
            Base = new AssetLocation("techweb:shapes/block/stabilityengine-rotor.json"),
            rotateY = AxleAlongX ? 0 : 90
        };
    }

    public class BlockEntityStabilityEngine : BlockEntityField
    {
        BEBehaviorMPStabilityEngine mech;
        float fullSpeed;
        volatile float strength;

        public override float Strength => strength;

        public override void Initialize(ICoreAPI api)
        {
            mech = GetBehavior<BEBehaviorMPStabilityEngine>();
            fullSpeed = Block.Attributes?["fullSpeed"].AsFloat(0.4f) ?? 0.4f;
            base.Initialize(api);
            RegisterGameTickListener(_ => strength = GameMath.Clamp((mech?.TrueSpeed ?? 0) / fullSpeed, 0, 1), 1000);
        }

        /// <summary>The still parts only; the rotor is drawn by the mechanical power renderer.</summary>
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            base.OnTesselation(mesher, tesselator);
            MeshData frame = ObjectCacheUtil.GetOrCreate(Api, "techweb-engine-frame-" + Block.Variant["side"], () =>
            {
                Shape shape = Shape.TryGet(Api, "techweb:shapes/block/stabilityengine-frame.json");
                tesselator.TesselateShape(Block, shape, out MeshData mesh, new Vec3f(0, Block.Shape.rotateY, 0));
                return mesh;
            });
            mesher.AddMeshData(frame);
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            int percent = (int)Math.Round(strength * 100);
            dsc.AppendLine(percent == 0 ? Lang.Get("techweb:engine-still") : Lang.Get("techweb:engine-running", percent, (int)Props.StabilityRadius));
        }
    }
}

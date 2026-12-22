using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace Sawmill
{
    /// <summary>
    /// The mill's place in the mechanical network. The axle runs across the feed direction, and the
    /// mill only loads the network fully while it is cutting.
    /// </summary>
    public class BEBehaviorMPSawmill : BEBehaviorMPConsumer
    {
        private float idleResistance;
        private CompositeShape crankShape;

        public BEBehaviorMPSawmill(BlockEntity blockentity) : base(blockentity) { }

        /// <summary>North and south mills have their axle along X, east and west ones along Z.</summary>
        private bool AxleAlongX => BlockFacing.FromCode(Block.Variant["side"])?.Axis == EnumAxis.Z;

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);

            idleResistance = properties["idleResistance"].AsFloat(0.02f);
            // Same signs as the vanilla axles, so the cranks turn with the axle they are joined to.
            AxisSign = AxleAlongX ? new[] { -1, 0, 0 } : new[] { 0, 0, -1 };
            Shape = GetShape();
        }

        protected override CompositeShape GetShape()
        {
            // One instance: assigning a different one re-registers the mill with the renderer on every sync.
            return crankShape ??= new CompositeShape
            {
                Base = new AssetLocation("sawmill:shapes/block/sawmill-crank.json"),
                rotateY = AxleAlongX ? 0 : 90
            };
        }

        public override float GetResistance()
        {
            return Blockentity is BlockEntitySawmill { IsCutting: true } ? Resistance : idleResistance;
        }
    }
}

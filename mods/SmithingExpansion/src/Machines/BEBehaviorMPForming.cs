using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace SmithingExpansion
{
    /// <summary>
    /// A forming machine's place in the mechanical network. The axle runs across the feed direction, and the
    /// machine only loads the network fully while it is working something.
    /// </summary>
    public class BEBehaviorMPForming : BEBehaviorMPConsumer
    {
        private float idleResistance;
        private CompositeShape axleShape;

        public BEBehaviorMPForming(BlockEntity blockentity) : base(blockentity) { }

        /// <summary>North and south machines have their axle along X, east and west ones along Z.</summary>
        private bool AxleAlongX => BlockFacing.FromCode(Block.Variant["side"])?.Axis == EnumAxis.Z;

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);

            idleResistance = properties["idleResistance"].AsFloat(0.02f);
            // Same signs as the vanilla axles, so the stubs turn with the axle they are joined to.
            AxisSign = AxleAlongX ? new[] { -1, 0, 0 } : new[] { 0, 0, -1 };
            Shape = GetShape();
        }

        protected override CompositeShape GetShape()
        {
            // One instance: assigning a different one re-registers the machine with the renderer on every sync.
            return axleShape ??= new CompositeShape
            {
                Base = new AssetLocation("smithingexpansion:shapes/block/machine-axle.json"),
                rotateY = AxleAlongX ? 0 : 90
            };
        }

        public override float GetResistance()
        {
            return Blockentity is BlockEntityFormingMachine { IsWorking: true } ? Resistance : idleResistance;
        }
    }
}

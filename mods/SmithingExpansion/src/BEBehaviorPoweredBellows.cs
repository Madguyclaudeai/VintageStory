using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace SmithingExpansion
{
    /// <summary>
    /// Vanilla's large bellows moves with the axle arm below and behind it, but blows no air. This adds the air.
    /// </summary>
    public class BEBehaviorPoweredBellows : BlockEntityBehavior
    {
        private const float MinSpeed = 0.01f;

        private static readonly AccessTools.FieldRef<BlockEntityBloomery, double> burningUntil =
            AccessTools.FieldRefAccess<BlockEntityBloomery, double>("burningUntilTotalDays");

        private double lastTotalDays;

        public BEBehaviorPoweredBellows(BlockEntity blockentity) : base(blockentity) { }

        private BlockFacing Facing => BlockFacing.FromCode(Block.Variant["side"]);

        public float Speed
        {
            get
            {
                BlockPos arm = Pos.DownCopy().Add(Facing.Opposite);
                var consumer = Api.World.BlockAccessor.GetBlockEntity(arm)?.GetBehavior<BEBehaviorMPConsumer>();
                return consumer?.TrueSpeed ?? 0;
            }
        }

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);
            lastTotalDays = api.World.Calendar.TotalDays;
            // On both sides: the forge works out its heat on the server and its sparks and glow on the client.
            Blockentity.RegisterGameTickListener(Blow, 250);
        }

        private void Blow(float dt)
        {
            double days = Api.World.Calendar.TotalDays - lastTotalDays;
            lastTotalDays = Api.World.Calendar.TotalDays;

            float speed = Speed;
            if (speed < MinSpeed) return;

            SmithingConfig config = SmithingExpansionModSystem.ConfigFor(Api);
            BlockPos target = Pos.AddCopy(Facing);
            BlockEntity fire = Api.World.BlockAccessor.GetBlockEntity(target);

            if (fire is BlockEntityBloomery { IsBurning: true } bloomery)
            {
                burningUntil(bloomery) -= days * speed * config.BellowsBloomerySpeedup;
                return;
            }
            Api.World.BlockAccessor.GetBlock(target).GetInterface<IBellowsAirReceiver>(Api.World, target)
                ?.BlowAirInto(Api.World, target, config.BellowsAirPerSecond * speed * dt, Facing);
        }
    }
}

using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace SmithingExpansion
{
    /// <summary>
    /// The game's large bellows blow air into a forge by themselves, but do nothing for a bloomery. This makes it burn faster.
    /// </summary>
    public class BEBehaviorPoweredBellows : BlockEntityBehavior
    {
        private const float MinSpeed = 0.01f;

        private static readonly AccessTools.FieldRef<BlockEntityBloomery, double> burningUntil =
            AccessTools.FieldRefAccess<BlockEntityBloomery, double>("burningUntilTotalDays");

        private double lastTotalDays;

        public BEBehaviorPoweredBellows(BlockEntity blockentity) : base(blockentity) { }

        private BlockFacing Facing => BlockFacing.FromCode(Block.Variant["side"]);

        /// <summary>How fast the axle arm at the other end of the linkage turns.</summary>
        public float Speed
        {
            get
            {
                if (Blockentity is not ILinkageEndpoint endpoint) return 0;
                var drive = Api.ModLoader.GetModSystem<ModSystemLinkage>().GetConnectedEndpoint(endpoint) as ILinkageProducer;
                return drive?.Network == null ? 0 : Math.Abs(drive.LinkageSpeed);
            }
        }

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);
            lastTotalDays = api.World.Calendar.TotalDays;
            if (api.Side == EnumAppSide.Server) Blockentity.RegisterGameTickListener(Blow, 250);
        }

        private void Blow(float dt)
        {
            double days = Api.World.Calendar.TotalDays - lastTotalDays;
            lastTotalDays = Api.World.Calendar.TotalDays;

            float speed = Speed;
            if (speed < MinSpeed) return;

            if (Api.World.BlockAccessor.GetBlockEntity(Pos.AddCopy(Facing)) is BlockEntityBloomery { IsBurning: true } bloomery)
            {
                burningUntil(bloomery) -= days * speed * SmithingExpansionModSystem.ConfigFor(Api).BellowsBloomerySpeedup;
            }
        }
    }
}

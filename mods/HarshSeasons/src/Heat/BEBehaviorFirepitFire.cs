using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>Lets a vanilla firepit warm its room a little, and smoke it out if it has no chimney.</summary>
    public class BEBehaviorFirepitFire : BlockEntityBehavior, IRoomFire
    {
        private RoomHeatSystem heat;

        private BlockEntityFirepit Firepit => Blockentity as BlockEntityFirepit;

        BlockPos IRoomFire.Pos => Blockentity.Pos;
        public BlockPos RoomPos => Blockentity.Pos;
        public bool Burning => Firepit?.IsBurning == true;
        public float HeatPower => 1000f;
        public float SmokePower => heat.Config.FirepitsSmoke ? 25f : 0f;
        public bool BurnsWhileAway => false;

        public BEBehaviorFirepitFire(BlockEntity blockentity) : base(blockentity)
        {
        }

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            base.Initialize(api, properties);
            if (api.Side != EnumAppSide.Server) return;
            heat = api.ModLoader.GetModSystem<RoomHeatSystem>();
            heat.AddFire(this);
        }

        /// <summary>The firepit burns its own fuel.</summary>
        public void Burn(double hours, float intensity)
        {
        }

        /// <summary>The same as pouring a lot of water on it.</summary>
        public void PutOut() => Firepit?.CoolNow(1000f, null);

        public override void OnBlockRemoved()
        {
            heat?.RemoveFire(this);
            base.OnBlockRemoved();
        }

        public override void OnBlockUnloaded()
        {
            heat?.RemoveFire(this);
            base.OnBlockUnloaded();
        }
    }
}

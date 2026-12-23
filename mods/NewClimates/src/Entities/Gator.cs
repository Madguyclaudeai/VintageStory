using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace NewClimates.Entities
{
    /// <summary>Lying still it passes for a fallen log, also in the name shown when looked at.</summary>
    public class EntityGator : EntityAgent
    {
        public const string LieAnimation = "lie";

        bool Disguised => Alive && AnimManager != null && AnimManager.IsAnimationActive(LieAnimation);

        public override string GetName() => Disguised ? Lang.Get("newclimates:gator-disguise") : base.GetName();
        public override string GetInfoText() => Disguised ? "" : base.GetInfoText();
    }

    /// <summary>
    /// Lies still, on land or in the water, until the time is up, something hurts it or a task with a higher priority
    /// (an attack on whoever comes too close) takes over. The game's own idle task refuses to start in water.
    /// </summary>
    public class AiTaskLieInWait : AiTaskBase
    {
        readonly int minMs, maxMs;
        long until;
        bool hurt;

        public AiTaskLieInWait(EntityAgent entity, JsonObject taskConfig, JsonObject aiConfig) : base(entity, taskConfig, aiConfig)
        {
            minMs = taskConfig["minduration"].AsInt(20000);
            maxMs = taskConfig["maxduration"].AsInt(90000);
        }

        public override bool ShouldExecute()
            => cooldownUntilMs < entity.World.ElapsedMilliseconds && entity.World.Rand.NextDouble() < 0.1 && PreconditionsSatisfied();

        public override void StartExecute()
        {
            base.StartExecute();
            until = entity.World.ElapsedMilliseconds + minMs + entity.World.Rand.Next(System.Math.Max(1, maxMs - minMs));
            hurt = false;
            entity.Controls.StopAllMovement();
        }

        public override bool ContinueExecute(float dt) => !hurt && entity.World.ElapsedMilliseconds < until;

        public override void OnEntityHurt(DamageSource source, float damage) => hurt = true;
    }
}

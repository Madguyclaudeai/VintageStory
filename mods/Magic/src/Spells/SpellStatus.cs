using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Magic.Spells
{
    /// <summary>What a spell leaves on a creature or player for a while.</summary>
    public enum StatusKind { Slowed, StoneSkin, Swift, FireMantle, FrostMantle, Veiled, Blessed }

    /// <summary>Keeps track of lasting effects and ends them. Nothing is saved: after a restart everybody is back to normal.</summary>
    public class SpellStatus : ModSystem
    {
        const string StatCode = "magicspell";

        class Active
        {
            public Entity Entity;
            public StatusKind Kind;
            public float Strength;
            public long EndsMs;
        }

        /// <summary>Speed factors of slowed creatures. Read from the game's physics threads.</summary>
        static readonly ConcurrentDictionary<long, float> slowed = new ConcurrentDictionary<long, float>();

        ICoreServerAPI sapi;
        Harmony harmony;
        readonly Dictionary<(long, StatusKind), Active> active = new Dictionary<(long, StatusKind), Active>();
        readonly HashSet<long> guarded = new HashSet<long>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.RegisterGameTickListener(_ => Expire(), 250);
            api.Event.OnEntityDespawn += (entity, reason) => Forget(entity);
            // Creatures have no speed stat, only players do.
            harmony = new Harmony(Mod.Info.ModID);
            harmony.Patch(AccessTools.Method(typeof(EntityAgent), nameof(EntityAgent.GetWalkSpeedMultiplier)), postfix: new HarmonyMethod(typeof(SpellStatus), nameof(SlowDown)));
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(harmony.Id);
            slowed.Clear();
        }

        static void SlowDown(EntityAgent __instance, ref double __result)
        {
            if (!slowed.IsEmpty && slowed.TryGetValue(__instance.EntityId, out float factor)) __result *= factor;
        }

        public bool Has(Entity entity, StatusKind kind) => active.ContainsKey((entity.EntityId, kind));

        /// <summary>Puts an effect on somebody. The same effect again starts over, it doesn't add up.</summary>
        public void Apply(Entity entity, StatusKind kind, float strength, double seconds)
        {
            var status = new Active { Entity = entity, Kind = kind, Strength = strength, EndsMs = sapi.World.ElapsedMilliseconds + (long)(seconds * 1000) };
            active[(entity.EntityId, kind)] = status;
            switch (kind)
            {
                case StatusKind.Slowed:
                    if (entity is EntityPlayer) entity.Stats.Set("walkspeed", StatCode + "slow", -strength, false);
                    else slowed[entity.EntityId] = 1 - strength;
                    break;
                case StatusKind.Swift:
                    entity.Stats.Set("walkspeed", StatCode, strength, false);
                    entity.Stats.Set("jumpHeightMul", StatCode, strength, false);
                    entity.Stats.Set("fallDamageFactor", StatCode, -Math.Min(0.8f, 1.5f * strength), false);
                    break;
                case StatusKind.Veiled:
                    entity.Stats.Set("animalSeekingRange", StatCode, -strength, false);
                    break;
                case StatusKind.Blessed:
                    entity.Stats.Set("magicRecharge", StatCode, strength, false);
                    break;
                default:
                    Guard(entity);
                    break;
            }
        }

        void End(Active status)
        {
            active.Remove((status.Entity.EntityId, status.Kind));
            var stats = status.Entity.Stats;
            switch (status.Kind)
            {
                case StatusKind.Slowed:
                    if (status.Entity is EntityPlayer) stats.Remove("walkspeed", StatCode + "slow"); else slowed.TryRemove(status.Entity.EntityId, out _);
                    break;
                case StatusKind.Swift:
                    foreach (string stat in new[] { "walkspeed", "jumpHeightMul", "fallDamageFactor" }) stats.Remove(stat, StatCode);
                    break;
                case StatusKind.Veiled:
                    stats.Remove("animalSeekingRange", StatCode);
                    break;
                case StatusKind.Blessed:
                    stats.Remove("magicRecharge", StatCode);
                    break;
            }
        }

        void Expire()
        {
            if (active.Count == 0) return;
            long now = sapi.World.ElapsedMilliseconds;
            foreach (var status in active.Values.Where(s => s.EndsMs <= now || !s.Entity.Alive).ToList()) End(status);
        }

        void Forget(Entity entity)
        {
            guarded.Remove(entity.EntityId);
            if (active.Count == 0) return;
            foreach (var status in active.Values.Where(s => s.Entity.EntityId == entity.EntityId).ToList()) End(status);
        }

        /// <summary>Listens to the damage an entity takes, once for as long as it is loaded.</summary>
        void Guard(Entity entity)
        {
            var health = entity.GetBehavior<EntityBehaviorHealth>();
            if (health == null || !guarded.Add(entity.EntityId)) return;
            health.onDamaged += (damage, source) => OnDamaged(entity, damage, source);
        }

        float OnDamaged(Entity entity, float damage, DamageSource source)
        {
            var attacker = source.GetCauseEntity();
            if (attacker == null || attacker == entity || source.Type == EnumDamageType.Heal || damage <= 0) return damage;
            bool close = attacker.Pos.DistanceTo(entity.Pos) < 5;
            if (close && active.TryGetValue((entity.EntityId, StatusKind.FrostMantle), out var frost) && attacker is EntityAgent) Apply(attacker, StatusKind.Slowed, frost.Strength, 6);
            if (close && active.ContainsKey((entity.EntityId, StatusKind.FireMantle)) && SpellCasting.MayHarm(sapi, entity, attacker)) attacker.Ignite();
            return active.TryGetValue((entity.EntityId, StatusKind.StoneSkin), out var stone) ? damage * (1 - stone.Strength) : damage;
        }
    }
}

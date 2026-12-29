using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using Magic.Ley;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Magic.Alchemy
{
    /// <summary>
    /// Keeps potions working in those who drank them, also after they leave and come back. One ordinary potion and one clear
    /// one can work at a time.
    /// </summary>
    public class PotionKeeper : ModSystem
    {
        public const string Tree = "magicpotions";
        const string StatCode = "magicpotion", LeftKey = "left";
        const double ShareRadius = 10;
        /// <summary>Healing would be too much over the full time.</summary>
        const double LifeShare = 1 / 3.0;
        static readonly string[] slots = { "main", "clear" };

        ICoreServerAPI sapi;
        MagicModSystem magic;
        readonly Dictionary<long, Entity> drinkers = new Dictionary<long, Entity>();
        readonly HashSet<long> guarded = new HashSet<long>();
        /// <summary>Strength of each aspect in each drinker. Damage may come from other threads.</summary>
        readonly ConcurrentDictionary<long, float[]> powers = new ConcurrentDictionary<long, float[]>();
        int ticks;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            magic = api.ModLoader.GetModSystem<MagicModSystem>();
            api.Event.PlayerNowPlaying += player => Resume(player.Entity);
            api.Event.PlayerDisconnect += player => { if (player.Entity != null) Forget(player.Entity); };
            api.Event.RegisterGameTickListener(_ => Tick(1), 1000);
        }

        public override void StartClientSide(ICoreClientAPI api) => api.Event.RegisterRenderer(new NightSight(api), EnumRenderStage.Before, "magic-nightsight");

        /// <summary>How strongly an aspect works in somebody, 0 if not at all. Both sides.</summary>
        public static float Power(Entity entity, int aspect)
        {
            float best = 0;
            foreach (string slot in slots)
            {
                var tree = entity?.WatchedAttributes.GetTreeAttribute(Tree)?.GetTreeAttribute(slot);
                if (tree == null) continue;
                var potion = PotionDesign.Read(tree);
                if (potion.Effects.Contains(aspect)) best = Math.Max(best, potion.Strength);
            }
            return best;
        }

        public double SecondsLeft(Entity entity, bool clear) => entity.WatchedAttributes.GetTreeAttribute(Tree)?.GetTreeAttribute(slots[clear ? 1 : 0])?.GetDouble(LeftKey) ?? 0;

        /// <summary>Drinks a potion. A shared one also works in everybody close by who has none yet.</summary>
        public void Drink(Entity entity, PotionDesign potion)
        {
            if (potion.Effects.Length == 0) return;
            Begin(entity, potion);
            if (!potion.Has(Trait.Shared)) return;
            foreach (var other in sapi.World.GetEntitiesAround(entity.Pos.XYZ, (float)ShareRadius, (float)ShareRadius, e => e is EntityPlayer && e != entity && e.Alive))
                if (SecondsLeft(other, potion.Has(Trait.Clear)) <= 0) Begin(other, potion);
        }

        void Begin(Entity entity, PotionDesign potion)
        {
            var tree = entity.WatchedAttributes.GetOrAddTreeAttribute(Tree);
            var slot = new TreeAttribute();
            potion.Write(slot);
            slot.SetDouble(LeftKey, potion.Seconds(magic.Config));
            tree[slots[potion.Has(Trait.Clear) ? 1 : 0]] = slot;
            entity.WatchedAttributes.MarkPathDirty(Tree);
            Resume(entity);
            Tell(entity, "magic:potion-begins", potion);
        }

        void Tell(Entity entity, string code, PotionDesign potion)
        {
            if ((entity as EntityPlayer)?.Player is IServerPlayer player)
                player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, code, potion.Name(player.LanguageCode)), EnumChatType.Notification);
        }

        void Resume(Entity entity)
        {
            if (entity.WatchedAttributes.GetTreeAttribute(Tree) == null) return;
            drinkers[entity.EntityId] = entity;
            Refresh(entity);
        }

        void Forget(Entity entity)
        {
            drinkers.Remove(entity.EntityId);
            powers.TryRemove(entity.EntityId, out _);
            guarded.Remove(entity.EntityId);
        }

        /// <summary>Lets time pass for everybody who drank something.</summary>
        public void Tick(double seconds)
        {
            if (drinkers.Count == 0) return;
            ticks++;
            foreach (var entity in drinkers.Values.ToList())
            {
                var tree = entity.WatchedAttributes.GetTreeAttribute(Tree);
                bool changed = false;
                foreach (string code in slots)
                {
                    var slot = tree?.GetTreeAttribute(code);
                    if (slot == null) continue;
                    double left = slot.GetDouble(LeftKey) - seconds;
                    slot.SetDouble(LeftKey, left);
                    if (left > 0 && entity.Alive) continue;
                    tree.RemoveAttribute(code);
                    changed = true;
                    if (entity.Alive) Tell(entity, "magic:potion-ends", PotionDesign.Read(slot));
                }
                if (changed)
                {
                    entity.WatchedAttributes.MarkPathDirty(Tree);
                    Refresh(entity);
                }
                if (powers.TryGetValue(entity.EntityId, out var power)) Work(entity, power);
                if (slots.All(s => tree?.GetTreeAttribute(s) == null))
                {
                    drinkers.Remove(entity.EntityId);
                    powers.TryRemove(entity.EntityId, out _);
                }
            }
        }

        /// <summary>Sets the player stats to what is in the blood now.</summary>
        void Refresh(Entity entity)
        {
            var power = Enumerable.Range(0, Aspects.Count).Select(a => Power(entity, a)).ToArray();
            powers[entity.EntityId] = power;
            float Of(string aspect) => power[Aspects.IndexOf(aspect)];
            void Stat(string stat, float value) { if (value == 0) entity.Stats.Remove(stat, StatCode); else entity.Stats.Set(stat, StatCode, value, false); }
            Stat("walkspeed", 0.15f * Of("air"));
            Stat("jumpHeightMul", 0.3f * Of("air"));
            Stat("fallDamageFactor", -0.4f * Of("air"));
            Stat("hungerrate", -0.3f * Of("frost"));
            Stat("animalSeekingRange", -0.4f * Of("shadow"));

            var health = entity.GetBehavior<EntityBehaviorHealth>();
            if (health != null && guarded.Add(entity.EntityId)) health.onDamaged += (damage, source) => Soften(entity, damage, source);
        }

        float Soften(Entity entity, float damage, DamageSource source)
        {
            if (damage <= 0 || source.Type == EnumDamageType.Heal || !powers.TryGetValue(entity.EntityId, out var power)) return damage;
            if (source.Type == EnumDamageType.Fire) damage *= 1 - 0.4f * power[Aspects.IndexOf("fire")];
            if (source.GetCauseEntity() is Entity attacker && attacker != entity) damage *= 1 - 0.25f * power[Aspects.IndexOf("earth")];
            return damage;
        }

        void Work(Entity entity, float[] power)
        {
            float warm = power[Aspects.IndexOf("fire")], gills = power[Aspects.IndexOf("water")], life = power[Aspects.IndexOf("life")];
            if (warm > 0 && entity.GetBehavior<EntityBehaviorBodyTemperature>() is EntityBehaviorBodyTemperature body)
            {
                body.CurBodyTemperature = Math.Max(body.CurBodyTemperature, body.NormalBodyTemperature);
                if (body.Wetness > 0) body.Wetness = Math.Max(0, body.Wetness - 0.02f * warm);
            }
            if (gills > 0 && entity.GetBehavior<EntityBehaviorBreathe>() is EntityBehaviorBreathe breath) breath.Oxygen = breath.MaxOxygen;
            if (life > 0 && ticks % 5 == 0) entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, Type = EnumDamageType.Heal }, (float)(life * LifeShare));
        }

        /// <summary>Lets the player see in the dark.</summary>
        class NightSight : IRenderer
        {
            readonly ICoreClientAPI capi;
            static readonly int light = Aspects.IndexOf("light");

            public NightSight(ICoreClientAPI capi) { this.capi = capi; }

            /// <summary>After the game's night vision mask, which sets the value every frame.</summary>
            public double RenderOrder => 0.5;
            public int RenderRange => 1;

            public void OnRenderFrame(float deltaTime, EnumRenderStage stage)
            {
                float power = Power(capi.World.Player?.Entity, light);
                if (power > 0) capi.Render.ShaderUniforms.NightVisionStrength = Math.Max(capi.Render.ShaderUniforms.NightVisionStrength, GameMath.Clamp(0.5f * power, 0, 0.8f));
            }

            public void Dispose() { }
        }
    }
}

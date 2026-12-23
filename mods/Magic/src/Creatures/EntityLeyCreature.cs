using System;
using System.Collections.Generic;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Magic.Creatures
{
    /// <summary>
    /// A creature of a nexus, or its guardian. The nexus brings it out when somebody comes near and takes it back when they leave,
    /// so it is never saved with the land.
    /// </summary>
    public class EntityLeyCreature : EntityAgent
    {
        const long GrudgeMs = 45000;

        GuardianKeeper keeper;
        readonly Dictionary<long, long> grudges = new Dictionary<long, long>();

        /// <summary>The nexus it belongs to; null for one placed by hand.</summary>
        public Nexus Home;

        public bool IsGuardian => Properties.Attributes?["guardian"].AsBool() == true;
        public int Aspect => Aspects.IndexOf(Code.Path.Substring(Code.Path.LastIndexOf('-') + 1));
        /// <summary>Guardians of stronger nexuses hit harder.</summary>
        public float DamageFactor => Home == null || !IsGuardian ? 1 : Home.Tier == NexusTier.Major ? 1 : Home.Tier == NexusTier.Great ? 1.35f : 1.8f;

        public override bool StoreWithChunk => false;

        public override void Initialize(EntityProperties properties, ICoreAPI api, long InChunkIndex3d)
        {
            base.Initialize(properties, api, InChunkIndex3d);
            if (api.Side == EnumAppSide.Server) keeper = api.ModLoader.GetModSystem<GuardianKeeper>();
        }

        /// <summary>Whether it attacks somebody on sight.</summary>
        public bool Fights(Entity target)
        {
            if (!(target is EntityAgent) || !target.Alive || target.EntityId == EntityId || target is EntityLeyCreature) return false;
            // A guardian doesn't leave its nexus to chase somebody.
            if (Home != null && target.Pos.HorDistanceTo(new Vec3d(Home.X, 0, Home.Z)) > Home.Radius * 1.4 + 12) return false;
            if (IsGuardian && keeper != null && Home != null)
            {
                var verdict = keeper.Opinion(Home, target);
                if (verdict.HasValue) return verdict.Value;
            }
            else if (IsGuardian && target is EntityPlayer) return true;
            return HasGrudge(target);
        }

        public bool HasGrudge(Entity target) => grudges.TryGetValue(target.EntityId, out long until) && until > World.ElapsedMilliseconds;

        public void Forgive() => grudges.Clear();

        public override void OnHurt(DamageSource dmgSource, float damage)
        {
            base.OnHurt(dmgSource, damage);
            var by = dmgSource.GetCauseEntity();
            if (by != null && by != this && damage > 0 && dmgSource.Type != EnumDamageType.Heal) grudges[by.EntityId] = World.ElapsedMilliseconds + GrudgeMs;
        }

        public override void OnInteract(EntityAgent byEntity, ItemSlot slot, Vec3d hitPosition, EnumInteractMode mode)
        {
            if (mode == EnumInteractMode.Interact && Alive && IsGuardian && slot?.Itemstack?.Collectible.Code.Domain == "magic" && slot.Itemstack.Collectible.Code.PathStartsWith("refinedcrystal-"))
            {
                if (Home != null && (byEntity as EntityPlayer)?.Player is Vintagestory.API.Server.IServerPlayer player) keeper.Offer(this, player, slot);
                return;
            }
            base.OnInteract(byEntity, slot, hitPosition, mode);
        }

        public override ItemStack[] GetDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer)
        {
            var drops = new List<ItemStack>();
            void Add(string code, int amount)
            {
                var item = world.GetItem(new AssetLocation("magic:" + code));
                if (item != null && amount > 0) drops.Add(new ItemStack(item, amount));
            }
            string aspect = Aspects.Codes[Math.Max(0, Aspect)];
            if (!IsGuardian) Add("leyshard-" + aspect, 1 + world.Rand.Next(3));
            else
            {
                Add("guardiancore-" + aspect, 1);
                int tier = Home == null ? 1 : (int)Home.Tier;
                foreach (int a in Home?.Aspects ?? new[] { Aspect }) Add("refinedcrystal-" + Aspects.Codes[a], 1 + tier + world.Rand.Next(2));
            }
            return drops.ToArray();
        }

        public override void Die(EnumDespawnReason reason = EnumDespawnReason.Death, DamageSource damageSourceForDeath = null)
        {
            bool was = Alive;
            base.Die(reason, damageSourceForDeath);
            if (was && Api?.Side == EnumAppSide.Server && IsGuardian && Home != null) keeper?.GuardianGone(this, reason == EnumDespawnReason.Death, damageSourceForDeath?.GetCauseEntity());
        }

        public override string GetInfoText()
        {
            string text = base.GetInfoText();
            string mood = WatchedAttributes.GetString("magicMood");
            return string.IsNullOrEmpty(mood) ? text : text + "\n" + Vintagestory.API.Config.Lang.Get("magic:mood-" + mood);
        }
    }

    /// <summary>The game's own melee attack, but only at those the creature has something against.</summary>
    public class AiTaskLeyMelee : AiTaskMeleeAttack
    {
        readonly EntityLeyCreature own;
        readonly float baseDamage;

        public AiTaskLeyMelee(EntityAgent entity, Vintagestory.API.Datastructures.JsonObject task, Vintagestory.API.Datastructures.JsonObject ai) : base(entity, task, ai)
        {
            own = entity as EntityLeyCreature;
            baseDamage = damage;
        }

        public override bool IsTargetableEntity(Entity e, float range) => LeySenses.Senses(own, e, range);
        public override bool IsTargetableEntityNoTagsAll(Entity e, float range) => LeySenses.Senses(own, e, range);
        protected override bool ShouldRetaliateForRange(float range) => attackedByEntity != null && LeySenses.Senses(own, attackedByEntity, range);

        public override void StartExecute()
        {
            damage = baseDamage * (own?.DamageFactor ?? 1);
            base.StartExecute();
        }
    }

    /// <summary>The same for walking up to them.</summary>
    public class AiTaskLeySeek : AiTaskSeekEntity
    {
        readonly EntityLeyCreature own;

        public AiTaskLeySeek(EntityAgent entity, Vintagestory.API.Datastructures.JsonObject task, Vintagestory.API.Datastructures.JsonObject ai) : base(entity, task, ai) { own = entity as EntityLeyCreature; }

        public override bool IsTargetableEntity(Entity e, float range) => LeySenses.Senses(own, e, range) && CanSense(e, range);
        public override bool IsTargetableEntityNoTagsAll(Entity e, float range) => IsTargetableEntity(e, range);
        public override bool CanSensePlayer(EntityPlayer eplr, double range) => LeySenses.Senses(own, eplr, range);
        protected override bool ShouldRetaliateForRange(float range) => attackedByEntity != null && LeySenses.Senses(own, attackedByEntity, range);
        public override bool ContinueExecute(float dt) => targetEntity != null && own?.Fights(targetEntity) == true && base.ContinueExecute(dt);
    }

    static class LeySenses
    {
        public static bool Senses(EntityLeyCreature own, Entity target, double range)
        {
            if (own == null || !own.Fights(target)) return false;
            if (!(target is EntityPlayer player)) return true;
            var mode = player.Player?.WorldData.CurrentGameMode;
            if (mode == EnumGameMode.Creative || mode == EnumGameMode.Spectator) return false;
            string hostility = own.World.Config.GetString("creatureHostility");
            if (hostility == "off" || hostility == "passive" && !own.HasGrudge(target)) return false;
            // Sneaking and a shadow mantle help here too.
            return own.HasGrudge(target) || own.Pos.DistanceTo(player.Pos) < range * player.Stats.GetBlended("animalSeekingRange") * (player.Controls.Sneak ? 0.6 : 1);
        }
    }
}

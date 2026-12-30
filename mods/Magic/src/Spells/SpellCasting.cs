using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Energy;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Magic.Spells
{
    /// <summary>Carries out spells. Server only.</summary>
    public class SpellCasting : ModSystem
    {
        const int MaxTargets = 24;
        /// <summary>Half the opening angle of a cone, as a cosine (35 degrees).</summary>
        const double ConeCos = 0.82;

        static readonly int[] colors =
        {
            ColorUtil.ToRgba(220, 255, 130, 40), ColorUtil.ToRgba(200, 60, 140, 235), ColorUtil.ToRgba(230, 160, 110, 60), ColorUtil.ToRgba(140, 225, 245, 250),
            ColorUtil.ToRgba(220, 140, 220, 245), ColorUtil.ToRgba(220, 90, 215, 110), ColorUtil.ToRgba(230, 255, 235, 150), ColorUtil.ToRgba(230, 110, 60, 170)
        };

        ICoreServerAPI sapi;
        SpellStatus status;
        Block mote;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            status = api.ModLoader.GetModSystem<SpellStatus>();
            api.Event.ServerRunPhase(EnumServerRunPhase.GameReady, () => mote = api.World.GetBlock(new AssetLocation("magic:leymote")));
        }

        /// <summary>Whether one entity may hurt another, by the server's rules on fighting.</summary>
        public static bool MayHarm(ICoreServerAPI sapi, Entity caster, Entity target)
        {
            if (!(caster is EntityPlayer from)) return true;
            if (from.Player == null) return false;
            return target is EntityPlayer ? sapi.Server.Config.AllowPvP && from.Player.HasPrivilege(Privilege.attackplayers) : from.Player.HasPrivilege(Privilege.attackcreatures);
        }

        /// <summary>A wave doesn't tell friend from foe, so it passes over players, folk, and animals raised by hand.</summary>
        static bool Spared(Entity target) => target is EntityPlayer || target is EntityHumanoid && !BlockEntityLeyWard.Repels(target.Properties) || target.WatchedAttributes.GetInt("generation") > 0;

        static bool IsTarget(Entity target) => target is EntityAgent && target.Alive && target.HasBehavior<EntityBehaviorHealth>();

        /// <summary>
        /// Casts a spell. The player is who gets to touch blocks; null for casters without one. Returns how many others were touched.
        /// </summary>
        public int Cast(EntityAgent caster, IPlayer player, SpellDesign spell, Vec3d eye, Vec3d dir)
        {
            dir = dir.Clone().Normalize();
            var touched = new List<Entity>();
            var end = eye.Clone();
            BlockPos ground = null;
            BlockFacing face = null;

            switch (spell.Form)
            {
                case SpellForm.Self:
                    OnSelf(caster, player, spell);
                    Ring(caster.Pos.XYZ, 1.2, spell);
                    break;

                case SpellForm.Bolt:
                    BlockSelection blockSel = null; EntitySelection entitySel = null;
                    // A firepit has no collision box, but a fire bolt has to stop there.
                    bool lights = Aspects.Codes[spell.Effect] == "fire";
                    end = eye.AddCopy(dir.X * spell.Range, dir.Y * spell.Range, dir.Z * spell.Range);
                    sapi.World.RayTraceForSelection(eye, end, ref blockSel, ref entitySel, (pos, block) => IsSolid(block, pos) || lights && block.GetInterface<IIgnitable>(sapi.World, pos) != null, e => e != caster && IsTarget(e));
                    if (entitySel != null) { touched.Add(entitySel.Entity); end = entitySel.Entity.Pos.XYZ.Add(0, entitySel.Entity.SelectionBox.Y2 / 2, 0); }
                    else if (blockSel != null) { ground = blockSel.Position.Copy(); face = blockSel.Face; end = blockSel.Position.ToVec3d().Add(blockSel.HitPosition); }
                    Beam(eye.AddCopy(dir.X, dir.Y - 0.25, dir.Z), end, spell);
                    break;

                default:
                    bool cone = spell.Form == SpellForm.Cone;
                    float r = spell.Range;
                    touched.AddRange(sapi.World.GetEntitiesAround(eye, r + 1, r + 1, e => e != caster && IsTarget(e))
                        .Where(e => InShape(eye, dir, e, r, cone) && !Behind(eye, e))
                        .OrderBy(e => e.Pos.SquareDistanceTo(eye)).Take(MaxTargets));
                    if (cone) Spray(eye, dir, spell); else Ring(caster.Pos.XYZ, r, spell);
                    end = cone ? eye.AddCopy(dir.X * r * 0.6, dir.Y * r * 0.6, dir.Z * r * 0.6) : caster.Pos.XYZ;
                    break;
            }

            bool area = spell.Form == SpellForm.Cone || spell.Form == SpellForm.Burst;
            int count = 0;
            foreach (var target in touched) if (OnOther(caster, target, spell, area)) count++;
            OnPlace(caster, player, spell, end, ground, face);
            sapi.World.PlaySoundAt(new AssetLocation(Aspects.Codes[spell.Effect] == "water" ? "game:sounds/effect/extinguish" : "game:sounds/effect/swoosh"), caster, null, true, 24, 0.7f);
            return count;
        }

        static bool InShape(Vec3d eye, Vec3d dir, Entity target, float range, bool cone)
        {
            var to = target.Pos.XYZ.Add(0, target.SelectionBox.Y2 / 2, 0).Sub(eye);
            double distance = to.Length();
            if (distance > range + 0.5) return false;
            return !cone || distance < 1.2 || (to.X * dir.X + to.Y * dir.Y + to.Z * dir.Z) / distance > ConeCos;
        }

        /// <summary>Walls stop a wave.</summary>
        bool Behind(Vec3d eye, Entity target)
        {
            BlockSelection blockSel = null; EntitySelection entitySel = null;
            sapi.World.RayTraceForSelection(eye, target.Pos.XYZ.Add(0, target.SelectionBox.Y2 * 0.7, 0), ref blockSel, ref entitySel, (pos, block) => IsSolid(block, pos), _ => false);
            return blockSel != null;
        }

        bool IsSolid(Block block, BlockPos pos) => block.GetCollisionBoxes(sapi.World.BlockAccessor, pos)?.Length > 0;

        void OnSelf(EntityAgent caster, IPlayer player, SpellDesign spell)
        {
            float s = spell.Strength;
            switch (Aspects.Codes[spell.Effect])
            {
                case "fire":
                    var body = caster.GetBehavior<EntityBehaviorBodyTemperature>();
                    if (body != null) { body.CurBodyTemperature = Math.Max(body.CurBodyTemperature, body.NormalBodyTemperature + 1); body.Wetness = 0; }
                    status.Apply(caster, StatusKind.FireMantle, 1, spell.Seconds);
                    break;
                case "water": caster.IsOnFire = false; break;
                case "earth": status.Apply(caster, StatusKind.StoneSkin, 0.1f + 0.15f * spell.Power, spell.Seconds); break;
                case "air": status.Apply(caster, StatusKind.Swift, 0.1f + 0.1f * spell.Power, spell.Seconds); break;
                case "frost": status.Apply(caster, StatusKind.FrostMantle, 0.15f + 0.15f * spell.Power, spell.Seconds); break;
                case "life": Heal(caster, caster, 3 * s); break;
                case "shadow": status.Apply(caster, StatusKind.Veiled, 0.2f + 0.2f * spell.Power, spell.Seconds); break;
            }
        }

        /// <summary>Returns whether the spell did something to them.</summary>
        bool OnOther(EntityAgent caster, Entity target, SpellDesign spell, bool area)
        {
            float s = spell.Strength * (area ? 0.8f : 1);
            string effect = Aspects.Codes[spell.Effect];
            if (effect == "life") return (!area || Spared(target)) && Heal(caster, target, 3 * s);
            if (effect == "water") { bool burning = target.IsOnFire; target.IsOnFire = false; return burning; }
            if (area && Spared(target) || !MayHarm(sapi, caster, target)) return false;
            switch (effect)
            {
                case "fire":
                    if (!Hurt(caster, target, EnumDamageType.Fire, 3 * s, spell)) return false;
                    target.Ignite();
                    return true;
                case "earth":
                    if (!Hurt(caster, target, EnumDamageType.BluntAttack, 5 * s, spell)) return false;
                    status.Apply(target, StatusKind.Slowed, 0.25f, spell.Seconds / 2);
                    return true;
                case "air": return Hurt(caster, target, EnumDamageType.BluntAttack, 1, spell, 1.5f + s);
                case "frost":
                    if (!Hurt(caster, target, EnumDamageType.Frost, 3 * s, spell)) return false;
                    status.Apply(target, StatusKind.Slowed, 0.3f + 0.15f * spell.Power, spell.Seconds);
                    return true;
                case "light": return Hurt(caster, target, EnumDamageType.Heat, (BlockEntityLeyWard.Repels(target.Properties) ? 7 : 1) * s, spell);
                default:
                    float before = Health(target);
                    if (!Hurt(caster, target, EnumDamageType.Injury, 3.5f * s, spell)) return false;
                    Heal(caster, caster, Math.Max(0, before - Health(target)) / 2);
                    return true;
            }
        }

        static float Health(Entity entity) => entity.GetBehavior<EntityBehaviorHealth>()?.Health ?? 0;

        static bool Hurt(EntityAgent caster, Entity target, EnumDamageType type, float damage, SpellDesign spell, float knockback = 0.3f)
            => target.ReceiveDamage(new DamageSource
            {
                Source = caster is EntityPlayer ? EnumDamageSource.Player : EnumDamageSource.Entity,
                SourceEntity = caster,
                CauseEntity = caster,
                Type = type,
                DamageTier = spell.Power + 1,
                KnockbackStrength = knockback
            }, damage);

        static bool Heal(EntityAgent caster, Entity target, float amount)
        {
            var health = target.GetBehavior<EntityBehaviorHealth>();
            if (health == null || amount <= 0 || health.Health >= health.MaxHealth) return false;
            target.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Internal, SourceEntity = caster, Type = EnumDamageType.Heal }, amount);
            return true;
        }

        /// <summary>What a spell does to the ground it reaches. It never breaks blocks or starts wildfires.</summary>
        void OnPlace(EntityAgent caster, IPlayer player, SpellDesign spell, Vec3d end, BlockPos hit, BlockFacing face)
        {
            if (player == null) return;
            var acc = sapi.World.BlockAccessor;
            switch (Aspects.Codes[spell.Effect])
            {
                case "fire":
                    // Only things made to be lit: firepits, torches, forges, kilns.
                    var lit = hit == null ? null : acc.GetBlock(hit).GetInterface<IIgnitable>(sapi.World, hit);
                    if (lit == null || !sapi.World.Claims.TryAccess(player, hit, EnumBlockAccessFlags.Use)) return;
                    if (lit.OnTryIgniteBlock(caster, hit, 10) != EnumIgniteState.IgniteNow) return;
                    var handling = EnumHandling.PassThrough;
                    lit.OnTryIgniteBlockOver(caster, hit, 10, ref handling);
                    return;

                case "water":
                    int r = spell.Form == SpellForm.Bolt ? spell.Power : Math.Min(6, spell.Range);
                    var center = end.AsBlockPos;
                    acc.WalkBlocks(center.AddCopy(-r, -2, -r), center.AddCopy(r, 1, r), (block, x, y, z) =>
                    {
                        if (block.Id == 0 || (x - center.X) * (x - center.X) + (z - center.Z) * (z - center.Z) > r * r + 1) return;
                        var pos = new BlockPos(x, y, z, center.dimension);
                        if (acc.GetBlockEntity(pos) is BlockEntitySoilNutrition soil) soil.WaterFarmland(0.7f * spell.Strength, false);
                        else if (block.Code?.Domain == "game" && block.Code.Path == "fire" && sapi.World.Claims.TryAccess(player, pos, EnumBlockAccessFlags.Use)) acc.SetBlock(0, pos);
                    });
                    return;

                case "light":
                    if (mote == null) return;
                    var at = hit != null ? hit.AddCopy(face) : spell.Form == SpellForm.Bolt ? end.AsBlockPos : caster.Pos.XYZ.Add(0, caster.LocalEyePos.Y + 0.6, 0).AsBlockPos;
                    // Only in thin air: it must not push out grass, water or snow.
                    if (acc.GetBlock(at).Id != 0 && acc.GetBlock(at) != mote || !sapi.World.Claims.TryAccess(player, at, EnumBlockAccessFlags.BuildOrBreak)) return;
                    if (acc.GetBlock(at).Id == 0) acc.SetBlock(mote.Id, at);
                    (acc.GetBlockEntity(at) as BlockEntityLeyMote)?.LastFor(spell.LightHours);
                    return;
            }
        }

        void Puff(Vec3d min, Vec3d size, float speed, int amount, SpellDesign spell, float gravity = 0)
            => sapi.World.SpawnParticles(new SimpleParticleProperties(amount * 0.8f, amount, colors[spell.Effect], min, min.AddCopy(size.X, size.Y, size.Z),
                new Vec3f(-speed, -speed, -speed), new Vec3f(speed, speed, speed), 0.7f, gravity, 0.25f, 0.4f + 0.1f * spell.Power, EnumParticleModel.Quad) { VertexFlags = 160, WithTerrainCollision = false });

        void Beam(Vec3d from, Vec3d to, SpellDesign spell)
        {
            double length = from.DistanceTo(to);
            int steps = (int)Math.Max(2, Math.Min(24, length * 1.2));
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps;
                Puff(new Vec3d(from.X + (to.X - from.X) * t - 0.08, from.Y + (to.Y - from.Y) * t - 0.08, from.Z + (to.Z - from.Z) * t - 0.08), new Vec3d(0.16, 0.16, 0.16), 0.15f, 3 + spell.Power, spell);
            }
            Puff(to.AddCopy(-0.25, -0.25, -0.25), new Vec3d(0.5, 0.5, 0.5), 1.6f, 20 + 10 * spell.Power, spell, 0.2f);
        }

        void Spray(Vec3d eye, Vec3d dir, SpellDesign spell)
        {
            for (int i = 1; i <= spell.Range; i++)
            {
                double w = 0.6 * i;
                Puff(eye.AddCopy(dir.X * i - w / 2, dir.Y * i - w / 2 - 0.2, dir.Z * i - w / 2), new Vec3d(w, w, w), 0.7f, 6 + 3 * i, spell);
            }
        }

        void Ring(Vec3d center, double radius, SpellDesign spell)
        {
            const int parts = 16;
            for (int i = 0; i < parts; i++)
            {
                double a = i * Math.PI * 2 / parts;
                Puff(center.AddCopy(Math.Cos(a) * radius * 0.8 - 0.3, 0.1, Math.Sin(a) * radius * 0.8 - 0.3), new Vec3d(0.6, 0.8, 0.6), 0.5f, 6 + 2 * spell.Power, spell);
            }
        }
    }
}

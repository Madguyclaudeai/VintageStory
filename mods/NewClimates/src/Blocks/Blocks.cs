using System;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace NewClimates.Blocks
{
    /// <summary>
    /// A fumarole or a geyser. Fumaroles steam all the time; geysers rest and then throw up a column of water for a few
    /// seconds. When a geyser blows follows from the calendar and its position, so every player sees the same.
    /// </summary>
    public class BlockVent : Block
    {
        SimpleParticleProperties steam, jet;
        bool geyser;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            geyser = Variant["type"] == "geyser";
            if (api.Side != EnumAppSide.Client) return;
            int colour = geyser ? ColorUtil.ToRgba(70, 235, 240, 245) : ColorUtil.ToRgba(80, 200, 205, 150);
            steam = new SimpleParticleProperties(1, 2, colour, new Vec3d(), new Vec3d(0.5, 0, 0.5), new Vec3f(-0.15f, 0.5f, -0.15f), new Vec3f(0.15f, 1.1f, 0.15f), 5f, -0.02f, 0.6f, 1.6f, EnumParticleModel.Quad)
            {
                SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 1.2f),
                OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -14),
                WindAffected = true
            };
            jet = new SimpleParticleProperties(14, 22, ColorUtil.ToRgba(150, 215, 235, 250), new Vec3d(), new Vec3d(0.4, 0.2, 0.4), new Vec3f(-0.7f, 11f, -0.7f), new Vec3f(0.7f, 17f, 0.7f), 3f, 1f, 0.3f, 0.9f, EnumParticleModel.Quad)
            {
                OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -40),
                SizeEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, 0.6f)
            };
        }

        /// <summary>A geyser blows for 25 real seconds every 3 to 6 minutes.</summary>
        public static bool Erupting(IWorldAccessor world, BlockPos pos)
        {
            uint own = (uint)GameMath.MurmurHash3(pos.X, 5, pos.Z);
            long period = 180000 + own % 180000;
            // Game seconds per real second is SpeedOfTime x CalendarSpeedMul.
            double real = world.Calendar.TotalHours * 3600000.0 / Math.Max(1, world.Calendar.SpeedOfTime * world.Calendar.CalendarSpeedMul);
            return (real + own % 977 * 1000) % period < 25000;
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer player, BlockPos pos, out bool isWindAffected)
        {
            isWindAffected = true;
            return true;
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (geyser && Erupting(api.World, pos))
            {
                jet.MinPos.Set(pos.X + 0.3, pos.Y + 1, pos.Z + 0.3);
                manager.Spawn(jet);
            }
            else if (api.World.Rand.NextDouble() > (geyser ? 0.15 : 0.35)) return;
            steam.MinPos.Set(pos.X + 0.25, pos.Y + 1, pos.Z + 0.25);
            manager.Spawn(steam);
        }

        public override void OnEntityCollide(IWorldAccessor world, Entity entity, BlockPos pos, BlockFacing facing, Vec3d collideSpeed, bool isImpact)
        {
            base.OnEntityCollide(world, entity, pos, facing, collideSpeed, isImpact);
            if (!geyser || facing != BlockFacing.UP || !Erupting(world, pos)) return;
            entity.Pos.Motion.Y = Math.Max(entity.Pos.Motion.Y, 0.45);
            if (world.Side == EnumAppSide.Server && world.Rand.NextDouble() < 0.1)
                entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Block, SourceBlock = this, Type = EnumDamageType.Fire, SourcePos = pos.ToVec3d() }, 1);
        }
    }

    /// <summary>Yellowish gas that gathers in hollows near volcanic vents. Harmless at the edge of a breath, bad to stay in.</summary>
    public class BlockVolcanicGas : Block
    {
        SimpleParticleProperties haze;
        bool hurts;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            hurts = api.ModLoader.GetModSystem<NewClimatesModSystem>().Config.ToxicGas;
            haze = new SimpleParticleProperties(1, 1, ColorUtil.ToRgba(45, 205, 200, 90), new Vec3d(), new Vec3d(1, 0.6, 1), new Vec3f(-0.08f, 0.01f, -0.08f), new Vec3f(0.08f, 0.06f, 0.08f), 4f, 0, 0.8f, 1.8f, EnumParticleModel.Quad)
            {
                OpacityEvolve = new EvolvingNatFloat(EnumTransformFunction.LINEAR, -10)
            };
        }

        public override bool ShouldReceiveClientParticleTicks(IWorldAccessor world, IPlayer player, BlockPos pos, out bool isWindAffected)
        {
            isWindAffected = false;
            return true;
        }

        public override void OnAsyncClientParticleTick(IAsyncParticleManager manager, BlockPos pos, float windAffectednessAtPos, float secondsTicking)
        {
            if (api.World.Rand.NextDouble() > 0.12) return;
            haze.MinPos.Set(pos.X, pos.Y + 0.1, pos.Z);
            manager.Spawn(haze);
        }

        public override void OnEntityInside(IWorldAccessor world, Entity entity, BlockPos pos)
        {
            base.OnEntityInside(world, entity, pos);
            if (!hurts || world.Side != EnumAppSide.Server || !(entity is EntityAgent) || !entity.Alive) return;
            // The first two seconds only warn; then half a point every two seconds.
            long now = world.ElapsedMilliseconds, last = entity.Attributes.GetLong("newclimates:gasLast"), since = entity.Attributes.GetLong("newclimates:gasSince");
            if (now - last > 1500 || now < last) { since = now; entity.Attributes.SetLong("newclimates:gasSince", now); }
            entity.Attributes.SetLong("newclimates:gasLast", now);
            if (now - since < 2000) return;
            entity.Attributes.SetLong("newclimates:gasSince", now - 1);
            if (now - entity.Attributes.GetLong("newclimates:gasHurt") < 2000 && now >= entity.Attributes.GetLong("newclimates:gasHurt")) return;
            entity.Attributes.SetLong("newclimates:gasHurt", now);
            entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Block, SourceBlock = this, Type = EnumDamageType.Suffocation, SourcePos = pos.ToVec3d() }, 0.5f);
        }
    }

    /// <summary>Blighted thorns: they scratch whoever pushes through.</summary>
    public class BlockThorns : Block
    {
        public override void OnEntityInside(IWorldAccessor world, Entity entity, BlockPos pos)
        {
            base.OnEntityInside(world, entity, pos);
            if (world.Side != EnumAppSide.Server || !(entity is EntityAgent) || entity.Code.Domain == "newclimates" || world.Rand.NextDouble() > 0.03) return;
            entity.ReceiveDamage(new DamageSource { Source = EnumDamageSource.Block, SourceBlock = this, Type = EnumDamageType.PiercingAttack, SourcePos = pos.ToVec3d() }, 0.5f);
        }

        public override bool TryPlaceBlockForWorldGen(IBlockAccessor blockAccessor, BlockPos pos, BlockFacing onBlockFace, IRandom worldgenRandom, BlockPatchAttributes attributes = null)
            => blockAccessor.GetBlock(pos.DownCopy()).SideSolid[BlockFacing.UP.Index] && base.TryPlaceBlockForWorldGen(blockAccessor, pos, onBlockFace, worldgenRandom, attributes);

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            if (!world.BlockAccessor.GetBlock(pos.DownCopy()).SideSolid[BlockFacing.UP.Index]) world.BlockAccessor.BreakBlock(pos, null);
        }
    }

    /// <summary>Cleansing salt: sprinkled on blighted ground it turns the blight around it back into plain land. Blight never comes back.</summary>
    public class ItemPurifier : Item
    {
        public override void OnHeldInteractStart(ItemSlot slot, EntityAgent byEntity, BlockSelection blockSel, EntitySelection entitySel, bool firstEvent, ref EnumHandHandling handling)
        {
            var world = byEntity.World;
            if (blockSel == null || Clean(world.BlockAccessor.GetBlock(blockSel.Position)) == null) { base.OnHeldInteractStart(slot, byEntity, blockSel, entitySel, firstEvent, ref handling); return; }
            var player = (byEntity as EntityPlayer)?.Player;
            if (player != null && !world.Claims.TryAccess(player, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return;
            handling = EnumHandHandling.PreventDefault;
            if (world.Side != EnumAppSide.Server) { byEntity.AnimManager?.StartAnimation("placeblock"); return; }

            int radius = Attributes?["radius"].AsInt(5) ?? 5;
            Purify(world, blockSel.Position, radius);
            world.PlaySoundAt(new AssetLocation("game:sounds/effect/extinguish"), blockSel.Position, 0);
            if (player?.WorldData.CurrentGameMode != EnumGameMode.Creative) { slot.TakeOut(1); slot.MarkDirty(); }
        }

        public static int Purify(IWorldAccessor world, BlockPos centre, int radius)
        {
            int changed = 0;
            var pos = centre.Copy();
            for (int dy = radius; dy >= -radius; dy--)
                for (int dx = -radius; dx <= radius; dx++)
                    for (int dz = -radius; dz <= radius; dz++)
                    {
                        if (dx * dx + dy * dy + dz * dz > radius * radius) continue;
                        pos.Set(centre.X + dx, centre.InternalY + dy, centre.Z + dz);
                        string to = Clean(world.BlockAccessor.GetBlock(pos));
                        if (to == null) continue;
                        world.BlockAccessor.SetBlock(world.GetBlock(new AssetLocation(to))?.Id ?? 0, pos);
                        changed++;
                    }
            return changed;
        }

        /// <summary>What a blighted block becomes, or null for any other block.</summary>
        static string Clean(Block block) => block.Attributes?["purifiesTo"].AsString();
    }

}

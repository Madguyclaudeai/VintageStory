using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace TemporalScars
{
    /// <summary>
    /// Scars have no guardian; their danger is numbers. Keeps a crowd of drifters, shivers and bowtorns around players in a
    /// scar, larger and stronger towards the heart, and a few in season pockets when their season is far away.
    /// </summary>
    public class ScarSpawner : ModSystem
    {
        private const int Nearby = 45, MinDistance = 16, MaxDistance = 34;
        private const double LifeHours = 5;

        private static readonly string[] Kinds = { "drifter", "shiver", "bowtorn" };
        private static readonly string[][] Tiers =
        {
            new[] { "drifter-normal", "drifter-deep", "drifter-tainted", "drifter-corrupt", "drifter-nightmare" },
            new[] { "shiver-surface", "shiver-deep", "shiver-tainted", "shiver-corrupt", "shiver-nightmare" },
            new[] { "bowtorn-surface", "bowtorn-deep", "bowtorn-tainted", "bowtorn-corrupt", "bowtorn-nightmare" }
        };

        private readonly CollisionTester collisions = new CollisionTester();
        private ICoreServerAPI sapi;
        private ScarSystem scars;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            scars = api.ModLoader.GetModSystem<ScarSystem>();
            api.Event.RegisterGameTickListener(OnTick, 4000);
        }

        private void OnTick(float dt)
        {
            if (scars.Config.CreatureMultiplier <= 0 || sapi.World.Config.GetString("creatureHostility") == "off") return;
            foreach (IServerPlayer player in sapi.World.AllOnlinePlayers)
            {
                if (player.ConnectionState != EnumClientState.Playing || player.Entity?.Alive != true || player.WorldData.CurrentGameMode != EnumGameMode.Survival) continue;
                var pos = player.Entity.Pos.XYZ;
                double danger = Danger(pos.X, pos.Z);
                if (danger <= 0) continue;
                int wanted = Crowd(danger), there = sapi.World.GetEntitiesAround(pos, Nearby, 25, e => e.Alive && Array.IndexOf(Kinds, e.FirstCodePart()) >= 0).Length;
                // A few at a time, so that there are lulls.
                for (int i = 0; i < 2 && there + i < wanted; i++)
                    if (sapi.World.Rand.NextDouble() < 0.6) TrySpawn(pos, danger);
            }
        }

        /// <summary>0 for none, 1 for the worst.</summary>
        public double Danger(double x, double z)
        {
            var scar = scars.ScarAt(x, z);
            if (scar != null)
            {
                double depth = scar.Depth(x, z);
                return scar.Contained || depth < 0.12 ? 0 : Math.Min(1, depth * (0.8 + 0.4 * scars.SeasonOpposition(scar.LockedSeason, x, z)));
            }
            var pocket = scars.PocketAt(x, z);
            if (pocket == null) return 0;
            double opposition = scars.SeasonOpposition(pocket.LockedSeason, x, z);
            return opposition < 0.6 ? 0 : 0.3 * opposition;
        }

        public int Crowd(double danger) => (int)Math.Round((1 + danger * 11) * scars.Config.CreatureMultiplier);

        /// <summary>Puts one creature on the ground around a place, unless the spot is lit, anchored or blocked.</summary>
        public Entity TrySpawn(Vec3d around, double danger)
        {
            var rand = sapi.World.Rand;
            var blocks = sapi.World.BlockAccessor;
            var at = new BlockPos(Dimensions.NormalWorld);
            for (int tries = 0; tries < 8; tries++)
            {
                double a = rand.NextDouble() * GameMath.TWOPI, r = MinDistance + rand.NextDouble() * (MaxDistance - MinDistance);
                at.Set((int)(around.X + Math.Cos(a) * r), (int)around.Y + 8, (int)(around.Z + Math.Sin(a) * r));
                if (blocks.GetChunkAtBlockPos(at) == null) continue;
                // The nearest floor, so that they also come through caves.
                int lowest = Math.Max(1, at.Y - 20);
                while (at.Y > lowest && !(blocks.GetBlock(at).Id == 0 && blocks.GetBlock(at.DownCopy()).SideSolid[BlockFacing.UP.Index])) at.Y--;
                if (at.Y <= lowest || blocks.GetBlock(at, BlockLayersAccess.Fluid).Id != 0) continue;
                if (blocks.GetLightLevel(at, EnumLightLevelType.OnlyBlockLight) > 7 || scars.AnchorStrength(at.X, at.Y, at.Z) > 0) continue;

                int kind = rand.NextDouble() < 0.5 ? 0 : 1 + rand.Next(2);
                int tier = GameMath.Clamp((int)(danger * 4.2 + rand.NextDouble() * 1.4 - 0.5), 0, 4);
                var type = sapi.World.GetEntityType(new AssetLocation(Tiers[kind][tier]));
                if (type == null) continue;
                var spot = new Vec3d(at.X + 0.5, at.Y + 0.01, at.Z + 0.5);
                if (collisions.IsColliding(blocks, type.SpawnCollisionBox.OmniNotDownGrowBy(0.1f), spot, false)) continue;
                return Spawn(type, spot);
            }
            return null;
        }

        private Entity Spawn(EntityProperties type, Vec3d spot)
        {
            var entity = sapi.World.ClassRegistry.CreateEntity(type);
            entity.Pos.SetPos(spot);
            entity.Pos.SetYaw((float)sapi.World.Rand.NextDouble() * GameMath.TWOPI);
            entity.PositionBeforeFalling.Set(spot);
            // The game's own marker for creatures that come with a temporal storm: they stay out in daylight.
            entity.Attributes.SetString("origin", "timedistortion");
            entity.Attributes.SetBool("ignoreDaylightFlee", true);
            sapi.World.SpawnEntity(entity);
            if (entity.GetBehavior("timeddespawn") is ITimedDespawn despawn) despawn.SetDespawnByCalendarDate(sapi.World.Calendar.TotalDays + LifeHours / sapi.World.Calendar.HoursPerDay);
            return entity;
        }
    }
}

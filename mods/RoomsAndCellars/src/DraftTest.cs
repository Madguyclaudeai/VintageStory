using System;
using OverhaulCore.Rooms;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace RoomsAndCellars
{
    /// <summary>Smoke from a torch in your hand rises straight in a sealed room, and drifts towards the nearest leak otherwise.</summary>
    public class DraftTest : ModSystem
    {
        private const int LookEveryMs = 1500;
        private const float LeakSpeed = 1.1f, WeakestLeak = 0.4f, DraftyDoorSpeed = 0.35f, RisingSpeed = 0.5f;
        private const int LeakFadesOver = 40;

        private ICoreClientAPI capi;
        private RoomFinder finder;
        private long lookedMs;
        private Vec3f drift = new();
        private bool restless;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Client;

        public override void StartClientSide(ICoreClientAPI api)
        {
            capi = api;
            finder = api.ModLoader.GetModSystem<RoomFinder>();
            api.Event.RegisterGameTickListener(_ => Tick(), 60);
        }

        private void Tick()
        {
            if (!RoomText.HoldsLitTorch(capi.World.Player)) return;
            EntityPlayer player = capi.World.Player.Entity;
            BlockPos pos = player.Pos.XYZ.Add(0, player.LocalEyePos.Y, 0).AsBlockPos;

            if (capi.ElapsedMilliseconds - lookedMs > LookEveryMs)
            {
                lookedMs = capi.ElapsedMilliseconds;
                if (finder.Look(pos) is not { Kind: not PlaceKind.Outdoors } place)
                {
                    // Outdoors the wind does as it likes.
                    drift = null;
                    return;
                }
                (drift, restless) = DriftAt(place, pos, player.Pos);
            }
            if (drift != null) Smoke(player);
        }

        private (Vec3f, bool) DriftAt(Place place, BlockPos pos, EntityPos player)
        {
            if (place.Kind == PlaceKind.Room)
            {
                BlockPos door = Nearest(place.Space, pos);
                return (door == null ? new Vec3f() : Towards(door, player, DraftyDoorSpeed), false);
            }
            if (finder.FindLeak(pos) is not { } leak) return (new Vec3f(), true);
            float strength = Math.Max(WeakestLeak, 1f - leak.Distance / (float)LeakFadesOver);
            return (Towards(leak.Towards, player, LeakSpeed * strength), false);
        }

        private static BlockPos Nearest(AirSpace space, BlockPos pos)
        {
            BlockPos nearest = null;
            foreach (BlockPos door in space.DraftyDoors)
            {
                if (nearest == null || door.DistanceTo(pos) < nearest.DistanceTo(pos)) nearest = door;
            }
            return nearest;
        }

        private static Vec3f Towards(BlockPos target, EntityPos player, float speed)
        {
            var way = new Vec3f((float)(target.X + 0.5 - player.X), 0, (float)(target.Z + 0.5 - player.Z));
            // Standing in the opening or right below it, there is no sideways direction to show.
            if (way.Length() < 0.3f) return new Vec3f(0, speed, 0);
            return way.Normalize().Mul(speed);
        }

        private void Smoke(EntityPlayer player)
        {
            Vec3d ahead = player.Pos.GetViewVector().ToVec3d();
            var side = new Vec3d(-ahead.Z, 0, ahead.X).Normalize();
            if (player.RightHandItemSlot?.Itemstack == null) side.Mul(-1);
            Vec3d at = player.Pos.XYZ.Add(0, player.LocalEyePos.Y - 0.1, 0).Add(ahead * 0.7).Add(side * 0.3);

            float sway = restless ? 0.5f : 0.03f;
            var velocity = new Vec3f(drift.X, drift.Y + RisingSpeed, drift.Z);
            var smoke = new SimpleParticleProperties(1, 1, ColorUtil.ToRgba(120, 200, 200, 200), at, at.AddCopy(0.02, 0.02, 0.02),
                velocity.AddCopy(-sway, 0, -sway), velocity.AddCopy(sway, 0, sway), 1.1f, 0f, 0.12f, 0.2f, EnumParticleModel.Quad)
            {
                WithTerrainCollision = false,
                OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -100),
                SizeEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, 0.25f)
            };
            capi.World.SpawnParticles(smoke);
        }
    }
}

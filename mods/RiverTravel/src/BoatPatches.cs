using System;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverTravel
{
    /// <summary>
    /// The game sets a boat's motion straight from the paddling, which wipes out the push of the water. This adds the
    /// current back on top, for any boat of the EntityBoat class, so other mods' boats are carried too.
    /// </summary>
    [HarmonyPatch(typeof(EntityBoat), "updateBoatAngleAndMotion")]
    public static class BoatCurrentPatch
    {
        private const double MotionPerSecond = 60;      // entity motion is in blocks per 1/60 s
        private const double EaseSeconds = 0.7;

        private class Drift
        {
            public readonly Vec3d Speed = new Vec3d();
            public float SinceHullCheck;
            public Vec3d Anchor;
        }

        private static readonly ConditionalWeakTable<EntityBoat, Drift> Drifts = new ConditionalWeakTable<EntityBoat, Drift>();

        public static void Postfix(EntityBoat __instance, float dt)
        {
            Drift drift = Drifts.GetOrCreateValue(__instance);
            if (!__instance.Swimming)
            {
                drift.Speed.Set(0, 0, 0);
                drift.Anchor = null;
                return;
            }

            if (!Occupied(__instance))
            {
                drift.Speed.Set(0, 0, 0);
                if (__instance.World.Side == EnumAppSide.Server && RiverTravelModSystem.Config.EmptyBoatsStay) Hold(__instance, drift);
                return;
            }
            drift.Anchor = null;

            Vec3d push = RiverWater.PushUnder(__instance);
            if (MovedHere(__instance)) Carry(__instance, push, dt);

            if (__instance.World.Side != EnumAppSide.Server) return;
            drift.SinceHullCheck += dt;
            if (drift.SinceHullCheck < 1) return;
            if (RiverWater.Strength(push) >= RiverWater.RapidsPush) Rapids.Batter(__instance, drift.SinceHullCheck);
            drift.SinceHullCheck = 0;
        }

        /// <summary>
        /// Since game 1.23 only the rower's own game moves a boat, and the server only one that nobody steers.
        /// Anywhere else the motion isn't set afresh, so adding to it would pile up.
        /// </summary>
        private static bool MovedHere(EntityBoat boat)
        {
            Entity rower = boat.GetBehavior<EntityBehaviorSeatable>().Controller;
            return boat.World is IClientWorldAccessor client ? rower == client.Player.Entity : rower == null;
        }

        /// <summary>Adds the current to the motion that paddling has just set.</summary>
        internal static void Carry(EntityBoat boat, Vec3d push, float dt)
        {
            Drift drift = Drifts.GetOrCreateValue(boat);
            Vec3d target = RiverWater.DriftSpeed(push).Mul(RiverTravelModSystem.CurrentStrength(boat.World));
            double ease = Math.Min(1, dt / EaseSeconds);
            drift.Speed.X += (target.X - drift.Speed.X) * ease;
            drift.Speed.Z += (target.Z - drift.Speed.Z) * ease;

            // A boat that was never paddled still has last tick's motion.
            Vec3d motion = boat.Pos.Motion;
            if (boat.ForwardSpeed == 0) motion.X = motion.Z = 0;
            motion.X += drift.Speed.X / MotionPerSecond;
            motion.Z += drift.Speed.Z / MotionPerSecond;
        }

        /// <summary>
        /// Without this the water slowly carries a parked boat off. A gentle pull back to where it came to rest, weak
        /// enough for a rope to win; once towed away, the boat stays at its new place.
        /// </summary>
        private static void Hold(EntityBoat boat, Drift drift)
        {
            if (Math.Abs(boat.ForwardSpeed) > 0.002) return;    // still gliding
            Vec3d pos = boat.Pos.XYZ;
            if (drift.Anchor == null || drift.Anchor.HorizontalSquareDistanceTo(pos) > 1.5 * 1.5)
            {
                drift.Anchor = pos;
                return;
            }
            boat.Pos.Motion.X += GameMath.Clamp((drift.Anchor.X - pos.X) * 0.03, -0.006, 0.006);
            boat.Pos.Motion.Z += GameMath.Clamp((drift.Anchor.Z - pos.Z) * 0.03, -0.006, 0.006);
        }

        public static bool Occupied(EntityBoat boat) => boat.GetBehavior<EntityBehaviorSeatable>()?.AnyMounted() == true;
    }

    /// <summary>
    /// What rapids do to a boat that opts in with entity attributes
    /// <c>riverTravel: { rapidsWear: percent of hull per second, flipChance: chance per second to tip riders out }</c>.
    /// </summary>
    public static class Rapids
    {
        public const string HullKey = "rivertravelHull";
        private const float RockFactor = 3;     // scraping along a bank or rock in rapids
        private const double SalvageShare = 0.5;

        public static float Hull(Entity boat) => boat.WatchedAttributes.GetFloat(HullKey, 100);

        public static bool CanBeHurt(Entity boat) => boat.Properties.Attributes?["riverTravel"]["rapidsWear"].AsFloat() > 0;

        public static void Batter(EntityBoat boat, float seconds)
        {
            var settings = boat.Properties.Attributes?["riverTravel"];
            if (settings?.Exists != true) return;

            float wear = settings["rapidsWear"].AsFloat() * seconds;
            if (RiverTravelModSystem.Config.RapidsDamage && wear > 0)
            {
                if (boat.CollidedHorizontally) wear *= RockFactor;
                float before = Hull(boat), after = before - wear;
                boat.WatchedAttributes.SetFloat(HullKey, after);
                if (after <= 0)
                {
                    Break(boat);
                    return;
                }
                foreach (int mark in new[] { 60, 30, 10 })
                {
                    if (before > mark && after <= mark) Tell(boat, "rivertravel:hull-" + mark);
                }
            }

            if (RiverTravelModSystem.Config.RapidsTipOver && boat.World.Rand.NextDouble() < settings["flipChance"].AsFloat() * seconds) TipOver(boat);
        }

        private static void TipOver(EntityBoat boat)
        {
            Tell(boat, "rivertravel:tipped");
            boat.World.PlaySoundAt(new AssetLocation("sounds/environment/largesplash1"), boat);
            foreach (var seat in boat.GetBehavior<EntityBehaviorSeatable>().Seats) (seat.Passenger as EntityAgent)?.TryUnmount();
        }

        private static void Break(EntityBoat boat)
        {
            Tell(boat, "rivertravel:broken");
            boat.World.PlaySoundAt(new AssetLocation("sounds/effect/toolbreak"), boat);
            foreach (var seat in boat.GetBehavior<EntityBehaviorSeatable>().Seats) (seat.Passenger as EntityAgent)?.TryUnmount();

            var parts = boat.Properties.Attributes["deconstructDrops"].AsObject<JsonItemStack[]>(null, boat.Code.Domain);
            foreach (JsonItemStack part in parts ?? Array.Empty<JsonItemStack>())
            {
                if (!part.Resolve(boat.World, "wrecked boat", boat.Code)) continue;
                ItemStack stack = part.ResolvedItemstack.Clone();
                stack.StackSize = (int)Math.Ceiling(stack.StackSize * SalvageShare);
                boat.World.SpawnItemEntity(stack, boat.Pos.XYZ.Add(0, 0.5, 0));
            }
            // Death, not removal: that is what drops the cargo.
            boat.Die(EnumDespawnReason.Death, new DamageSource { Source = EnumDamageSource.Unknown });
        }

        private static void Tell(EntityBoat boat, string langCode)
        {
            foreach (var seat in boat.GetBehavior<EntityBehaviorSeatable>().Seats)
            {
                if ((seat.Passenger as EntityPlayer)?.Player is IServerPlayer player)
                {
                    player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, langCode), EnumChatType.Notification);
                }
            }
        }
    }

    [HarmonyPatch(typeof(EntityBoat), nameof(EntityBoat.GetInfoText))]
    public static class BoatInfoPatch
    {
        public static void Postfix(EntityBoat __instance, ref string __result)
        {
            if (!Rapids.CanBeHurt(__instance)) return;
            float hull = Rapids.Hull(__instance);
            if (hull >= 100) return;
            var text = new StringBuilder(__result);
            if (text.Length > 0) text.AppendLine();
            text.Append(Lang.Get("rivertravel:hull-info", (int)Math.Ceiling(hull)));
            __result = text.ToString();
        }
    }
}

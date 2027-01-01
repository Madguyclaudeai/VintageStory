using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverFishing
{
    /// <summary>
    /// The game asks this one method what might bite at a bobber and how soon ("abundance", 0 to 1). This adds river
    /// fish and runs to the answer and raises the abundance at good spots. Ponds and the sea away from rivers are
    /// left as they are.
    /// </summary>
    [HarmonyPatch(typeof(EntityBobber), "getRandomFishEntityProperties")]
    public static class BobberFishPatch
    {
        private const double RefreshSeconds = 20;
        private const float PlainRiverAbundance = 0.4f;     // where the game itself knows no fish, as in vanilla flowing water
        private const int SmallestWater = 100, FullWater = 1200;    // blocks, the game's own limits

        /// <summary>What was found round one bobber; looked up again now and then because the game asks every tick.</summary>
        public class Cast
        {
            public Vec3d At;
            public long ReadMs;
            public RiverSpot Spot;
            public FishRun Run;
            public List<EntityProperties> RiverFish;
            public float OwnAbundance;
        }

        private static readonly ConditionalWeakTable<EntityBobber, Cast> Casts = new ConditionalWeakTable<EntityBobber, Cast>();
        private static readonly MethodInfo GetPondSize = AccessTools.Method(typeof(EntityBobber), "getPondSize");

        /// <summary>True while the player pulls a fish in. There the game reads abundance as the chance of a young fish.</summary>
        [ThreadStatic] internal static bool PullingIn;

        public static void Postfix(EntityBobber __instance, ItemStack baitStack, ref float abundanceValue, ref EntityProperties __result)
        {
            if (__instance.World.Side != EnumAppSide.Server) return;
            Cast cast = Look(__instance);
            if (!cast.Spot.River) return;

            Random rand = __instance.World.Rand;
            if (__result == null && cast.Spot.Fresh)
            {
                var biting = cast.RiverFish.Where(t => Takes(t, baitStack)).ToList();
                if (biting.Count > 0 || cast.Run != null)
                {
                    if (cast.OwnAbundance <= 0) return;
                    __result = biting.Count > 0 ? biting[rand.Next(biting.Count)] : cast.Run.Type;
                }
            }
            else if (cast.Spot.Fresh && cast.RiverFish.Count > 0 && rand.NextDouble() < RiverFishingModSystem.Config.RiverFishShare)
            {
                EntityProperties fish = cast.RiverFish[rand.Next(cast.RiverFish.Count)];
                if (Takes(fish, baitStack)) __result = fish;
            }
            if (__result == null) return;

            // A river is never worse than the game's own idea of the place.
            abundanceValue = Math.Max(abundanceValue, cast.OwnAbundance);
            float natural = abundanceValue;
            bool runFish = false;
            if (cast.Run != null)
            {
                abundanceValue *= cast.Run.Abundance;
                runFish = rand.NextDouble() < cast.Run.Share;
                if (runFish) __result = cast.Run.Type;
            }
            abundanceValue = Math.Min(1, abundanceValue * cast.Spot.Bonus);

            // Better fishing must not mean more young fish, and only grown fish run.
            if (PullingIn) abundanceValue = runFish ? 0 : Math.Min(natural, 0.5f);
        }

        private static bool Takes(EntityProperties fish, ItemStack bait)
        {
            string tag = bait?.Collectible.Attributes?["baitTag"].AsString() ?? "nobait";
            return fish.Attributes["baitTags"].AsArray<string>(Array.Empty<string>()).Contains(tag);
        }

        public static Cast Look(EntityBobber bobber)
        {
            Cast cast = Casts.GetOrCreateValue(bobber);
            Vec3d pos = bobber.Pos.XYZ;
            long now = bobber.World.ElapsedMilliseconds;
            if (cast.At != null && now - cast.ReadMs < RefreshSeconds * 1000 && cast.At.SquareDistanceTo(pos) < 9) return cast;

            BlockPos at = pos.AsBlockPos;
            FishStock stock = bobber.Api.ModLoader.GetModSystem<RiverFishingModSystem>().Stock;
            cast.At = pos;
            cast.ReadMs = now;
            cast.Spot = RiverSpot.Read(bobber.World.BlockAccessor, at);
            bool river = cast.Spot.River && cast.Spot.Fresh;
            cast.Run = river ? stock.RunAt(at) : null;
            cast.RiverFish = river ? stock.RiverFishAt(at) : new List<EntityProperties>();
            cast.OwnAbundance = river ? RiverAbundance(bobber, at) : 0;
            Hints.Tell(bobber, cast);
            return cast;
        }

        /// <summary>Follows the game's rules for the size of the water and for places fished empty.</summary>
        private static float RiverAbundance(EntityBobber bobber, BlockPos at)
        {
            int size = (int)GetPondSize.Invoke(bobber, null);
            if (size < SmallestWater) return 0;
            float harvested = bobber.Api.ModLoader.GetModSystem<ModSystemFishDepletion>().GetHarvestAmount(at);
            float left = 1 - GameMath.Clamp(harvested / (ModSystemFishDepletion.MaxHarvestablePerLocation * 0.8f) - 0.2f, 0, 1);
            return PlainRiverAbundance * Math.Min(1, size / (float)FullWater) * left;
        }
    }

    [HarmonyPatch(typeof(EntityBobber), nameof(EntityBobber.TryCatchFish))]
    public static class PullInPatch
    {
        public static void Prefix() => BobberFishPatch.PullingIn = true;
        public static void Finalizer() => BobberFishPatch.PullingIn = false;
    }

    /// <summary>Says once per player what makes a spot good, the first time their bobber lands in that kind.</summary>
    public static class Hints
    {
        private const string Key = "riverfishing:hints";

        public static void Tell(EntityBobber bobber, BobberFishPatch.Cast cast)
        {
            if (!RiverFishingModSystem.Config.SpotHints) return;
            if ((bobber.World.GetEntityById(bobber.AttachedToEntityId) as EntityPlayer)?.Player is not IServerPlayer player) return;

            var known = player.GetModData(Key, new List<string>());
            var found = new List<string>(cast.Spot.Kinds);
            if (cast.Run != null) found.Add("run-" + cast.Run.Code);
            found.RemoveAll(known.Contains);
            if (found.Count == 0) return;
            foreach (string kind in found)
            {
                player.SendMessage(GlobalConstants.InfoLogChatGroup, Lang.GetL(player.LanguageCode, "riverfishing:hint-" + kind), EnumChatType.Notification);
            }
            known.AddRange(found);
            player.SetModData(Key, known);
        }
    }
}

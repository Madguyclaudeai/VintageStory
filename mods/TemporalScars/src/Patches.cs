using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace TemporalScars
{
    /// <summary>
    /// Makes scars unstable. The game has an event for this, but it only listens to the last mod that subscribes, and the
    /// game itself already uses it, so this adds to the result instead. Other mods can do the same after it.
    /// </summary>
    [HarmonyPatch(typeof(SystemTemporalStability), nameof(SystemTemporalStability.GetTemporalStability), typeof(double), typeof(double), typeof(double))]
    public static class StabilityPatch
    {
        [HarmonyPriority(Priority.First)]
        public static void Postfix(ref float __result, double x, double y, double z, ICoreAPI ___api, bool ___temporalStabilityEnabled)
        {
            if (!___temporalStabilityEnabled || y >= BlockPos.DimensionBoundary) return;
            var scars = ScarSystem.For(___api);
            if (scars != null) __result = scars.AdjustStability(__result, x, y, z);
        }
    }

    /// <summary>Food spoils, cheese ripens and hides cure quickly in fast time, and not at all in still time.</summary>
    [HarmonyPatch(typeof(CollectibleObject), nameof(CollectibleObject.GetTransitionRateMul))]
    public static class TransitionPatch
    {
        public static void Postfix(ref float __result, IWorldAccessor world, ItemSlot inSlot)
        {
            var scars = ScarSystem.For(world?.Api);
            if (scars == null || __result == 0) return;
            var inventory = inSlot?.Inventory;
            if (inventory == null) return;
            double x, y, z;
            if (inventory is InventoryBasePlayer own)
            {
                var pos = own.Player?.Entity?.Pos;
                if (pos == null) return;
                (x, y, z) = (pos.X, pos.Y, pos.Z);
            }
            else if (inventory.Pos != null) (x, y, z) = (inventory.Pos.X, inventory.Pos.Y, inventory.Pos.Z);
            else return;
            var anomaly = scars.AnomalyAt(x, y, z);
            if (anomaly == AnomalyKind.Fast) __result *= scars.Config.FastTime;
            else if (anomaly == AnomalyKind.Still) __result = 0;
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.GetHoursForNextStage))]
    public static class CropPatch
    {
        public static void Postfix(BlockEntityFarmland __instance, ref double __result)
        {
            var scars = ScarSystem.For(__instance.Api);
            var pos = __instance.Pos;
            var anomaly = scars?.AnomalyAt(pos.X, pos.Y, pos.Z);
            if (anomaly == AnomalyKind.Fast) __result /= scars.Config.FastTime;
            else if (anomaly == AnomalyKind.Still) __result *= 20;
        }
    }

    /// <summary>Flowing water in a scar pushes against its flow. Water wheels ask the water themselves and are left alone.</summary>
    [HarmonyPatch(typeof(PModuleInLiquid), nameof(PModuleInLiquid.DoApply))]
    public static class CurrentPatch
    {
        public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            MethodInfo push = AccessTools.Method(typeof(IBlockFlowing), nameof(IBlockFlowing.GetPushVector));
            bool found = false;
            foreach (var code in instructions)
            {
                if (code.Calls(push))
                {
                    found = true;
                    yield return new CodeInstruction(OpCodes.Ldarg_2).MoveLabelsFrom(code);
                    yield return CodeInstruction.Call(typeof(CurrentPatch), nameof(Push));
                }
                else yield return code;
            }
            if (!found) throw new System.InvalidOperationException("PModuleInLiquid.DoApply no longer asks for the push vector");
        }

        public static FastVec3f Push(IBlockFlowing water, BlockPos pos, Entity entity)
        {
            var push = water.GetPushVector(pos);
            var scars = ScarSystem.For(entity.Api);
            if (scars == null || !scars.Config.ReversedCurrents || !scars.IsReversed(pos.X, pos.Z)) return push;
            return new FastVec3f(-push.X, push.Y, -push.Z);
        }
    }

    /// <summary>Inside a season pocket the calendar gives the season it is stuck in, which leaves and grass are coloured by.</summary>
    [HarmonyPatch]
    public static class SeasonPatch
    {
        public static MethodBase TargetMethod() => AccessTools.Method("Vintagestory.Common.GameCalendar:GetSeasonRel", new[] { typeof(double), typeof(double) });

        public static void Postfix(double x, double z, ref float __result)
        {
            var pocket = ScarSystem.Any?.PocketAt((int)x, (int)z);
            if (pocket != null) __result = pocket.LockedSeason;
        }
    }
}

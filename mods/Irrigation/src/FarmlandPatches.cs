using System;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Irrigation
{
    /// <summary>
    /// Farmland side of the mod. Vanilla's growth rules stay as they are; only where moisture comes from and how fast it goes
    /// is changed, plus the growth bonus for flooded rice.
    /// </summary>
    public static class FarmlandPatches
    {
        /// <summary>Calls the farmland's own "look for water and update moisture".</summary>
        public static Action<BlockEntitySoilNutrition, double> MoistureUpdater()
        {
            var method = AccessTools.Method(typeof(BlockEntitySoilNutrition), "tryUpdateMoistureLevel");
            return (be, days) => method.Invoke(be, new object[] { days, true });
        }

        /// <summary>Distance (0 = right beside it) to the nearest running ditch on this level, or -1.</summary>
        public static int NearestDitch(IBlockAccessor ba, BlockPos pos, int reach)
        {
            int best = -1;
            BlockPos p = new BlockPos(pos.dimension);
            for (int dx = -reach; dx <= reach; dx++)
                for (int dz = -reach; dz <= reach; dz++)
                {
                    int d = Math.Max(Math.Abs(dx), Math.Abs(dz));
                    if (d == 0 || (best > 0 && d >= best)) continue;
                    p.Set(pos.X + dx, pos.Y, pos.Z + dz);
                    if (ba.GetBlock(p, BlockLayersAccess.Solid) is BlockChannel c && c.Wet && c.WatersFarmland) best = d;
                }
            return best;
        }

        public static bool IsPaddy(IBlockAccessor ba, BlockPos farmland)
        {
            Block crop = ba.GetBlock(farmland.UpCopy(), BlockLayersAccess.Solid);
            if (crop.CropProps == null || crop.Variant["type"] != "rice") return false;
            return NearestDitch(ba, farmland, IrrigationModSystem.Config.PaddyReach) > 0;
        }

        /// <summary>Moisture that running ditches keep this farmland at (0 = none near).</summary>
        public static float DitchFloor(IBlockAccessor ba, BlockPos pos)
        {
            float[] levels = IrrigationModSystem.Config.DitchMoisture;
            int d = NearestDitch(ba, pos, levels.Length);
            if (d <= 0) return 0;
            return IsPaddy(ba, pos) ? 1f : levels[d - 1];
        }

        /// <summary>How many times faster than vanilla farmland dries out in this climate. 1 wherever it is cool or rainy.</summary>
        public static float DryingMultiplier(float temperature, float yearlyRain)
        {
            IrrigationConfig c = IrrigationModSystem.Config;
            float heat = GameMath.Clamp((temperature - c.DryingFromTemperature) / (c.DryingFullTemperature - c.DryingFromTemperature), 0, 1);
            float dry = GameMath.Clamp((c.DryingBelowRainfall - yearlyRain) / (c.DryingBelowRainfall - c.DryingFullRainfall), 0, 1);
            return 1 + Math.Max(0, c.MaxDryingMultiplier - 1) * heat * dry;
        }
    }

    /// <summary>Running ditches count as water, and keep farmland wetter than a pond. Derives from the farmland class to name its protected enum.</summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), "GetNearbyWaterDistance")]
    class WaterDistancePatch : BlockEntitySoilNutrition
    {
        static void Postfix(BlockEntitySoilNutrition __instance, ref float __result, ref EnumWaterSearchResult result)
        {
            if (result == EnumWaterSearchResult.Deferred || !(__instance is BlockEntityFarmland)) return;
            float floor = FarmlandPatches.DitchFloor(__instance.Api.World.BlockAccessor, __instance.Pos);
            // Vanilla turns the distance into a floor of 1 - distance / 4.
            float distance = 4 * (1 - floor);
            if (floor <= 0 || distance >= __result) return;
            __result = distance;
            result = EnumWaterSearchResult.Found;
        }
    }

    /// <summary>Hot, dry climates dry farmland faster: shorten the farmland's own water retention time before each moisture step.</summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), "updateMoistureLevel", typeof(double), typeof(float), typeof(bool), typeof(ClimateCondition))]
    static class DryingPatch
    {
        static void Prefix(BlockEntitySoilNutrition __instance, double totalDays, ClimateCondition baseClimate, ref float ___totalHoursWaterRetention, double ___lastMoistureLevelUpdateTotalDays)
        {
            if (!(__instance is BlockEntityFarmland)) return;
            float hoursPerDay = __instance.Api.World.Calendar.HoursPerDay;
            if (baseClimate == null)
            {
                // Short in-between updates pass no climate. They reuse the last value; look it up only for a longer gap.
                if ((totalDays - ___lastMoistureLevelUpdateTotalDays) * hoursPerDay < 0.5) return;
                baseClimate = __instance.Api.World.BlockAccessor.GetClimateAt(__instance.Pos, EnumGetClimateMode.ForSuppliedDate_TemperatureRainfallOnly, totalDays);
                if (baseClimate == null) return;
            }
            ___totalHoursWaterRetention = 4 * hoursPerDay / FarmlandPatches.DryingMultiplier(baseClimate.Temperature, baseClimate.WorldgenRainfall);
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.GetHoursForNextStage))]
    static class PaddyGrowthPatch
    {
        static void Postfix(BlockEntityFarmland __instance, ref double __result)
        {
            if (FarmlandPatches.IsPaddy(__instance.Api.World.BlockAccessor, __instance.Pos)) __result /= 1 + IrrigationModSystem.Config.PaddyGrowthBonus;
        }
    }

    [HarmonyPatch(typeof(BlockEntityFarmland), nameof(BlockEntityFarmland.GetBlockInfo))]
    static class FarmlandInfoPatch
    {
        static void Postfix(BlockEntityFarmland __instance, StringBuilder dsc)
        {
            IBlockAccessor ba = __instance.Api.World.BlockAccessor;
            if (FarmlandPatches.IsPaddy(ba, __instance.Pos))
                dsc.AppendLine(Lang.Get("irrigation:farmland-paddy", (int)Math.Round(IrrigationModSystem.Config.PaddyGrowthBonus * 100)));
            ClimateCondition climate = ba.GetClimateAt(__instance.Pos, EnumGetClimateMode.NowValues);
            if (climate == null) return;
            float mul = FarmlandPatches.DryingMultiplier(climate.Temperature, climate.WorldgenRainfall);
            if (mul >= 1.1f) dsc.AppendLine(Lang.Get("irrigation:farmland-drying", mul.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture)));
        }
    }

    /// <summary>Draws a sheet of water over flooded rice farmland.</summary>
    [HarmonyPatch(typeof(BlockEntitySoilNutrition), nameof(BlockEntitySoilNutrition.OnTesselation))]
    static class PaddyWater
    {
        static MeshData sheet;
        static bool failed;

        public static void Reset() { sheet = null; failed = false; }

        static void Postfix(BlockEntitySoilNutrition __instance, ITerrainMeshPool mesher, ITesselatorAPI tessThreadTesselator)
        {
            if (failed || !(__instance is BlockEntityFarmland) || !(__instance.Api is ICoreClientAPI capi)) return;
            if (!FarmlandPatches.IsPaddy(capi.World.BlockAccessor, __instance.Pos)) return;
            MeshData mesh = sheet;
            if (mesh == null)
            {
                Shape shape = Shape.TryGet(capi, new AssetLocation("irrigation:shapes/block/paddywater.json"));
                Block textures = capi.World.GetBlock(new AssetLocation("irrigation:aqueduct-wet-ns"));
                if (shape == null || textures == null) { failed = true; return; }
                tessThreadTesselator.TesselateShape(textures, shape, out mesh);
                sheet = mesh;
            }
            mesher.AddMeshData(mesh);
        }
    }
}

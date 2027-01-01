using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>
    /// The game works out snow for a chunk column on its own thread. Where snow can get deep we do it instead;
    /// everywhere else vanilla runs untouched.
    /// </summary>
    [HarmonyPatch(typeof(WeatherSimulationSnowAccum), "GetSnowUpdate")]
    public static class GetSnowUpdatePatch
    {
        public static bool Prefix(WeatherSimulationRegion simregion, IServerMapChunk mc, Vec2i chunkPos, IWorldChunk[] chunksCol, ref UpdateSnowLayerChunk __result)
        {
            SnowDepthSystem depth = SnowDepthSystem.Instance;
            if (depth == null || !DeepSnowUpdate.AppliesTo(depth, mc, chunkPos)) return true;

            __result = null;
            // While a column is still loading, leave it: the snow thread gets to it a moment later.
            if (chunksCol != null) return false;

            double since = mc.GetModdata("lastSnowAccumUpdateTotalHours", 0.0);
            double until = since;
            int res = WeatherSimulationRegion.snowAccumResolution;
            var sum = new SnowAccumSnapshot { SnowAccumulationByRegionCorner = new FloatDataMap3D(res, res, res) };
            float[] total = sum.SnowAccumulationByRegionCorner.Data;
            float limit = depth.Config.MaxSnowLayers + 1f;

            lock (WeatherSimulationRegion.snowAccumSnapshotLock)
            {
                RingArray<SnowAccumSnapshot> hours = simregion.SnowAccumSnapshots;
                for (int i = 0; i < hours.Length; i++)
                {
                    SnowAccumSnapshot hour = hours[(hours.EndPosition + i) % hours.Length];
                    if (hour == null || since >= hour.TotalHours) continue;
                    float[] add = hour.SnowAccumulationByRegionCorner.Data;
                    for (int k = 0; k < add.Length; k++) total[k] = GameMath.Clamp(total[k] + add[k], -limit, limit);
                    until = Math.Max(until, hour.TotalHours);
                }
            }
            if (until == since) return false;

            ICoreServerAPI api = depth.Api;
            int regionSize = api.WorldManager.RegionSize;
            int seaLevel = api.World.SeaLevel;
            float above = api.World.BlockAccessor.MapSizeY - seaLevel;
            DeepSnowChunk update = new DeepSnowUpdate(depth, mc, chunkPos).Run((x, y, z) => sum.GetAvgSnowAccumByRegionCorner(
                x % regionSize / (float)regionSize, GameMath.Clamp((y - seaLevel) / above, 0f, 1f), z % regionSize / (float)regionSize));

            if (update != null)
            {
                update.LastSnowAccumUpdateTotalHours = until;
                update.Coords = chunkPos.Copy();
            }
            __result = update;
            return false;
        }
    }

    /// <summary>Applies our updates on the main thread, after the (empty) vanilla part of them.</summary>
    [HarmonyPatch(typeof(WeatherSimulationSnowAccum), "processBlockUpdates")]
    public static class ProcessBlockUpdatesPatch
    {
        public static void Postfix(IMapChunk mc, UpdateSnowLayerChunk updateChunk, IBulkBlockAccessor ba)
        {
            if (!(updateChunk is DeepSnowChunk deep)) return;
            if (deep.Buried != null) mc.SetModdata(DeepSnowUpdate.BuriedKey, deep.Buried.Count == 0 ? Array.Empty<byte>() : Vintagestory.API.Util.SerializerUtil.Serialize(deep.Buried));
            foreach (DeepSnowChunk.BlockChange change in deep.Changes)
            {
                // Someone may have built or dug here since the snow thread looked.
                if (ba.GetBlock(change.Pos).Id == change.OldId) ba.ExchangeBlock(change.NewId, change.Pos);
            }
        }
    }
}

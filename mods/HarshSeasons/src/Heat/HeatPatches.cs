using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>A warm room warms you wherever you stand in it, even after the fire is out.</summary>
    [HarmonyPatch(typeof(EntityBehaviorBodyTemperature), "getNearHeatSourceStrength")]
    public static class WarmRoomPatch
    {
        private const float WarmFrom = 8f, FullyWarmAt = 20f, FullStrength = 4f;

        public static void Postfix(EntityBehaviorBodyTemperature __instance, ref float __result)
        {
            Entity entity = __instance.entity;
            float? room = entity.Api.ModLoader.GetModSystem<RoomHeatSystem>().GetRoomTemperature(entity.Pos.AsBlockPos);
            if (room != null) __result += FullStrength * GameMath.Clamp((room.Value - WarmFrom) / (FullyWarmAt - WarmFrom), 0f, 1f);
        }
    }

    /// <summary>Food in a heated room spoils as it would at that temperature outside.</summary>
    [HarmonyPatch(typeof(InWorldContainer), nameof(InWorldContainer.GetPerishRate))]
    public static class WarmRoomPerishPatch
    {
        public static void Postfix(ICoreAPI ___Api, Vintagestory.GameContent.PositionProviderDelegate ___positionProvider, ref float __result)
        {
            RoomHeatSystem heat = ___Api.ModLoader.GetModSystem<RoomHeatSystem>();
            if (!heat.Config.WarmRoomsSpoilFood) return;
            float? room = heat.GetRoomTemperature(___positionProvider());
            if (room == null) return;

            // The vanilla curve, with the room's temperature. Never slower than vanilla, so cellars keep their own rules.
            float atRoom = Math.Max(0.1f, Math.Min(2.4f, (float)Math.Pow(3, room.Value / 19f - 1.2f) - 0.1f));
            __result = Math.Max(__result, atRoom);
        }
    }
}

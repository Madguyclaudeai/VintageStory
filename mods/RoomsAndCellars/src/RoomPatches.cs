using System;
using System.Collections.Generic;
using HarmonyLib;
using OverhaulCore.Rooms;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RoomsAndCellars
{
    /// <summary>The game's own room lookup answers with ours for rooms, so everything that uses it gets big rooms and our door rules.</summary>
    [HarmonyPatch(typeof(RoomRegistry), nameof(RoomRegistry.GetRoomForPosition))]
    public static class RoomLookupPatch
    {
        private const string MemoKey = "roomsandcellars:gameroom";

        /// <summary>Set while the game searches a room for heat sources around a player, which looks at every block of the room.</summary>
        [ThreadStatic] internal static BlockPos HeatSearchAround;
        [ThreadStatic] private static bool askingGame;

        private const int HeatReach = 14;

        public static bool Prefix(BlockPos pos, ICoreAPI ___api, ref Room __result)
        {
            if (askingGame || RoomsSystem.Of(___api).Finder.Look(pos) is not { Kind: PlaceKind.Room } place) return true;

            AirSpace space = place.Space;
            if (!space.Memo.TryGetValue(MemoKey, out object memo)) space.Memo[MemoKey] = memo = ToGameRoom(space);
            __result = (Room)memo;
            if (HeatSearchAround != null) __result = NearOnly(__result, HeatSearchAround);
            return false;
        }

        /// <summary>The game can hold on to a sealed room that has since been opened from the far side of a chunk border.</summary>
        public static void Postfix(RoomRegistry __instance, BlockPos pos, ICoreAPI ___api, Dictionary<long, ChunkRooms> ___roomsByChunkIndex,
            object ___roomsByChunkIndexLock, bool __runOriginal, ref Room __result)
        {
            if (!__runOriginal || askingGame || __result.ExitCount > 0 || __result.AnyChunkUnloaded != 0 || __result.PosInRoom.Length <= 1) return;
            if (RoomsSystem.Of(___api).Finder.Look(pos) is not { Kind: not PlaceKind.Room }) return;

            lock (___roomsByChunkIndexLock)
            {
                foreach (ChunkRooms rooms in ___roomsByChunkIndex.Values) rooms.RemoveRoom(__result);
            }
            askingGame = true;
            try
            {
                __result = __instance.GetRoomForPosition(pos);
            }
            finally
            {
                askingGame = false;
            }
        }

        private static Room ToGameRoom(AirSpace space) => new()
        {
            ExitCount = 0,
            IsSmallRoom = Cellar.IsGameCellar(space),
            CoolingWallCount = space.CoolingFaces,
            NonCoolingWallCount = space.OtherFaces,
            SkylightCount = space.SunnyColumns,
            NonSkylightCount = space.DarkColumns,
            AnyChunkUnloaded = space.Incomplete ? 1 : 0,
            Location = space.Box,
            PosInRoom = space.Cells
        };

        private static Room NearOnly(Room room, BlockPos pos)
        {
            Cuboidi box = room.Location;
            if (box.X2 - box.X1 < HeatReach && box.Y2 - box.Y1 < HeatReach && box.Z2 - box.Z1 < HeatReach) return room;
            return new Room
            {
                CoolingWallCount = room.CoolingWallCount,
                NonCoolingWallCount = room.NonCoolingWallCount,
                SkylightCount = room.SkylightCount,
                NonSkylightCount = room.NonSkylightCount,
                PosInRoom = Array.Empty<byte>(),
                Location = new Cuboidi(
                    Math.Max(box.X1, pos.X - HeatReach), Math.Max(box.Y1, pos.Y - HeatReach), Math.Max(box.Z1, pos.Z - HeatReach),
                    Math.Min(box.X2, pos.X + HeatReach), Math.Min(box.Y2, pos.Y + HeatReach), Math.Min(box.Z2, pos.Z + HeatReach))
            };
        }
    }

    [HarmonyPatch(typeof(EntityBehaviorBodyTemperature), "getNearHeatSourceStrength")]
    public static class HeatSearchPatch
    {
        public static void Prefix(EntityBehaviorBodyTemperature __instance) => RoomLookupPatch.HeatSearchAround = __instance.entity.Pos.AsBlockPos;

        public static void Finalizer() => RoomLookupPatch.HeatSearchAround = null;
    }

    /// <summary>Food in a room spoils by our cellar rules. Elsewhere the game's own rules stay.</summary>
    [HarmonyPatch(typeof(InWorldContainer), nameof(InWorldContainer.GetPerishRate))]
    public static class PerishPatch
    {
        public static bool Prefix(ICoreAPI ___Api, Vintagestory.GameContent.PositionProviderDelegate ___positionProvider, ref float __result)
        {
            BlockPos pos = ___positionProvider();
            RoomsSystem rooms = RoomsSystem.Of(___Api);
            if (rooms.Finder.Look(pos) is not { Kind: PlaceKind.Room } place) return true;
            __result = PerishRate(___Api, rooms.CellarOf(place.Space), pos);
            return false;
        }

        public static float PerishRate(ICoreAPI api, Cellar cellar, BlockPos pos)
        {
            BlockPos seaLevel = pos.Copy();
            seaLevel.Y = api.World.SeaLevel;
            float outside = api.World.BlockAccessor.GetClimateAt(seaLevel, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, api.World.Calendar.TotalDays).Temperature;
            return cellar.PerishRate(outside, api.World.BlockAccessor.GetLightLevel(pos, EnumLightLevelType.OnlySunLight));
        }
    }

    /// <summary>A roof without walls halves the extra hunger from cold.</summary>
    [HarmonyPatch(typeof(EntityBehaviorHunger), "SlowTick")]
    public static class ColdHungerPatch
    {
        private const string Stat = "hungerrate", Code = "resistcold";

        public static void Postfix(EntityBehaviorHunger __instance)
        {
            Entity entity = __instance.entity;
            if (!entity.Stats[Stat].ValuesByKey.TryGetValue(Code, out var cold) || cold.Value <= 0) return;
            RoomsSystem rooms = RoomsSystem.Of(entity.Api);
            if (rooms.Finder.Look(entity.Pos.AsBlockPos) is not { Kind: PlaceKind.Sheltered }) return;
            entity.Stats.Set(Stat, Code, cold.Value * rooms.Config.ShelteredColdHunger, true);
        }
    }

    /// <summary>Things dry on shelves under a roof at a speed between indoors and outdoors.</summary>
    [HarmonyPatch]
    public static class DryingPatch
    {
        /// <summary>The game multiplies its rate by this to undo another factor.</summary>
        private const float GameOffset = 4f;

        public static IEnumerable<System.Reflection.MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(BlockEntityShelf), "Inv_OnAcquireTransitionSpeed");
            yield return AccessTools.Method(typeof(BEBehaviorDisplay), "Inv_OnAcquireTransitionSpeed");
        }

        public static void Postfix(object __instance, EnumTransitionType transType, ref float __result)
        {
            if (transType is not (EnumTransitionType.Dry or EnumTransitionType.Melt)) return;
            BlockEntity be = __instance as BlockEntity ?? (__instance as BlockEntityBehavior)?.Blockentity;
            if (be?.Api == null) return;
            RoomsSystem rooms = RoomsSystem.Of(be.Api);
            if (rooms.Finder.Look(be.Pos) is not { Kind: PlaceKind.Sheltered }) return;
            __result = Math.Max(__result, rooms.Config.ShelteredDrying * GameOffset);
        }
    }
}

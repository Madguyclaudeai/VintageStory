using HarmonyLib;
using OverhaulCore.Rooms;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RoomsAndCellars
{
    /// <summary>Applies the shared room check to the game's cellars, greenhouses and shelter.</summary>
    public class RoomsSystem : ModSystem
    {
        private static readonly object patchLock = new();
        private static Harmony harmony;
        private static int users;

        private ICoreAPI api;

        public RoomFinder Finder { get; private set; }
        public RoomsConfig Config { get; private set; }

        public override double ExecuteOrder() => 0.2;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            Finder = api.ModLoader.GetModSystem<RoomFinder>();
            Config = RoomsConfig.Load(api);

            api.RegisterBlockClass("RoomCurtain", typeof(BlockCurtain));
            api.RegisterBlockClass("IcePit", typeof(BlockIcePit));
            api.RegisterBlockEntityClass("IcePit", typeof(BlockEntityIcePit));

            // In singleplayer, server and client share the patches.
            lock (patchLock)
            {
                if (users++ > 0) return;
                harmony = new Harmony(Mod.Info.ModID);
                harmony.PatchAll(typeof(RoomsSystem).Assembly);
            }
        }

        public override void StartServerSide(ICoreServerAPI sapi) => Config.Share(sapi);

        public override void Dispose()
        {
            lock (patchLock)
            {
                if (api == null || --users > 0) return;
                harmony.UnpatchAll(harmony.Id);
                harmony = null;
            }
        }

        public RoomUpgrades UpgradesOf(AirSpace space) => new(api, Finder, space);

        public Cellar CellarOf(AirSpace space) => new(space, UpgradesOf(space), Config);

        /// <summary>Degrees a greenhouse adds for a plant or hive at this position.</summary>
        public float GreenhouseBonus(BlockPos pos)
        {
            if (Finder.Look(pos) is not { } place) return 0;
            if (place.Kind == PlaceKind.Room)
            {
                if (place.Space.SunnyColumns <= place.Space.DarkColumns) return 0;
                return GreenhousePatches.GameBonus + (UpgradesOf(place.Space).WaterJars ? Config.WaterJarBonus : 0);
            }
            if (place.Kind != PlaceKind.Sheltered) return 0;
            bool sunny = api.World.BlockAccessor.GetLightLevel(pos, EnumLightLevelType.OnlySunLight) >= api.World.SunBrightness - 1;
            return sunny ? Config.ShelteredGlassBonus : 0;
        }

        public static RoomsSystem Of(ICoreAPI api) => api.ModLoader.GetModSystem<RoomsSystem>();
    }
}

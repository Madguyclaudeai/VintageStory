using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Irrigation
{
    /// <summary>Settings, in ModConfig/irrigation.json.</summary>
    public class IrrigationConfig
    {
        /// <summary>How many blocks water runs along ditches and aqueducts from where it enters.</summary>
        public int MaxChannelLength = 200;

        /// <summary>
        /// Moisture a running ditch keeps farmland at, 1, 2, 3 and 4 blocks away. A pond in vanilla gives 0.75, 0.5, 0.25 and 0.
        /// </summary>
        public float[] DitchMoisture = { 0.9f, 0.75f, 0.6f, 0.45f };

        /// <summary>How many times faster than vanilla (4 days) farmland dries out in the hottest, driest climates. 1 turns it off.</summary>
        public float MaxDryingMultiplier = 3f;

        /// <summary>Drying speeds up from the first temperature (°C) and reaches full effect at the second.</summary>
        public float DryingFromTemperature = 15f, DryingFullTemperature = 32f;

        /// <summary>Drying speeds up where yearly rainfall (0 to 1) is under the first value and reaches full effect at the second.</summary>
        public float DryingBelowRainfall = 0.45f, DryingFullRainfall = 0.15f;

        /// <summary>Rice this close to a running ditch stands in water.</summary>
        public int PaddyReach = 2;

        /// <summary>How much faster flooded rice grows (0.25 = 25%).</summary>
        public float PaddyGrowthBonus = 0.25f;

        public int MaxScrewSegments = 8;
        public float MinScrewSpeed = 0.1f;
    }

    public class IrrigationModSystem : ModSystem
    {
        public const string HarmonyId = "irrigation";
        public static IrrigationConfig Config = new IrrigationConfig();

        Harmony harmony;

        public override void StartPre(ICoreAPI api)
        {
            // The server's settings reach clients through the world config, so info text matches the server.
            if (api.Side != EnumAppSide.Server) return;
            try { Config = api.LoadModConfig<IrrigationConfig>("irrigation.json") ?? new IrrigationConfig(); }
            catch (Exception e)
            {
                api.Logger.Error("[irrigation] Can't read ModConfig/irrigation.json, using defaults: {0}", e.Message);
                Config = new IrrigationConfig();
                return;
            }
            api.StoreModConfig(Config, "irrigation.json");
        }

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("Irrigation.BlockChannel", typeof(BlockChannel));
            api.RegisterBlockClass("Irrigation.BlockDitch", typeof(BlockDitch));
            api.RegisterBlockClass("Irrigation.BlockDitchGate", typeof(BlockDitchGate));
            api.RegisterBlockClass("Irrigation.BlockNoria", typeof(BlockNoria));
            api.RegisterBlockClass("Irrigation.BlockWaterScrew", typeof(BlockWaterScrew));
            api.RegisterBlockEntityClass("Irrigation.Noria", typeof(BlockEntityNoria));
            api.RegisterBlockEntityClass("Irrigation.WaterScrew", typeof(BlockEntityWaterScrew));
            api.RegisterCollectibleBehaviorClass("Irrigation.DigDitch", typeof(BehaviorDigDitch));

            // In single player client and server share the process: patch once.
            if (!Harmony.HasAnyPatches(HarmonyId))
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(IrrigationModSystem).Assembly);
            }
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            var wc = sapi.World.Config;
            wc.SetFloat("irrigationMaxDrying", Config.MaxDryingMultiplier);
            wc.SetInt("irrigationPaddyReach", Config.PaddyReach);
            wc.SetFloat("irrigationPaddyBonus", Config.PaddyGrowthBonus);
            wc.SetInt("irrigationMaxScrew", Config.MaxScrewSegments);
            IrrigationTest.Register(sapi);
        }

        public override void StartClientSide(Vintagestory.API.Client.ICoreClientAPI capi)
        {
            var wc = capi.World.Config;
            Config.MaxDryingMultiplier = wc.GetFloat("irrigationMaxDrying", Config.MaxDryingMultiplier);
            Config.PaddyReach = wc.GetInt("irrigationPaddyReach", Config.PaddyReach);
            Config.PaddyGrowthBonus = wc.GetFloat("irrigationPaddyBonus", Config.PaddyGrowthBonus);
            Config.MaxScrewSegments = wc.GetInt("irrigationMaxScrew", Config.MaxScrewSegments);
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
            PaddyWater.Reset();
        }
    }
}

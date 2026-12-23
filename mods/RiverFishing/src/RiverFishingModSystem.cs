using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RiverFishing
{
    /// <summary>ModConfig/riverfishing.json, read on the server.</summary>
    public class FishingConfig
    {
        /// <summary>How much good spots help. 0 = spots make no difference, 1 = as designed, 2 = double.</summary>
        public float SpotBonus = 1f;
        /// <summary>In running water, how often the catch is a river-only fish.</summary>
        public float RiverFishShare = 0.45f;
        public bool SeasonalRuns = true;
        /// <summary>Fish a day in one trap in a river, before spot, run and weir bonuses. Still water gives half.</summary>
        public float TrapFishPerDay = 1f;
        public int TrapCapacity = 4;
        /// <summary>Each connected weir panel adds this much to the trap's catch, up to eight panels.</summary>
        public float WeirBonusPerPanel = 0.1f;
        /// <summary>Tell players once per kind when they find a good spot.</summary>
        public bool SpotHints = true;
    }

    public class RiverFishingModSystem : ModSystem
    {
        public const string Domain = "riverfishing";

        public static FishingConfig Config { get; private set; } = new FishingConfig();

        private Harmony harmony;

        /// <summary>Which fish live where; server only.</summary>
        public FishStock Stock { get; private set; }

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("RiverFishing.BlockFishTrap", typeof(BlockFishTrap));
            api.RegisterBlockClass("RiverFishing.BlockWeir", typeof(BlockWeir));
            api.RegisterBlockEntityClass("RiverFishing.FishTrap", typeof(BlockEntityFishTrap));
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            const string file = "riverfishing.json";
            try
            {
                Config = api.LoadModConfig<FishingConfig>(file) ?? new FishingConfig();
                api.StoreModConfig(Config, file);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read " + file + ", using the defaults: " + e.Message);
                Config = new FishingConfig();
            }

            Stock = new FishStock(api, Mod.Logger);
            // Only the server decides what bites.
            harmony = new Harmony(Mod.Info.ModID);
            harmony.PatchAll(typeof(RiverFishingModSystem).Assembly);
            new FishingTestCommand(api, this).Register();
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(Mod.Info.ModID);
            harmony = null;
        }
    }
}

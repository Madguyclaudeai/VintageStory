using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace HarshSeasons
{
    /// <summary>Registers the blocks, reads the config and applies the patches. Runs before the systems that use them.</summary>
    public class HarshSeasonsModSystem : ModSystem
    {
        private const string ConfigFile = "harshseasons.json";
        private const string HarmonyId = "harshseasons";

        private static int patchUsers;
        private Harmony harmony;

        public HarshConfig Config { get; private set; } = new HarshConfig();

        public override double ExecuteOrder() => 0.05;

        public override void Start(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Server) LoadConfig(api);

            api.RegisterBlockClass("HarshSeasons.BlockFireplace", typeof(BlockFireplace));
            api.RegisterBlockClass("HarshSeasons.BlockFlue", typeof(BlockFlue));
            api.RegisterBlockEntityClass("HarshSeasons.Fireplace", typeof(BlockEntityFireplace));
            api.RegisterBlockEntityBehaviorClass("HarshSeasons.FirepitFire", typeof(BEBehaviorFirepitFire));

            // In singleplayer client and server share the process, so patch once and unpatch with the last one out.
            if (patchUsers++ == 0)
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(HarshSeasonsModSystem).Assembly);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            new HarshSeasonsTestCommand(api).Register();
        }

        public override void Dispose()
        {
            if (patchUsers > 0 && --patchUsers == 0) new Harmony(HarmonyId).UnpatchAll(HarmonyId);
        }

        private void LoadConfig(ICoreAPI api)
        {
            try
            {
                Config = api.LoadModConfig<HarshConfig>(ConfigFile) ?? new HarshConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read " + ConfigFile + ", using the defaults:");
                Mod.Logger.Error(e);
                Config = new HarshConfig();
            }
        }
    }
}

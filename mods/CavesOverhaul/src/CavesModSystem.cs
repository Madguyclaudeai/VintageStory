using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace CavesOverhaul
{
    /// <summary>Settings and class registration. Loads before the game's own world generation.</summary>
    public class CavesModSystem : ModSystem
    {
        const string ConfigFile = "cavesoverhaul.json";

        /// <summary>The game's own value: it is static, so it must be restored when a world closes.</summary>
        double vanillaTunnels = -1;

        public CavesConfig Config { get; private set; } = new CavesConfig();

        public override double ExecuteOrder() => 0.01;

        public override void StartPre(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            try
            {
                Config = api.LoadModConfig<CavesConfig>(ConfigFile) ?? new CavesConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                // Leave the broken file for its owner to fix.
                Mod.Logger.Error("ModConfig/{0} could not be read, using defaults: {1}", ConfigFile, e.Message);
                Config = new CavesConfig();
            }
        }

        public override void Start(ICoreAPI api) => api.RegisterBlockClass("CavesOverhaul.BlockIcicle", typeof(BlockIcicle));

        public override void StartServerSide(ICoreServerAPI api)
        {
            vanillaTunnels = TerraGenConfig.CavesPerChunkColumn;
            TerraGenConfig.CavesPerChunkColumn = vanillaTunnels * Math.Max(0, Config.VanillaTunnels);
        }

        public override void Dispose()
        {
            if (vanillaTunnels >= 0) TerraGenConfig.CavesPerChunkColumn = vanillaTunnels;
        }
    }
}

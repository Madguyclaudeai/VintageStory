using System;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace GeologyProspecting
{
    /// <summary>Settings and class registration. Loads before the game's own world generation.</summary>
    public class GeologyModSystem : ModSystem
    {
        const string ConfigFile = "geologyprospecting.json";

        public GeologyConfig Config { get; private set; } = new GeologyConfig();

        public override double ExecuteOrder() => 0.01;

        public override void StartPre(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            try
            {
                Config = api.LoadModConfig<GeologyConfig>(ConfigFile) ?? new GeologyConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                // Leave the broken file for its owner to fix.
                Mod.Logger.Error("ModConfig/{0} could not be read, using defaults: {1}", ConfigFile, e.Message);
                Config = new GeologyConfig();
            }
        }
    }
}

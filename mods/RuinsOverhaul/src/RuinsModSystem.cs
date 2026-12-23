using System;
using Vintagestory.API.Common;

namespace RuinsOverhaul
{
    /// <summary>Settings and class registration. Loads before the game's own world generation.</summary>
    public class RuinsModSystem : ModSystem
    {
        const string ConfigFile = "ruinsoverhaul.json";

        public RuinsConfig Config { get; private set; } = new RuinsConfig();

        public override double ExecuteOrder() => 0.01;

        public override void StartPre(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            try
            {
                Config = api.LoadModConfig<RuinsConfig>(ConfigFile) ?? new RuinsConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                // Leave the broken file for its owner to fix.
                Mod.Logger.Error("ModConfig/{0} could not be read, using defaults: {1}", ConfigFile, e.Message);
                Config = new RuinsConfig();
            }
        }

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("RuinsOverhaul.Grit", typeof(Play.BlockGrit));
            api.RegisterBlockClass("RuinsOverhaul.LooseCeiling", typeof(Play.BlockLooseCeiling));
            api.RegisterItemClass("RuinsOverhaul.OldNote", typeof(Play.ItemOldNote));
        }
    }
}

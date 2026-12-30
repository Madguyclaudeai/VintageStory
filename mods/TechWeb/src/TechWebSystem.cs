using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace TechWeb
{
    public class TechWebConfig
    {
        /// <summary>Open nodes give the small stat bonuses some of them name. Off while bonuses are being decided.</summary>
        public bool NodeStats = false;
    }

    public class TechWebSystem : ModSystem
    {
        const string ConfigFile = "techweb.json", HarmonyId = "techweb", CacheKey = "techweb-system", StatSetting = "techwebNodeStats";

        static int patchUsers;
        static Harmony harmony;

        ICoreAPI api;

        public TechWebConfig Config { get; private set; } = new();
        public WebContent Web { get; private set; }
        public WebServer Server { get; private set; }
        public WebClient Client { get; private set; }
        public FieldRegistry Fields { get; } = new();

        /// <summary>The server's setting, also known to clients.</summary>
        public bool GivesStats
        {
            get => api.World.Config.GetBool(StatSetting);
            set => api.World.Config.SetBool(StatSetting, value);
        }

        public static TechWebSystem Of(ICoreAPI api) => ObjectCacheUtil.TryGet<TechWebSystem>(api, CacheKey);

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.ObjectCache[CacheKey] = this;

            api.RegisterItemClass("TechWeb.ItemChronometer", typeof(ItemChronometer));
            api.RegisterItemClass("TechWeb.ItemWindingKey", typeof(ItemWindingKey));
            api.RegisterItemClass("TechWeb.ItemSetting", typeof(ItemSetting));
            api.RegisterBlockClass("TechWeb.BlockStabilityEngine", typeof(BlockStabilityEngine));
            api.RegisterBlockEntityBehaviorClass("TechWeb.MPStabilityEngine", typeof(BEBehaviorMPStabilityEngine));
            api.RegisterBlockEntityClass("TechWeb.StabilityEngine", typeof(BlockEntityStabilityEngine));
            api.RegisterBlockEntityClass("TechWeb.Field", typeof(BlockEntityField));

            // In singleplayer, client and server share the patched methods
            if (patchUsers++ == 0)
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(TechWebSystem).Assembly);
            }
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            Web = WebContent.Load(api);
            Mod.Logger.Notification("The web has {0} nodes.", Web.Nodes.Count);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            LoadConfig(api);
            GivesStats = Config.NodeStats;
            Server = new WebServer(api, this);
            WebCommands.Register(api, this);
        }

        public override void StartClientSide(ICoreClientAPI api) => Client = new WebClient(api, this);

        void LoadConfig(ICoreAPI api)
        {
            try
            {
                Config = api.LoadModConfig<TechWebConfig>(ConfigFile) ?? new TechWebConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read {0}, using the defaults: {1}", ConfigFile, e.Message);
                Config = new TechWebConfig();
            }
        }

        public override void Dispose()
        {
            Client?.Dispose();
            if (api == null) return;
            if (--patchUsers == 0) harmony.UnpatchAll(HarmonyId);
            api = null;
        }
    }
}

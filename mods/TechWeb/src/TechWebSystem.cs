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
        /// <summary>Recipes named by a node can't be used before it is open. Off: everything can be made from the start.</summary>
        public bool LockRecipes = true;
        /// <summary>Open nodes give their small stat bonuses.</summary>
        public bool StatBonuses = true;
    }

    public class TechWebSystem : ModSystem
    {
        const string ConfigFile = "techweb.json", HarmonyId = "techweb", CacheKey = "techweb-system";
        const string LockSetting = "techwebLockRecipes";

        static int patchUsers;
        static Harmony harmony;

        ICoreAPI api;

        public TechWebConfig Config { get; private set; } = new();
        public WebContent Web { get; private set; }
        public WebServer Server { get; private set; }
        public WebClient Client { get; private set; }
        public FieldRegistry Fields { get; } = new();

        /// <summary>The server's setting, also known to clients.</summary>
        public bool LocksRecipes => api.World.Config.GetBool(LockSetting, true);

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
            RecipeLock.Patch(harmony, api.Event.GetType());
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            Web = WebContent.Load(api);
            Mod.Logger.Notification("The web has {0} nodes.", Web.Nodes.Count);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            LoadConfig(api);
            api.World.Config.SetBool(LockSetting, Config.LockRecipes);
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

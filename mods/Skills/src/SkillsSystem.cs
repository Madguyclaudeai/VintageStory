using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Skills
{
    public class SkillsSystem : ModSystem
    {
        const string ConfigFile = "skills.json";
        const string HarmonyId = "skills";
        static int patchUsers;
        static Harmony harmony;

        ICoreAPI api;

        /// <summary>On the client this is the server's copy once the player has joined.</summary>
        public SkillsConfig Config { get; internal set; } = new();
        public SkillsContent Content { get; private set; } = new();
        public SkillsServer Server { get; private set; }
        public SkillsClient Client { get; private set; }

        public static SkillsSystem Of(ICoreAPI api) => ObjectCacheUtil.TryGet<SkillsSystem>(api, "skills-system");

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.ObjectCache["skills-system"] = this;
            api.Network.RegisterChannel("skills")
                .RegisterMessageType<SkillsPacket>()
                .RegisterMessageType<LearnPacket>()
                .RegisterMessageType<UnlearnPacket>();

            // In singleplayer, client and server share the patched methods
            if (patchUsers++ == 0)
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(SkillsSystem).Assembly);
            }
        }

        public override void AssetsLoaded(ICoreAPI api) => Content = SkillsContent.Load(api);

        public override void StartServerSide(ICoreServerAPI api)
        {
            Config = LoadConfig<SkillsConfig>(api, ConfigFile);
            Server = new SkillsServer(api, this, api.Network.GetChannel("skills"));
            SkillsCommands.Register(api, this);
        }

        public override void StartClientSide(ICoreClientAPI api) =>
            Client = new SkillsClient(api, this, api.Network.GetChannel("skills"), LoadConfig<SkillsClientConfig>(api, "skills-client.json"));

        T LoadConfig<T>(ICoreAPI api, string file) where T : class, new()
        {
            try
            {
                T config = api.LoadModConfig<T>(file) ?? new T();
                api.StoreModConfig(config, file);
                return config;
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read {0}, using the defaults: {1}", file, e.Message);
                return new T();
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

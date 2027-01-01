using System;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace Research
{
    public class ResearchSystem : ModSystem
    {
        const string ConfigFile = "research.json";
        const string HarmonyId = "research";
        static int patchUsers;
        static Harmony harmony;

        ICoreAPI api;

        /// <summary>On the client this is the server's copy once the player has joined.</summary>
        public ResearchConfig Config { get; internal set; } = new();
        public ResearchContent Content { get; private set; } = new();
        public ResearchServer Server { get; private set; }
        public ResearchClient Client { get; private set; }

        public static ResearchSystem Of(ICoreAPI api) => ObjectCacheUtil.TryGet<ResearchSystem>(api, "research-system");

        /// <summary>What a player knows. On the client, always the local player's book.</summary>
        public KnowledgeBook BookOf(string uid) => Server?.BookOf(uid) ?? Client?.Book ?? new KnowledgeBook();

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.ObjectCache["research-system"] = this;
            api.RegisterBlockEntityClass("ResearchLab", typeof(BlockEntityLab));
            api.RegisterBlockClass("ResearchLibraryDesk", typeof(BlockLibraryDesk));
            api.RegisterBlockEntityClass("ResearchLibraryDesk", typeof(BlockEntityLibraryDesk));
            api.Network.RegisterChannel("research").RegisterMessageType<KnowledgePacket>().RegisterMessageType<ExaminePacket>().RegisterMessageType<LookedPacket>()
                .RegisterMessageType<LibraryPacket>().RegisterMessageType<StudyPacket>().RegisterMessageType<CreaturePacket>().RegisterMessageType<BookmarkPacket>();

            // In singleplayer, client and server share the patched methods
            if (patchUsers++ == 0)
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(ResearchSystem).Assembly);
            }
        }

        public override void AssetsLoaded(ICoreAPI api) => Content = ResearchContent.Load(api);

        public override void StartServerSide(ICoreServerAPI api)
        {
            LoadConfig(api);
            Server = new ResearchServer(api, this, api.Network.GetChannel("research"));
            ResearchCommands.Register(api, this);
        }

        public override void StartClientSide(ICoreClientAPI api) => Client = new ResearchClient(api, this, api.Network.GetChannel("research"));

        void LoadConfig(ICoreAPI api)
        {
            try
            {
                Config = api.LoadModConfig<ResearchConfig>(ConfigFile) ?? new ResearchConfig();
                api.StoreModConfig(Config, ConfigFile);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read {0}, using the defaults: {1}", ConfigFile, e.Message);
                Config = new ResearchConfig();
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

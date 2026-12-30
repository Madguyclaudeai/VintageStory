using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace CraftingBench
{
    public class CraftingBenchSystem : ModSystem
    {
        public const string RequiredKey = "craftingbenchRequired";
        const string ModId = "craftingbench";

        static int patchUsers;
        static Harmony harmony;

        ICoreAPI api;
        BenchConfig config;

        /// <summary>After other mods have added or changed recipes in code.</summary>
        public override double ExecuteOrder() => 10;

        /// <summary>World settings reach the client by themselves.</summary>
        public static bool BenchRequired(ICoreAPI api) => api.World.Config.GetBool(RequiredKey, true);

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.RegisterBlockClass("CraftingBench.Bench", typeof(BlockCraftingBench));
            api.RegisterBlockEntityClass("CraftingBench.Bench", typeof(BlockEntityCraftingBench));

            // Single player runs both sides in one process, which needs the patches once
            if (patchUsers++ > 0) return;
            harmony = new Harmony(ModId);
            harmony.PatchAll(typeof(CraftingBenchSystem).Assembly);
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            try { config = api.LoadModConfig<BenchConfig>("craftingbench.json"); }
            catch (System.Exception e) { api.Logger.Error("[craftingbench] Could not read ModConfig/craftingbench.json, using the defaults: {0}", e.Message); }
            if (config == null) api.StoreModConfig(config = new BenchConfig(), "craftingbench.json");

            int count = new BenchRules(api, config).MarkAll();
            api.Logger.Notification("[craftingbench] {0} of {1} grid recipes need the bench", count, api.World.GridRecipes.Count);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            api.Event.SaveGameLoaded += () => api.World.Config.SetBool(RequiredKey, config.RequireBench);
            // Whatever lies on the grid is saved with the player, so nothing has to move
            api.Event.PlayerDisconnect += player => BenchSession.Forget(EnumAppSide.Server, player.PlayerUID);
            api.Event.RegisterGameTickListener(_ =>
            {
                foreach (BenchSession session in BenchSession.OnSide(EnumAppSide.Server))
                {
                    if (session.TooFar) session.End();
                }
            }, 1000);
            new BenchCommands(api).Register();
        }

        public override void Dispose()
        {
            if (api == null) return;
            foreach (BenchSession session in BenchSession.OnSide(api.Side)) BenchSession.Forget(api.Side, session.Player.PlayerUID);
            if (--patchUsers > 0) return;
            harmony?.UnpatchAll(ModId);
            harmony = null;
        }
    }
}

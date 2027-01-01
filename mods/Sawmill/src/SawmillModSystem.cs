using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace Sawmill
{
    public class SawmillModSystem : ModSystem
    {
        private ICoreAPI api;
        private SawCuts cuts;

        /// <summary>
        /// What the mill can saw. Both sides have it, so the client can filter slots too. Read on first use,
        /// because a client only knows its blocks and items once the server has sent them.
        /// </summary>
        public SawCuts Cuts => cuts ??= new SawCuts(api, Mod.Logger);

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.RegisterBlockClass("Sawmill.BlockSawmill", typeof(BlockSawmill));
            api.RegisterBlockEntityClass("Sawmill.Sawmill", typeof(BlockEntitySawmill));
            api.RegisterBlockEntityBehaviorClass("Sawmill.MPSawmill", typeof(BEBehaviorMPSawmill));
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            // Read them now, so mistakes in cut files show up in the start-up log.
            _ = Cuts;
            int halved = HandSaw.HalvePlanks(api);
            if (halved == 0) Mod.Logger.Warning("Found no hand saw recipes for planks, so sawing by hand still gives as much as the mill");
            else Mod.Logger.Notification("Sawing by hand gives half the planks now, {0} recipes", halved);
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            new SawmillTestCommand(api, this).Register();
        }
    }
}

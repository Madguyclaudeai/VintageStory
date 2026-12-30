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
            // Read them now on the server, so mistakes in cut files show up in the start-up log.
            if (api.Side == EnumAppSide.Server) _ = Cuts;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            new SawmillTestCommand(api, this).Register();
        }
    }
}

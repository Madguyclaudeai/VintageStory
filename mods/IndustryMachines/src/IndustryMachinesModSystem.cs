using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace IndustryMachines
{
    public class IndustryMachinesModSystem : ModSystem
    {
        private ICoreAPI api;
        private TextileRecipes recipes;

        /// <summary>
        /// What the machines can make. Both sides have it. Read on first use, because a client only
        /// knows its blocks and items once the server has sent them.
        /// </summary>
        public TextileRecipes Recipes => recipes ??= new TextileRecipes(api, Mod.Logger);

        public override void StartPre(ICoreAPI api)
        {
            this.api = api;
            if (api.Side != EnumAppSide.Server) return;

            // The JSON patches in patches/ look at these.
            IndustryMachinesConfig config = IndustryMachinesConfig.Load(api);
            api.World.Config.SetBool("industrymachinesSpinningWheel", config.SpinningWheel);
            api.World.Config.SetBool("industrymachinesLoom", config.Loom);
            api.World.Config.SetBool("industrymachinesShearing", config.Shearing);
        }

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("IndustryMachines.BlockTextileMachine", typeof(BlockTextileMachine));
            api.RegisterBlockEntityClass("IndustryMachines.TextileMachine", typeof(BlockEntityTextileMachine));
            api.RegisterEntityBehaviorClass(EntityBehaviorShearable.Code, typeof(EntityBehaviorShearable));
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            // Read them now on the server, so mistakes in recipe files show up in the start-up log.
            if (api.Side == EnumAppSide.Server) _ = Recipes;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            new TestCommand(api, this).Register();
        }
    }
}

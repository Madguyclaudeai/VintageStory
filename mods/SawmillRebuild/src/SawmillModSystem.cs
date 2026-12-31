using Vintagestory.API.Common;

namespace SawmillRebuild
{
    public class SawmillModSystem : ModSystem
    {
        public SawRecipes Recipes { get; private set; }

        // After the game's recipe loader, which is at 1.
        public override double ExecuteOrder() => 1.1;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("SawmillRebuildBlock", typeof(BlockSawmill));
            api.RegisterBlockEntityClass("SawmillRebuildEntity", typeof(BlockEntitySawmill));
            api.RegisterBlockEntityBehaviorClass("SawmillRebuildPower", typeof(BEBehaviorSawmillPower));
            Recipes = new SawRecipes(api);
        }

        public override void AssetsLoaded(ICoreAPI api) => Recipes.Load();

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side != EnumAppSide.Server) return;
            int changed = HandSaw.HalvePlanks(api);
            if (changed == 0) api.Logger.Warning("[sawmillrebuild] Found no hand saw recipe for planks, so sawing by hand still gives what it did");
            else api.Logger.Notification("[sawmillrebuild] A hand saw now gives half the planks ({0} recipes)", changed);
        }
    }
}

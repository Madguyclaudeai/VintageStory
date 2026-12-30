using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace StoneAge
{
    /// <summary>Adds sinew cord to what a carcass gives. Attached to animals with a hide by <see cref="StoneAgeMod"/>.</summary>
    public class EntityBehaviorSinew : EntityBehavior, IHarvestableDrops
    {
        int quantity;

        public EntityBehaviorSinew(Entity entity) : base(entity) { }

        public override void Initialize(EntityProperties properties, JsonObject attributes) => quantity = attributes["quantity"].AsInt(1);

        public ItemStack[] GetHarvestableDrops(IWorldAccessor world, BlockPos pos, IPlayer byPlayer)
        {
            Item sinew = world.GetItem(new AssetLocation("stoneage", "cord-sinew"));
            return sinew == null ? null : new[] { new ItemStack(sinew, quantity) };
        }

        public override string PropertyName() => "stoneage.sinew";
    }
}

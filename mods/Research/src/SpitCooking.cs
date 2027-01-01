using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;

namespace Research
{
    /// <summary>Food and Cooking takes plain raw food off the open fire: it needs that mod's roasting spit or frying pan. What we tell about cooking follows that.</summary>
    public static class SpitCooking
    {
        const string Spit = "foodandcooking:spit", OpenFireSetting = "openFireCooking";

        public static bool Needed(IWorldAccessor world) => world.GetBlock(new AssetLocation(Spit)) != null && !world.Config.GetAsBool(OpenFireSetting);

        /// <summary>Whether the open fire leaves this raw. Bread and what isn't food still go straight on it.</summary>
        public static bool NeededFor(IWorldAccessor world, ItemStack raw) =>
            raw?.Collectible.CombustibleProps is { RequiresContainer: false, SmeltedRatio: 1, MeltingPoint: > 0, SmeltingType: EnumSmeltType.Cook or EnumSmeltType.Bake } props
            && props.SmeltedStack?.ResolvedItemstack?.Collectible.NutritionProps is { FoodCategory: not EnumFoodCategory.Grain } && Needed(world);
    }

    /// <summary>Another text for a section of a journal page, for when a mod changes what it is about.</summary>
    public class SectionSwap
    {
        /// <summary>The block that has to be in the game.</summary>
        public string Block;
        /// <summary>Not if this true/false world setting is on.</summary>
        public string UnlessSetting;
        /// <summary>Lang key.</summary>
        public string Text;
        /// <summary>More links at the end of the page, as on the page itself.</summary>
        public Dictionary<string, string> Links = new();

        public bool Applies(IWorldAccessor world) => world.GetBlock(new AssetLocation(Block)) != null && (UnlessSetting == null || !world.Config.GetAsBool(UnlessSetting));
    }
}

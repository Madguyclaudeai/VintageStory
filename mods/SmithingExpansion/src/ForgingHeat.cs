using Vintagestory.API.Common;

namespace SmithingExpansion
{
    public static class ForgingHeat
    {
        /// <summary>The same rule as vanilla's anvil: the item's own workableTemperature, else half its melting point.</summary>
        public static float MinTemperature(IWorldAccessor world, ItemStack stack)
        {
            float half = stack.Collectible.GetMeltingPoint(world, null, new DummySlot(stack)) / 2;
            return stack.Collectible.Attributes?["workableTemperature"].AsFloat(half) ?? half;
        }
    }
}

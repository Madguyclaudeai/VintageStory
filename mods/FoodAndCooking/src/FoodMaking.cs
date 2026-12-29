using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;

namespace FoodAndCooking
{
    /// <summary>What the prep table, the pan and the spit have in common when ingredients become food.</summary>
    public static class FoodMaking
    {
        private const float ExtraTimePerBatch = 0.25f;

        /// <summary>Cooking more at once takes longer, but far less than one after the other.</summary>
        public static float ForAmount(float seconds, int amount) => seconds * (1 + ExtraTimePerBatch * (amount - 1));

        /// <summary>The food as it will come off the fire, with what went into it noted on it.</summary>
        public static ItemStack Make(MealRater rater, PrepRecipe recipe, ItemSlot[] assigned, int batches)
        {
            ItemStack made = recipe.ResolvedOutput.Clone();
            made.StackSize = recipe.Quantity * batches;
            rater.MarkDish(made, assigned.Where(s => s != null).Select(s => s.Itemstack));
            return made;
        }

        /// <summary>Old ingredients make old food: preparing something never makes it fresh again.</summary>
        public static void CarryOverFreshness(ICoreAPI api, IEnumerable<ItemSlot> ingredients, ItemStack made)
        {
            TransitionableProperties perish = made.Collectible.GetTransitionableProperties(api.World, made, null)?.FirstOrDefault(p => p.Type == EnumTransitionType.Perish);
            if (perish == null) return;

            // Salt and oil never spoil, so they must not make old meat count as half fresh.
            ItemSlot[] perishable = ingredients
                .Where(s => s?.Itemstack.Collectible.UpdateAndGetTransitionState(api.World, s, EnumTransitionType.Perish) != null).ToArray();
            CollectibleObject.CarryOverFreshness(api, perishable, new[] { made }, perish);
        }

        public static void Consume(PrepRecipe recipe, ItemSlot[] assigned, int batches)
        {
            for (int i = 0; i < assigned.Length; i++)
            {
                if (assigned[i] != null) recipe.Ingredients[i].Take(assigned[i], batches);
            }
        }

        /// <summary>There must be room for it. Set directly, as output slots refuse everything put in the normal way.</summary>
        public static void PutInOutput(IWorldAccessor world, ItemSlot output, ItemStack made)
        {
            if (output.Empty) output.Itemstack = made;
            else
            {
                // Merged outside the slot for the same reason; this averages the freshness of both stacks.
                var sink = new DummySlot(output.Itemstack);
                var op = new ItemStackMergeOperation(world, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, made.StackSize)
                {
                    SourceSlot = new DummySlot(made),
                    SinkSlot = sink
                };
                sink.Itemstack.Collectible.TryMergeStacks(op);
                output.Itemstack = sink.Itemstack;
            }
            output.MarkDirty();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>
    /// The frying pan and the spit. Put in a firepit like a cooking pot, it opens the four cooking slots and
    /// makes the food of config/firecooking/ for its job. The food lands in the firepit's output slot, no bowls
    /// needed. If no recipe fits, every slot with plain raw food cooks for itself and keeps what it becomes, so
    /// meat, fish and roots can lie side by side. Attributes: cookJob, maxBatches, firepitModel, firepitShape, firepitShapeFilled, firepitRotateY.
    /// </summary>
    public class BlockFireCooker : Block, IInFirepitMeshSupplier
    {
        private const float ExtraTimePerBatch = 0.25f;
        private const float WarmTemperature = 100;

        private string Job => Attributes["cookJob"].AsString();
        private int MaxBatches => Attributes["maxBatches"].AsInt(4);

        private FoodSystem Food => api.ModLoader.GetModSystem<FoodSystem>();

        private PrepRecipe Find(ISlotProvider cooking, out ItemSlot[] assigned, out int batches)
        {
            List<ItemSlot> filled = cooking.Slots.Where(s => !s.Empty).ToList();
            PrepRecipe recipe = Food.FireCooking.Find(Job, filled, out assigned, out batches);
            batches = Math.Min(batches, MaxBatches);
            return batches > 0 ? recipe : null;
        }

        /// <summary>The slots that cook for themselves. Only asked when no recipe fits.</summary>
        private List<ItemSlot> Plain(ISlotProvider cooking) => FireFood.CookableSlots(api.World, cooking.Slots);

        private static float ForAmount(float seconds, int amount) => seconds * (1 + ExtraTimePerBatch * (amount - 1));

        /// <summary>The food as it will come off the fire, with what went into it noted on it.</summary>
        private ItemStack Make(PrepRecipe recipe, ItemSlot[] assigned, int batches)
        {
            ItemStack made = recipe.ResolvedOutput.Clone();
            made.StackSize = recipe.Quantity * batches;
            Food.Rater.MarkDish(made, assigned.Where(s => s != null).Select(s => s.Itemstack));
            return made;
        }

        private bool HasRoom(ItemStack made, ItemStack output)
        {
            return output == null || output.Equals(api.World, made, GlobalConstants.IgnoredStackAttributes)
                && output.StackSize + made.StackSize <= made.Collectible.MaxStackSize;
        }

        public override bool CanSmelt(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemStack inputStack, ItemStack outputStack)
        {
            PrepRecipe recipe = Find(cookingSlotsProvider, out ItemSlot[] assigned, out int batches);
            return recipe == null ? Plain(cookingSlotsProvider).Count > 0 : HasRoom(Make(recipe, assigned, batches), outputStack);
        }

        public override float GetMeltingDuration(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot)
        {
            PrepRecipe recipe = Find(cookingSlotsProvider, out _, out int batches);
            if (recipe != null) return ForAmount(recipe.Seconds, batches);
            return Plain(cookingSlotsProvider).Select(s => ForAmount(FireFood.Seconds(world, s), s.StackSize)).DefaultIfEmpty(30).Max();
        }

        public override float GetMeltingPoint(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot)
        {
            return Find(cookingSlotsProvider, out _, out _)?.Temperature
                ?? Plain(cookingSlotsProvider).Select(s => FireFood.Temperature(world, s)).DefaultIfEmpty(WarmTemperature).Max();
        }

        public override void DoSmelt(IWorldAccessor world, ISlotProvider cookingSlotsProvider, ItemSlot inputSlot, ItemSlot outputSlot)
        {
            PrepRecipe recipe = Find(cookingSlotsProvider, out ItemSlot[] assigned, out int batches);
            if (recipe == null)
            {
                foreach (ItemSlot slot in Plain(cookingSlotsProvider)) FireFood.CookInPlace(world, cookingSlotsProvider, slot);
                return;
            }
            ItemStack made = Make(recipe, assigned, batches);
            if (!HasRoom(made, outputSlot.Itemstack)) return;

            float temperature = assigned.Where(s => s != null).Min(s => s.Itemstack.Collectible.GetTemperature(world, s.Itemstack));
            FoodMaking.CarryOverFreshness(api, assigned, made);
            FoodMaking.Consume(recipe, assigned, batches);
            made.Collectible.SetTemperature(world, made, temperature);
            FoodMaking.PutInOutput(world, outputSlot, made);
        }

        /// <summary>The line in the firepit's window.</summary>
        public string OutputText(ISlotProvider cooking, ItemStack output)
        {
            if (cooking.Slots.All(s => s.Empty)) return Lang.Get("foodandcooking:cook-empty-" + Job);
            PrepRecipe recipe = Find(cooking, out ItemSlot[] assigned, out int batches);
            if (recipe == null) return PlainText(cooking);
            ItemStack made = Make(recipe, assigned, batches);
            return Lang.Get(HasRoom(made, output) ? "foodandcooking:prep-makes" : "foodandcooking:prep-full", made.StackSize, made.GetName());
        }

        private string PlainText(ISlotProvider cooking)
        {
            List<ItemSlot> plain = Plain(cooking);
            if (plain.Count > 0)
            {
                return Lang.Get("foodandcooking:cook-plain", string.Join(", ", plain.Select(s =>
                {
                    ItemStack cooked = FireFood.Cooked(api.World, s.Itemstack);
                    return Lang.Get("foodandcooking:cook-plain-part", s.StackSize * cooked.StackSize, cooked.GetName());
                })));
            }
            bool done = cooking.Slots.All(s => s.Empty || Food.IsCookedFood(s.Itemstack.Collectible));
            return Lang.Get("foodandcooking:cook-" + (done ? "done" : "nomatch-" + Job));
        }

        /// <summary>Shows food in it as soon as something is in the cooking slots.</summary>
        public MeshData GetMeshWhenInFirepit(ItemStack stack, IWorldAccessor world, BlockPos pos, ref EnumFirepitModel firepitModel)
        {
            firepitModel = Attributes["firepitModel"].AsObject(EnumFirepitModel.Wide);
            bool filled = (world.BlockAccessor.GetBlockEntity(pos) as BlockEntityFirepit)?.otherCookingSlots.Any(s => !s.Empty) == true;
            string shape = Attributes[filled ? "firepitShapeFilled" : "firepitShape"].AsString();

            var meshes = ObjectCacheUtil.GetOrCreate(api, "foodandcooking-firepitmeshes", () => new Dictionary<string, MeshData>());
            string key = Code + "|" + shape;
            if (!meshes.TryGetValue(key, out MeshData mesh))
            {
                AssetLocation path = AssetLocation.Create(shape, Code.Domain).WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json");
                var turn = new Vec3f(0, Attributes["firepitRotateY"].AsFloat(), 0);
                ((ICoreClientAPI)api).Tesselator.TesselateShape(this, Vintagestory.API.Common.Shape.TryGet(api, path), out mesh, turn);
                meshes[key] = mesh;
            }
            return mesh;
        }
    }
}

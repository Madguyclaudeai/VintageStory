using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace SmithingExpansion
{
    /// <summary>One entry of a config/smelting/*.json file.</summary>
    public class SmeltingRecipeJson
    {
        public string Machine;
        /// <summary>Item code or wildcard. Leave out to use <see cref="SmeltsInto"/>.</summary>
        public string Input;
        public int InputQuantity = 1;
        /// <summary>Takes everything vanilla smelts into this item, at vanilla's quantity times <see cref="OreFactor"/>.</summary>
        public string SmeltsInto;
        public float OreFactor = 1;
        /// <summary>Codes or wildcards; one of them is used up per piece. Leave out if none is needed.</summary>
        public string[] Flux;
        public string Output;
        public int OutputQuantity = 1;
        public float OutputTemperature = 900;
        /// <summary>Byproduct, one per piece. Optional.</summary>
        public string Slag;
        public int PiecesPerFuel = 1;
        /// <summary>Air for one piece. A large bellows at axle speed 1 gives 0.35 per second.</summary>
        public float Air = 10;
    }

    public class SmeltingRecipe
    {
        public SmeltingRecipeJson Json;
        public CollectibleObject Input;
        public int InputQuantity;
        public ItemStack Output;
        public ItemStack Slag;
    }

    /// <summary>What the blast furnace and the finery forge make, from every mod's config/smelting/ folder.</summary>
    public class SmeltingRecipes
    {
        private readonly List<SmeltingRecipe> recipes = new();

        public SmeltingRecipes(ICoreAPI api, ILogger logger)
        {
            foreach (var (file, entries) in api.Assets.GetMany<SmeltingRecipeJson[]>(logger, "config/smelting/"))
            {
                foreach (SmeltingRecipeJson json in entries) Resolve(api, logger, file, json);
            }
        }

        private void Resolve(ICoreAPI api, ILogger logger, AssetLocation file, SmeltingRecipeJson json)
        {
            ItemStack output = Stack(api, json.Output, json.OutputQuantity);
            if (output == null || json.Input == null && json.SmeltsInto == null)
            {
                logger.Error("{0}: a recipe for {1} has no input or an unknown output, skipping it", file, json.Output);
                return;
            }

            var input = json.Input == null ? null : new AssetLocation(json.Input);
            var smelted = json.SmeltsInto == null ? null : new AssetLocation(json.SmeltsInto);
            int before = recipes.Count;
            foreach (CollectibleObject obj in api.World.Collectibles)
            {
                if (obj?.Code == null) continue;
                int quantity;
                if (input != null)
                {
                    if (!WildcardUtil.Match(input, obj.Code)) continue;
                    quantity = json.InputQuantity;
                }
                else
                {
                    CombustibleProperties props = obj.CombustibleProps;
                    if (props?.SmeltedStack?.Code == null || !props.SmeltedStack.Code.Equals(smelted)) continue;
                    quantity = (int)System.Math.Ceiling(props.SmeltedRatio * json.OreFactor);
                }
                recipes.Add(new SmeltingRecipe
                {
                    Json = json,
                    Input = obj,
                    InputQuantity = System.Math.Max(1, quantity),
                    Output = output,
                    Slag = json.Slag == null ? null : Stack(api, json.Slag, 1)
                });
            }
            if (recipes.Count == before) logger.Warning("{0}: nothing matches the input of the recipe for {1}", file, json.Output);
        }

        private static ItemStack Stack(ICoreAPI api, string code, int quantity)
        {
            if (code == null) return null;
            Item item = api.World.GetItem(new AssetLocation(code));
            return item == null ? null : new ItemStack(item, quantity);
        }

        public SmeltingRecipe Find(string machine, ItemStack stack)
        {
            return stack == null ? null : recipes.FirstOrDefault(r => r.Json.Machine == machine && r.Input == stack.Collectible);
        }

        public bool UsesFlux(string machine) => recipes.Any(r => r.Json.Machine == machine && r.Json.Flux != null);

        public bool IsFlux(string machine, ItemStack stack)
        {
            return stack != null && recipes.Any(r => r.Json.Machine == machine && Takes(r, stack));
        }

        public static bool Takes(SmeltingRecipe recipe, ItemStack flux)
        {
            return recipe.Json.Flux?.Any(code => WildcardUtil.Match(new AssetLocation(code), flux.Collectible.Code)) == true;
        }

        /// <summary>The same fuels vanilla's bloomery takes: charcoal, coke and anything as hot.</summary>
        public static bool IsFuel(ItemStack stack) => stack?.Collectible.CombustibleProps is { BurnTemperature: >= 1200, BurnDuration: > 30 };
    }
}

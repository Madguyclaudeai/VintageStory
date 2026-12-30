using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>What goes together, from every mod's config/foodpairings/*.json.</summary>
    public class PairingFile
    {
        /// <summary>Kinds of food, such as fish or game, and the codes that count as one.</summary>
        public Dictionary<string, string[]> Kinds = new Dictionary<string, string[]>();
        /// <summary>Item code of a sauce, and the kinds it goes well with.</summary>
        public Dictionary<string, string[]> Sauces = new Dictionary<string, string[]>();
    }

    /// <summary>
    /// Sauces are made on their own and added to finished food. Any sauce counts as seasoning and as one more
    /// ingredient; one that suits the food adds a level on top. Nothing is ever worse for a sauce.
    /// </summary>
    public class SaucePairings
    {
        /// <summary>One portion is enough for this many pieces of food.</summary>
        public const int PiecesPerPortion = 4;
        private const string SauceKey = "foodSauce";
        private const string MainKindKey = "foodKind";

        private readonly Dictionary<string, List<AssetLocation>> kinds = new Dictionary<string, List<AssetLocation>>();
        private readonly Dictionary<string, HashSet<string>> goesWith = new Dictionary<string, HashSet<string>>();

        public SaucePairings(ICoreAPI api, ILogger logger)
        {
            foreach (var file in api.Assets.GetMany<PairingFile>(logger, "config/foodpairings/"))
            {
                foreach (var kind in file.Value.Kinds)
                {
                    if (!kinds.TryGetValue(kind.Key, out var codes)) kinds[kind.Key] = codes = new List<AssetLocation>();
                    codes.AddRange(kind.Value.Select(c => AssetLocation.Create(c, file.Key.Domain)));
                }
                foreach (var sauce in file.Value.Sauces)
                {
                    string code = AssetLocation.Create(sauce.Key, file.Key.Domain).ToString();
                    if (!goesWith.TryGetValue(code, out var liked)) goesWith[code] = liked = new HashSet<string>();
                    liked.UnionWith(sauce.Value);
                }
            }
        }

        public IEnumerable<string> Sauces => goesWith.Keys;
        public IEnumerable<string> Kinds => kinds.Keys;
        public IEnumerable<string> LikedBy(string sauce) => goesWith.TryGetValue(sauce, out var liked) ? liked : Enumerable.Empty<string>();
        public bool Fits(string sauce, string kind) => LikedBy(sauce).Contains(kind);

        public string[] KindsOf(IEnumerable<ItemStack> stacks)
        {
            return stacks.Where(s => s?.Collectible?.Code != null)
                .SelectMany(s => s.Attributes?.GetString(MainKindKey) is string main ? new[] { main } : KindsOf(s.Collectible.Code)).Distinct().ToArray();
        }

        private IEnumerable<string> KindsOf(AssetLocation code) => kinds.Where(k => k.Value.Any(pattern => WildcardUtil.Match(pattern, code))).Select(k => k.Key);

        /// <summary>A skewer can be of poultry or red meat. Notes which, if its code does not say so.</summary>
        public void MarkMain(ItemStack dish, ItemStack main)
        {
            string kind = main == null ? null : KindsOf(main.Collectible.Code).FirstOrDefault();
            if (kind != null && !KindsOf(dish.Collectible.Code).Contains(kind)) dish.Attributes.SetString(MainKindKey, kind);
        }

        /// <summary>Code of the sauce on this food, or null.</summary>
        public static string On(ItemStack food) => food?.Attributes?.GetString(SauceKey);

        /// <summary>Finished food that counts as a dish, and bowls with a meal in them. No pies: their slices are cut from one stack.</summary>
        public static bool Takes(FoodSystem system, IWorldAccessor world, ItemStack food)
        {
            if (food == null || system.Rater == null || On(food) != null || FireFood.Cooked(world, food) != null) return false;
            if (food.Collectible is BlockMeal meal) return meal is not BlockPie && meal.GetNonEmptyContents(world, food)?.Length > 0;
            return food.Collectible.NutritionProps != null && system.Rater.RateFood(food) != null;
        }

        public static int PortionsFor(ItemStack food) => (food.StackSize + PiecesPerPortion - 1) / PiecesPerPortion;

        /// <summary>Sauces the whole stack of food. False if there is too little sauce or the food takes none.</summary>
        public static bool TryAdd(FoodSystem system, IWorldAccessor world, ItemSlot food, ItemSlot sauce)
        {
            if (sauce.Itemstack?.Collectible is not ItemSauce || !Takes(system, world, food.Itemstack)) return false;
            int portions = PortionsFor(food.Itemstack);
            if (sauce.StackSize < portions) return false;

            food.Itemstack.Attributes.SetString(SauceKey, sauce.Itemstack.Collectible.Code.ToString());
            sauce.TakeOut(portions);
            food.MarkDirty();
            sauce.MarkDirty();
            return true;
        }
    }

    /// <summary>A few portions of sauce. Clicked onto finished food in the inventory, see the merge patches.</summary>
    public class ItemSauce : Item
    {
        public IWorldAccessor World => api.World;

        public override void GetHeldItemInfo(ItemSlot inSlot, System.Text.StringBuilder dsc, IWorldAccessor world, bool withDebugInfo)
        {
            base.GetHeldItemInfo(inSlot, dsc, world, withDebugInfo);
            FoodSystem food = api.ModLoader.GetModSystem<FoodSystem>();
            if (food.OwnState is PlayerFoodState state && FoodText.Tried(state, Code.ToString(), food.Pairings) is string tried) dsc.AppendLine(tried);
        }
    }
}

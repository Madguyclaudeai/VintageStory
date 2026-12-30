using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>A perk a meal can give. See config/foodperks/perks.json.</summary>
    public class PerkDef
    {
        public string Code;
        /// <summary>A player stat to change, or one of the special effects "warmth" and "breath".</summary>
        public string Effect;
        public float PerLevel;
        /// <summary>Meal recipe codes that give it ("pie" for pies). Empty = any.</summary>
        public string[] Recipes = Array.Empty<string>();
        /// <summary>At least one ingredient must match one of these. Empty = any.</summary>
        public AssetLocation[] Contains = Array.Empty<AssetLocation>();
        public bool Seasoned;
    }

    /// <summary>A lasting reward for having eaten this many different dishes.</summary>
    public class MilestoneDef
    {
        public int Dishes;
        /// <summary>A player stat, or "perkhours" / "perkslots", which improve the meal perks themselves.</summary>
        public string Effect;
        public float Value;
    }

    public class FoodPerkConfig
    {
        public float PerkHours = 8;
        public int PerkSlots = 3;
        public int PerksPerMeal = 2;
        /// <summary>Distinct ingredients needed for one more level, each.</summary>
        public int[] VarietyLevels = { 3, 5 };
        /// <summary>No meal gets past this, so there is more than one way to a very good one.</summary>
        public int MaxLevel = 5;
        /// <summary>Smallest part of a serving that counts as having eaten the dish.</summary>
        public float MinServing = 0.2f;
        public AssetLocation[] Seasonings = Array.Empty<AssetLocation>();
        /// <summary>Ingredients that are never counted, such as water.</summary>
        public AssetLocation[] Ignored = Array.Empty<AssetLocation>();
        /// <summary>Foods eaten straight from the hand that count as a dish.</summary>
        public AssetLocation[] SingleDishes = Array.Empty<AssetLocation>();
        public PerkDef[] Perks = Array.Empty<PerkDef>();
        public MilestoneDef[] Milestones = Array.Empty<MilestoneDef>();

        public PerkDef Perk(string code) => Perks.FirstOrDefault(p => p.Code == code);
    }

    /// <summary>What a meal is worth: which dish it counts as, and its perks.</summary>
    public class MealRating
    {
        public string Dish;
        public int Variety;
        public bool Seasoned;
        public int Level;
        /// <summary>Item code of the sauce on it, or null, and the kinds of food it was tried on.</summary>
        public string Sauce;
        public string[] Kinds = Array.Empty<string>();
        /// <summary>The sauce suits the food. PlainLevel is what it would be if it did not.</summary>
        public bool Paired;
        public int PlainLevel;
        public List<PerkDef> Perks = new List<PerkDef>();
    }

    public class MealRater
    {
        private const string VarietyKey = "foodVariety";
        private const string SeasonedKey = "foodSeasoned";
        private static readonly string[] States = { "-raw", "-cooked", "-cured", "-smoked" };
        private readonly FoodPerkConfig config;
        private readonly SaucePairings pairings;

        public MealRater(FoodPerkConfig config, SaucePairings pairings)
        {
            this.config = config;
            this.pairings = pairings;
        }

        /// <summary>Rates a bowl of food or a pie. Null if there is nothing to rate.</summary>
        public MealRating RateMeal(IWorldAccessor world, ItemStack meal, ItemStack[] contents)
        {
            if (meal?.Collectible is not BlockMeal block || contents == null) return null;

            string recipe = block is BlockPie ? "pie" : block.GetRecipeCode(world, meal);
            if (string.IsNullOrEmpty(recipe) || contents.Any(s => s?.Collectible.Code.Path == "rot")) return null;

            // A pie's crust would otherwise be its only common ingredient, so leave the dough out of its name.
            return Rate(recipe, contents, recipe == "pie" ? s => s.Collectible is ItemDough : null, SaucePairings.On(meal));
        }

        /// <summary>Rates a food eaten straight from the hand. Null if it does not count as a dish.</summary>
        public MealRating RateFood(ItemStack food)
        {
            if (food == null) return null;

            string dish = food.Collectible.Attributes?["foodPerk"]["dish"].AsString();
            string sauce = SaucePairings.On(food);
            if (dish != null) return Rate(dish, new[] { food }, null, sauce);
            if (!MatchesAny(config.SingleDishes, food)) return null;

            // Plain cooked meat gives no perks by itself, but with a sauce it is a small meal.
            return sauce != null ? Rate(PlainName(food), new[] { food }, null, sauce) : new MealRating { Dish = PlainName(food), Variety = 1, Level = 1, PlainLevel = 1 };
        }

        /// <summary>Notes on a dish what went into it: more ingredients and seasoning make its perks stronger.</summary>
        public void MarkDish(ItemStack dish, IEnumerable<ItemStack> ingredients)
        {
            ItemStack[] stacks = ingredients.ToArray();
            MealRating rating = Rate("", stacks, null);
            if (rating == null) return;
            pairings.MarkMain(dish, stacks[0]);
            dish.Attributes.SetInt(VarietyKey, rating.Variety);
            if (rating.Seasoned) dish.Attributes.SetBool(SeasonedKey, true);
        }

        private MealRating Rate(string recipe, ItemStack[] contents, System.Func<ItemStack, bool> notMain, string sauce = null)
        {
            var rating = new MealRating { Level = 1 };
            var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
            var seen = new HashSet<string>();
            var ingredients = contents.Where(s => s?.Collectible?.Code != null && !MatchesAny(config.Ignored, s)).ToList();

            foreach (ItemStack stack in ingredients)
            {
                var props = stack.Collectible.Attributes?["foodPerk"];
                bool seasoning = MatchesAny(config.Seasonings, stack);
                if (seasoning || props?["seasoned"].AsBool() == true || stack.Attributes.GetBool(SeasonedKey)) rating.Seasoned = true;
                if (seasoning) continue;

                string name = PlainName(stack);
                if (seen.Add(name)) rating.Variety += stack.Attributes.GetInt(VarietyKey, props?["variety"].AsInt(1) ?? 1);
                if (notMain?.Invoke(stack) != true) counts[name] = counts.GetValueOrDefault(name) + 1;
            }
            if (rating.Variety == 0) return null;

            if (sauce != null)
            {
                rating.Sauce = sauce;
                rating.Seasoned = true;
                rating.Variety++;
                rating.Kinds = pairings.KindsOf(ingredients);
                rating.Paired = rating.Kinds.Any(kind => pairings.Fits(sauce, kind));
            }
            rating.Level += config.VarietyLevels.Count(needed => rating.Variety >= needed) + (rating.Seasoned ? 1 : 0);

            rating.PlainLevel = Math.Min(config.MaxLevel, rating.Level);
            rating.Level = Math.Min(config.MaxLevel, rating.Level + (rating.Paired ? 1 : 0));

            string main = counts.Count == 0 ? "" : counts.OrderByDescending(c => c.Value).First().Key;
            rating.Dish = recipe == main ? recipe : recipe + "/" + main;
            // A dish of its own, but only if it belongs together: else every sauce on everything would count.
            if (rating.Paired) rating.Dish += "+" + sauce;
            rating.Perks = config.Perks.Where(p => Gives(p, recipe, ingredients, rating.Seasoned)).Take(config.PerksPerMeal).ToList();
            return rating;
        }

        private static bool Gives(PerkDef perk, string recipe, List<ItemStack> ingredients, bool seasoned)
        {
            if (perk.Seasoned && !seasoned) return false;
            if (perk.Recipes.Length > 0 && !perk.Recipes.Contains(recipe)) return false;
            return perk.Contains.Length == 0 || ingredients.Any(s => MatchesAny(perk.Contains, s));
        }

        private static bool MatchesAny(AssetLocation[] patterns, ItemStack stack)
        {
            return patterns.Any(p => WildcardUtil.Match(p, stack.Collectible.Code));
        }

        /// <summary>Raw and cured beef are the same ingredient as far as variety goes.</summary>
        private static string PlainName(ItemStack stack)
        {
            string path = stack.Collectible.Code.Path;
            foreach (string state in States)
            {
                if (path.EndsWith(state, StringComparison.Ordinal)) return path.Substring(0, path.Length - state.Length);
            }
            return path;
        }
    }
}

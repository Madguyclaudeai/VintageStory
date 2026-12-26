using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>One way to make something.</summary>
    public class KnownWay
    {
        public ItemStack Output;
        /// <summary>Places in the list of ingredients; each has to have been held once.</summary>
        public int[] Needs;
        /// <summary>How much of all that is used up falls to each of them. Tools aren't used up.</summary>
        public float[] Shares;
        /// <summary>What it is made with: the grid, stone, clay, an anvil or a barrel.</summary>
        public string Kind;
        public IRecipeBase Recipe;
        public CraftingRecipeIngredient[] Ingredients;
    }

    /// <summary>Something the player can make, because they have held everything it takes.</summary>
    public class Makeable
    {
        public WikiFamily Family;
        public ItemStack Example;
        /// <summary>When the last ingredient was first held.</summary>
        public double Day = double.MaxValue;
    }

    /// <summary>
    /// Finds what a player knows how to make: everything whose ingredients they have all held, at any time and not necessarily together.
    /// This only tells; every recipe works without it.
    /// </summary>
    public class KnownRecipes
    {
        readonly ICoreAPI api;
        readonly WikiFamilies families;
        List<KnownWay> ways;
        readonly List<FastSearchCraftingRecipeIngredient> ingredients = new();
        /// <summary>For each ingredient the day something that fits was first held, or infinity.</summary>
        double[] since;
        /// <summary>Ingredients that are one certain thing, and those that have to be compared.</summary>
        readonly Dictionary<CollectibleObject, List<int>> exact = new();
        readonly List<int> open = new();
        readonly Dictionary<CollectibleObject, double> held = new();
        Dictionary<string, Makeable> known;

        public KnownRecipes(ICoreAPI api, WikiFamilies families)
        {
            this.api = api;
            this.families = families;
        }

        public const string Grid = "grid";
        public int WayCount => Ways.Count;
        List<KnownWay> Ways => ways ?? Collect();

        List<KnownWay> Collect()
        {
            ways = new();
            var places = new Dictionary<FastSearchCraftingRecipeIngredient, int>();
            var things = new Dictionary<CollectibleObject, int>();

            int PlaceOfThing(CollectibleObject thing)
            {
                if (things.TryGetValue(thing, out int place)) return place;
                things[thing] = place = ingredients.Count;
                ingredients.Add(null);
                exact[thing] = new() { place };
                return place;
            }
            int PlaceOf(CraftingRecipeIngredient ingredient)
            {
                if (ingredient.MatchingType == EnumRecipeMatchType.Exact) return ingredient.ResolvedItemStack?.Collectible is CollectibleObject thing ? PlaceOfThing(thing) : -1;
                var key = new FastSearchCraftingRecipeIngredient(ingredient);
                if (places.TryGetValue(key, out int place)) return place;
                places[key] = place = ingredients.Count;
                ingredients.Add(key);
                open.Add(place);
                return place;
            }
            void Add(string kind, IRecipeBase recipe, ItemStack output, CraftingRecipeIngredient[] needs, params string[] workplaces)
            {
                if (output?.Collectible?.Code == null) return;
                var amounts = new Dictionary<int, float>();
                foreach (CraftingRecipeIngredient ingredient in needs)
                {
                    if (ingredient == null) continue;
                    int place = PlaceOf(ingredient);
                    if (place < 0) return;
                    amounts[place] = amounts.GetValueOrDefault(place) + (ingredient.IsTool || !ingredient.Consume ? 0 : Math.Max(1, ingredient.Quantity));
                    // A jug says little; the oil in it is the ingredient
                    JsonObject content = ingredient.Attributes?["liquidContainerProps"]?["requiresContent"];
                    if (content?["code"].AsString() is not string code) continue;
                    var location = AssetLocation.Create(code, ingredient.Code?.Domain ?? "game");
                    CollectibleObject liquid = content["type"].AsString() == "block" ? api.World.GetBlock(location) : api.World.GetItem(location);
                    if (liquid != null) amounts[PlaceOfThing(liquid)] = 1;
                }
                if (amounts.Count == 0) return;
                float total = Math.Max(1, amounts.Values.Sum());
                foreach (string workplace in workplaces) amounts.TryAdd(PlaceOf(new CraftingRecipeIngredient { Type = workplace == "hammer-*" ? EnumItemClass.Item : EnumItemClass.Block, Code = new AssetLocation(workplace), MatchingType = EnumRecipeMatchType.Wildcard }), 0);
                ways.Add(new KnownWay { Output = output, Needs = amounts.Keys.ToArray(), Shares = amounts.Values.Select(amount => amount / total).ToArray(), Kind = kind, Recipe = recipe, Ingredients = needs });
            }

            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                if (recipe.Enabled && recipe.ShowInCreatedBy && recipe.ResolvedIngredients != null) Add(Grid, recipe, recipe.Output?.ResolvedItemStack, recipe.ResolvedIngredients);
            }
            foreach (KnappingRecipe recipe in api.GetKnappingRecipes()) Add("knapping", recipe, recipe.Output?.ResolvedItemStack, recipe.Ingredients);
            foreach (ClayFormingRecipe recipe in api.GetClayformingRecipes()) Add("clayforming", recipe, recipe.Output?.ResolvedItemStack, recipe.Ingredients);
            foreach (SmithingRecipe recipe in api.GetSmithingRecipes()) Add("smithing", recipe, recipe.Output?.ResolvedItemStack, recipe.Ingredients, "anvil-*", "hammer-*");
            foreach (BarrelRecipe recipe in api.GetBarrelRecipes()) Add("barrel", recipe, recipe.Output?.ResolvedItemStack, recipe.Ingredients, "barrel");

            since = Enumerable.Repeat(double.PositiveInfinity, ingredients.Count).ToArray();
            return ways;
        }

        public void Clear()
        {
            held.Clear();
            known = null;
            if (since != null) Array.Fill(since, double.PositiveInfinity);
        }

        /// <summary>Notes that the player has held something. Returns whether that is news.</summary>
        public bool Hold(CollectibleObject thing, double day)
        {
            if (thing?.Code == null || held.ContainsKey(thing)) return false;
            _ = Ways;
            held[thing] = day;
            known = null;
            void Fits(int place) => since[place] = Math.Min(since[place], day);
            exact.GetValueOrDefault(thing)?.ForEach(Fits);
            var stack = new ItemStack(thing);
            foreach (int place in open)
            {
                if (since[place] > day && ingredients[place].SatisfiesAsIngredient(stack)) Fits(place);
            }
            return true;
        }

        /// <summary>Whether the player has ever held a thing or another version of it.</summary>
        public bool HasHeld(ItemStack stack) => held.ContainsKey(stack.Collectible) || (families.Of(stack.Collectible)?.Versions.Any(version => held.ContainsKey(version.Collectible)) ?? false);

        bool IsKnown(KnownWay way) => way.Needs.All(place => since[place] < double.PositiveInfinity);

        /// <summary>By page of the wiki, so that a door counts once and not for every kind of wood.</summary>
        public IReadOnlyDictionary<string, Makeable> Known()
        {
            if (known != null) return known;
            if (!families.Ready) return new Dictionary<string, Makeable>();
            var found = new Dictionary<string, Makeable>();
            foreach (KnownWay way in Ways.Where(IsKnown))
            {
                WikiFamily family = families.Of(way.Output);
                if (family == null) continue;
                if (!found.TryGetValue(family.Key, out Makeable makeable)) makeable = found[family.Key] = new Makeable { Family = family };
                double day = way.Needs.Max(place => since[place]);
                if (day < makeable.Day) (makeable.Day, makeable.Example) = (day, way.Output);
            }
            return known = found;
        }

        /// <summary>The things a material goes into, those it is the greater part of first.</summary>
        /// <param name="onlyKnown">Only what the player has held everything else for.</param>
        public List<ItemStack> MadeWith(CollectibleObject thing, bool onlyKnown)
        {
            var stack = new ItemStack(thing);
            _ = Ways;
            var fits = open.Where(place => ingredients[place].SatisfiesAsIngredient(stack)).Concat(exact.GetValueOrDefault(thing) ?? new()).ToHashSet();
            if (fits.Count == 0) return new();
            var best = new Dictionary<object, (ItemStack Output, float Share, int Needs)>();
            foreach (KnownWay way in ways)
            {
                float share = -1;
                for (int i = 0; i < way.Needs.Length; i++) if (fits.Contains(way.Needs[i])) share = Math.Max(share, way.Shares[i]);
                if (share < 0 || way.Output.Collectible == thing || (onlyKnown && !IsKnown(way))) continue;
                object key = (object)families.Of(way.Output) ?? way.Output.Collectible;
                if (!best.TryGetValue(key, out var before) || before.Share < share) best[key] = (way.Output, share, way.Needs.Length);
            }
            // Grass makes many clothes, but that isn't what it is mostly picked for
            bool Lesser(ItemStack output) => families.Of(output) is WikiFamily family && (family.Key.StartsWith("page|clothes|") || family.Category == "ruins");
            return best.Values.OrderBy(entry => Lesser(entry.Output)).ThenByDescending(entry => entry.Share).ThenBy(entry => entry.Needs).Select(entry => entry.Output).ToList();
        }

        /// <summary>The ways to make any version of a thing that the player has held everything for.</summary>
        public List<KnownWay> WaysTo(ItemStack stack)
        {
            WikiFamily family = families.Of(stack);
            return Ways.Where(way => IsKnown(way) && (family == null ? way.Output.Collectible == stack.Collectible : families.Of(way.Output) == family)).ToList();
        }

        /// <summary>Every way to make exactly this thing, whether the player has what it takes or not.</summary>
        public List<KnownWay> AllWaysTo(ItemStack stack) => Ways.Where(way => way.Output.Collectible == stack.Collectible).ToList();

        /// <summary>How many of the ingredients the player has never held.</summary>
        public int Lacks(KnownWay way) => way.Needs.Count(place => double.IsPositiveInfinity(since[place]));

        /// <summary>The way to make any version of a thing that the player lacks the least for, or null if it isn't made.</summary>
        public KnownWay Nearest(ItemStack stack)
        {
            WikiFamily family = families.Of(stack);
            return Ways.Where(way => family == null ? way.Output.Collectible == stack.Collectible : families.Of(way.Output) == family).MinBy(way => Lacks(way));
        }

        /// <summary>What the player has never held of the ingredients.</summary>
        public IEnumerable<ItemStack> Unheld(KnownWay way) => way.Ingredients.Where(ingredient => ingredient != null && HeldFor(ingredient).All(stack => !HasHeld(stack))).Select(PictureOf).Where(stack => stack != null);

        /// <summary>Something that does for an ingredient, if possible something the player has held.</summary>
        public ItemStack PictureOf(CraftingRecipeIngredient ingredient)
        {
            if (HeldFor(ingredient).FirstOrDefault() is ItemStack stack) return stack;
            var fits = new FastSearchCraftingRecipeIngredient(ingredient);
            return api.World.Collectibles.Where(thing => thing?.Code != null && thing.CreativeInventoryTabs?.Length > 0).Select(thing => new ItemStack(thing)).FirstOrDefault(one => fits.SatisfiesAsIngredient(one));
        }

        /// <summary>The first of these that the player has held, or null.</summary>
        public ItemStack FirstHeld(IEnumerable<Item> things) => things.FirstOrDefault(held.ContainsKey) is Item thing ? new ItemStack(thing) : null;

        /// <summary>What the player has held that does for an ingredient.</summary>
        public ItemStack[] HeldFor(CraftingRecipeIngredient ingredient)
        {
            if (ingredient.MatchingType == EnumRecipeMatchType.Exact) return ingredient.ResolvedItemStack == null ? Array.Empty<ItemStack>() : new[] { ingredient.ResolvedItemStack };
            var fits = new FastSearchCraftingRecipeIngredient(ingredient);
            return held.Keys.Select(thing => new ItemStack(thing, Math.Max(1, ingredient.Quantity))).Where(stack => fits.SatisfiesAsIngredient(stack)).ToArray();
        }

        public string TitleOf(ItemStack stack) => families.Of(stack)?.Title ?? stack.GetName();
    }
}

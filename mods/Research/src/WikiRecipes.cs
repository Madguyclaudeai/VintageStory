using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>A set of things that all do for the same job. Too many to picture in one slot, so it goes by a letter and is listed lower on the page.</summary>
    public class WikiCategory
    {
        public string Letter, Name;
        public List<ItemStack> Stacks;
    }

    /// <summary>The categories of one page. The same set of things keeps its letter throughout.</summary>
    public class WikiCategories
    {
        readonly Dictionary<string, WikiCategory> bySet = new();
        public List<WikiCategory> All { get; } = new();

        public WikiCategory For(List<ItemStack> stacks)
        {
            string key = string.Join("|", stacks.Select(WikiRecipe.KeyOf).OrderBy(code => code, StringComparer.Ordinal));
            if (bySet.TryGetValue(key, out WikiCategory category)) return category;
            category = new WikiCategory { Letter = LetterFor(All.Count), Name = WikiNames.Describe(stacks.Select(stack => stack.GetName()).ToList()), Stacks = stacks };
            bySet[key] = category;
            All.Add(category);
            return category;
        }

        static string LetterFor(int index) => index < 26 ? ((char)('A' + index)).ToString() : LetterFor(index / 26 - 1) + LetterFor(index % 26);
    }

    public static class WikiNames
    {
        /// <summary>What a list of things has in common, taken from their names: "Oak planks" and "Pine planks" are "any planks".</summary>
        public static string Describe(List<string> names)
        {
            names = names.Distinct().ToList();
            if (names.Count == 1) return names[0];

            var shared = Words(names[0]);
            foreach (string name in names.Skip(1))
            {
                var words = Words(name).Select(word => word.ToLowerInvariant()).ToHashSet();
                shared.RemoveAll(word => !words.Contains(word.ToLowerInvariant()));
            }
            // The last word is the thing itself: "Pickled carrot" and "Pickled onion" aren't "any pickled"
            if (shared.Contains(Words(names[0]).LastOrDefault())) return Lang.Get("research:wiki-any", string.Join(" ", shared).ToLowerInvariant());
            if (names.Count <= WikiRecipe.MaxShown) return string.Join(" / ", names);
            return Lang.Get("research:wiki-mixed", names[0], names.Count - 1);
        }

        /// <summary>A title for all versions of a thing: the words that most of their names have, so that one odd name out doesn't matter.</summary>
        public static string Shared(List<string> names)
        {
            if (names.Count == 1) return names[0];
            var count = names.SelectMany(name => Words(name).Select(word => word.ToLowerInvariant()).Distinct()).GroupBy(word => word).ToDictionary(word => word.Key, word => word.Count());
            bool Common(string word) => count[word.ToLowerInvariant()] * 5 >= names.Count * 3;
            string best = names.Select(name => string.Join(" ", Words(name).Where(Common))).GroupBy(title => title).MaxBy(title => (title.Key.Length > 0 ? 1 : 0, title.Count())).Key;
            // "Flint in granite" and "Flint in chert" are flint
            if (best.EndsWith(" in") || best.EndsWith(" with")) best = best.Substring(0, best.LastIndexOf(' '));
            return best.Length == 0 ? names[0] : char.ToUpper(best[0]) + best.Substring(1);
        }

        /// <summary>The words of a name, leaving out what stands in brackets: "Log (Oak)" is a log.</summary>
        static List<string> Words(string name)
        {
            int bracket = name.IndexOf('(');
            if (bracket > 0) name = name.Substring(0, bracket);
            return name.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        }
    }

    /// <summary>What can go in one place of a recipe.</summary>
    public class WikiSlot
    {
        public List<ItemStack> Stacks = new();
        /// <summary>For each stack, a recipe that takes it. Some items, such as filled buckets, need it to be drawn.</summary>
        public List<GridRecipe> Recipes = new();
        public int Quantity = 1;
        public bool TooMany => Stacks.Count > WikiRecipe.MaxShown;
    }

    /// <summary>
    /// Crafting recipes with the same layout, shown as one that stands still. The game keeps a recipe for each oak, pine or birch version,
    /// and flips through them; here each slot has everything that fits in it.
    /// </summary>
    public class WikiRecipe
    {
        /// <summary>Up to this many things are pictured side by side in their slot.</summary>
        public const int MaxShown = 4;
        const int Output = 9, Returned = 10, Columns = 11;
        /// <summary>A layout that would fall apart into more recipes than this stays together, with a note.</summary>
        const int MaxSplit = 8;

        public readonly WikiSlot[] Slots = new WikiSlot[Columns];
        public WikiSlot Result => Slots[Output];
        public WikiSlot LeftOver => Slots[Returned];
        /// <summary>Groups of slots whose contents belong together, such as planks and the chest of the same wood.</summary>
        public List<List<int>> Matching = new();
        public bool Shapeless, NotEveryMix;
        public string Trait;

        public static string KeyOf(ItemStack stack) => GuiHandbookItemStackPage.PageCodeForStack(stack);

        class Entry
        {
            public GridRecipe Recipe;
            public readonly ItemStack[][] Stacks = new ItemStack[Columns][];
            public readonly string[] Keys = new string[Columns];
        }

        /// <param name="recipes">Recipes as the handbook resolves them: every slot has one thing, or a list of things that may be swapped freely.</param>
        /// <param name="all">Every recipe in the game, to look for other ways to make the same thing.</param>
        public static List<WikiRecipe> Combine(GridRecipeAndUnnamedIngredients[] recipes, IEnumerable<GridRecipe> all)
        {
            if (recipes.Length == 1 && recipes[0]?.Recipe is { ResolvedIngredients: not null } only)
            {
                recipes = recipes.Concat(Alternatives(only, all).Select(other => new GridRecipeAndUnnamedIngredients { Recipe = other })).ToArray();
            }
            var result = new List<WikiRecipe>();
            var keys = new Dictionary<ItemStack, string>(ReferenceEqualityComparer.Instance);
            string Key(ItemStack stack) => keys.TryGetValue(stack, out string key) ? key : keys[stack] = KeyOf(stack);

            foreach (var layout in recipes.Where(recipe => recipe?.Recipe?.ResolvedIngredients != null).GroupBy(recipe => LayoutOf(recipe.Recipe)))
            {
                var entries = new Dictionary<string, Entry>();
                foreach (var recipe in layout)
                {
                    Entry entry = Read(recipe, Key);
                    entries.TryAdd(string.Join("\n", entry.Keys), entry);
                }

                var parts = new List<List<Entry>>();
                Split(entries.Values.ToList(), parts);
                if (parts.Count > MaxSplit) result.Add(Build(entries.Values.ToList(), true, Key));
                else result.AddRange(parts.Select(part => Build(part, false, Key)));
            }
            return result;
        }

        /// <summary>
        /// The same thing made with something else in one place, such as an axe with a bone for a handle. The game has them as separate items on separate pages.
        /// Only when there are few; there is no point in showing every kind of wood on the page of oak planks.
        /// </summary>
        static IEnumerable<GridRecipe> Alternatives(GridRecipe recipe, IEnumerable<GridRecipe> all)
        {
            ItemStack[] Things(GridRecipe one) => one.ResolvedIngredients.Select(ingredient => ingredient?.ResolvedItemStack).ToArray();
            ItemStack made = recipe.Output?.ResolvedItemStack;
            var things = Things(recipe);
            if (made == null || recipe.ResolvedIngredients.Where((ingredient, i) => ingredient != null && things[i] == null).Any()) return Array.Empty<GridRecipe>();

            string layout = LayoutOf(recipe);
            var found = new Dictionary<int, List<GridRecipe>>();
            foreach (GridRecipe other in all)
            {
                ItemStack result = other.Output?.ResolvedItemStack;
                if (other == recipe || !other.ShowInCreatedBy || result == null || result.Class != made.Class || result.Id == made.Id) continue;
                if (result.Collectible.FirstCodePart() != made.Collectible.FirstCodePart() || other.ResolvedIngredients?.Length != things.Length || LayoutOf(other) != layout) continue;
                var others = Things(other);
                var differs = Enumerable.Range(0, things.Length).Where(i => things[i]?.Class != others[i]?.Class || things[i]?.Id != others[i]?.Id).ToList();
                if (differs.Count != 1 || others[differs[0]] == null || recipe.ResolvedIngredients[differs[0]].IsTool) continue;
                if (!found.TryGetValue(differs[0], out var some)) found[differs[0]] = some = new();
                some.Add(other);
            }
            return found.Values.Where(some => some.Count < MaxShown).MinBy(some => some.Count) ?? Enumerable.Empty<GridRecipe>();
        }

        /// <summary>Everything about a recipe but the kinds of things in it.</summary>
        static string LayoutOf(GridRecipe recipe)
        {
            var parts = new List<string> { recipe.Width + "x" + recipe.Height, recipe.Shapeless.ToString(), recipe.RequiresTrait, recipe.Output?.ResolvedItemStack?.StackSize.ToString() };
            parts.AddRange(recipe.ResolvedIngredients.Select(ingredient => ingredient == null ? "" : ingredient.Quantity + (ingredient.IsTool ? "tool" : "")));
            return string.Join(";", parts);
        }

        static Entry Read(GridRecipeAndUnnamedIngredients source, System.Func<ItemStack, string> keyOf)
        {
            GridRecipe recipe = source.Recipe;
            var entry = new Entry { Recipe = recipe };
            for (int row = 0; row < 3; row++)
            {
                for (int column = 0; column < 3; column++)
                {
                    CraftingRecipeIngredient ingredient = recipe.GetElementInGrid(row, column, recipe.ResolvedIngredients, recipe.Width);
                    if (ingredient == null) continue;
                    int index = recipe.GetGridIndex(row, column, recipe.ResolvedIngredients, recipe.Width);
                    if (source.UnnamedIngredients != null && source.UnnamedIngredients.TryGetValue(index, out ItemStack[] any) && any.Length > 0) entry.Stacks[row * 3 + column] = any;
                    else if (ingredient.ResolvedItemStack != null) entry.Stacks[row * 3 + column] = new[] { ingredient.ResolvedItemStack };
                }
            }
            if (recipe.Output?.ResolvedItemStack != null) entry.Stacks[Output] = new[] { recipe.Output.ResolvedItemStack };
            ItemStack back = recipe.ResolvedIngredients.Select(ingredient => ingredient?.ReturnedStack?.ResolvedItemStack).FirstOrDefault(stack => stack != null);
            if (back != null) entry.Stacks[Returned] = new[] { back };

            for (int i = 0; i < Columns; i++) entry.Keys[i] = entry.Stacks[i] == null ? "" : string.Join("|", entry.Stacks[i].Select(keyOf).OrderBy(key => key, StringComparer.Ordinal));
            return entry;
        }

        static int Distinct(List<Entry> entries, int column) => entries.Select(entry => entry.Keys[column]).Distinct().Count();

        /// <summary>Slots that vary, grouped so that knowing one slot of a group settles the others.</summary>
        static List<List<int>> Linked(List<Entry> entries)
        {
            var groups = new List<List<int>>();
            for (int i = 0; i < Columns; i++)
            {
                int column = i, count = Distinct(entries, column);
                if (count < 2) continue;
                var group = groups.Find(other => Distinct(entries, other[0]) == count && entries.Select(entry => (entry.Keys[column], entry.Keys[other[0]])).Distinct().Count() == count);
                if (group != null) group.Add(column);
                else groups.Add(new List<int> { column });
            }
            return groups;
        }

        /// <summary>Takes recipes apart until within each part, everything a slot shows works with everything the other slots show.</summary>
        static void Split(List<Entry> entries, List<List<Entry>> parts)
        {
            var groups = Linked(entries);
            long combinations = 1;
            foreach (var group in groups) combinations *= Distinct(entries, group[0]);
            if (combinations == entries.Count || parts.Count > MaxSplit)
            {
                parts.Add(entries);
                return;
            }
            int by = groups.MinBy(group => Distinct(entries, group[0]))[0];
            foreach (var part in entries.GroupBy(entry => entry.Keys[by])) Split(part.ToList(), parts);
        }

        static WikiRecipe Build(List<Entry> entries, bool notEveryMix, System.Func<ItemStack, string> keyOf)
        {
            GridRecipe sample = entries[0].Recipe;
            var recipe = new WikiRecipe { Shapeless = sample.Shapeless, Trait = sample.RequiresTrait, NotEveryMix = notEveryMix };
            var groups = notEveryMix ? new List<List<int>>() : Linked(entries);
            recipe.Matching = groups.Where(group => group.Count > 1).ToList();

            for (int i = 0; i < Columns; i++)
            {
                int column = i;
                if (entries.All(entry => entry.Stacks[column] == null)) continue;
                // Slots that belong together list their contents in the same order
                int first = groups.Find(group => group.Contains(column))?[0] ?? column;
                var slot = recipe.Slots[column] = new WikiSlot();
                var seen = new HashSet<string>();
                foreach (Entry entry in entries.Where(entry => entry.Stacks[column] != null).OrderBy(entry => entry.Stacks[first]?[0].GetName(), StringComparer.CurrentCulture))
                {
                    foreach (ItemStack stack in entry.Stacks[column].OrderBy(stack => stack.GetName(), StringComparer.CurrentCulture))
                    {
                        if (!seen.Add(keyOf(stack))) continue;
                        slot.Stacks.Add(stack);
                        slot.Recipes.Add(entry.Recipe);
                    }
                }
                slot.Quantity = column < Output ? sample.GetElementInGrid(column / 3, column % 3, sample.ResolvedIngredients, sample.Width)?.Quantity ?? 1 : slot.Stacks[0].StackSize;
            }
            return recipe;
        }

        /// <summary>What stands next to the grid: the categories, then anything that isn't plain from the picture.</summary>
        public List<string> Legend(WikiCategories categories)
        {
            var lines = new List<string>();
            foreach (WikiSlot slot in Slots.Where(slot => slot?.Stacks.Count > 1 && (slot.TooMany || slot != Result))) lines.Add(NameOf(slot, categories, true));
            lines = lines.Distinct().ToList();
            // That a bone makes the axe with the bone handle goes without saying
            foreach (var group in Matching.Where(group => group.Count(column => column < Output) > 1))
            {
                var names = group.Select(column => NameOf(Slots[column], categories, false)).Distinct().ToList();
                lines.Add(names.Count == 1 ? Lang.Get("research:wiki-samekind", names[0]) : Lang.Get("research:wiki-matching", string.Join(", ", names)));
            }
            if (NotEveryMix) lines.Add(Lang.Get("research:wiki-notevery"));
            if (Shapeless) lines.Add(Lang.Get("research:wiki-shapeless"));
            if (Trait != null) lines.Add(Lang.Get("gridrecipe-requirestrait", Lang.Get("traitname-" + Trait)));
            return lines;
        }

        static string NameOf(WikiSlot slot, WikiCategories categories, bool full)
        {
            if (!slot.TooMany) return string.Join(" / ", slot.Stacks.Select(stack => stack.GetName()).Distinct());
            WikiCategory category = categories.For(slot.Stacks);
            return full ? category.Letter + ": " + category.Name + " (" + slot.Stacks.Count + ")" : category.Letter;
        }
    }
}

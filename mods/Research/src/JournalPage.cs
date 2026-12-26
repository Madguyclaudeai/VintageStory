using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// Turns the wiki's page of a thing into what a player's journal shows of it. <see cref="Wiki.Improve"/> makes both; this only decides which
    /// sections are filled in. One that isn't keeps its heading, in grey, with a line on how to uncover it.
    /// </summary>
    public class JournalPage
    {
        const int MaxNamed = 3;

        readonly ICoreClientAPI capi;
        readonly KnownRecipes recipes;
        readonly WikiFamilies families;
        readonly HowToGet howToGet;
        readonly Action<ItemStack> open;

        public Uncovered Seen { get; }
        /// <summary>What came from what, as the player saw it.</summary>
        public System.Func<IEnumerable<RichTextComponentBase>> Notes = () => Array.Empty<RichTextComponentBase>();
        /// <summary>Opens the same page of the full wiki, or null where that isn't offered.</summary>
        public Action FullWiki;

        public JournalPage(ICoreClientAPI capi, Uncovered seen, KnownRecipes recipes, WikiFamilies families, HowToGet howToGet, Action<ItemStack> open)
        {
            this.capi = capi;
            this.recipes = recipes;
            this.families = families;
            this.howToGet = howToGet;
            this.open = open;
            Seen = seen;
        }

        public void Open(ItemStack stack) => open(stack);

        // ---- What is hidden ----

        /// <summary>Fuel that is worth a note. Nearly everything burns, but nobody wants to be told to burn a chair.</summary>
        bool IsFuel(ItemStack stack) => stack.Collectible.CombustibleProps?.BurnTemperature > 0 &&
            (ResearchSystem.Of(capi)?.Content.Observations ?? new()).Any(note => note.Code is "burns" or "log" && note.Fits(stack.Collectible));

        bool HidesBurning(ItemStack stack) => IsFuel(stack) && !Seen.Did(Uncovered.Burned, stack);

        /// <summary>Columns of the table of versions that aren't filled in yet.</summary>
        public IEnumerable<string> HiddenStats(ItemStack stack) => HidesBurning(stack) ? new[] { "burns", "burntime" } : Array.Empty<string>();

        /// <summary>The kinds the player has found, and the one that the page is about.</summary>
        public List<ItemStack> Kinds(WikiFamily family, ItemStack stack) => family.Versions.Where(one => Seen.Found(one) || one.Collectible == stack.Collectible).ToList();

        /// <summary>A section with nothing in it yet.</summary>
        List<RichTextComponentBase> Missing(string title, string how)
        {
            CairoFont grey = CairoFont.WhiteSmallText().WithColor(new[] { 0.6, 0.57, 0.52, 1 });
            return new()
            {
                new ClearFloatTextComponent(capi, 14),
                new RichTextComponent(capi, title + "\n", grey.Clone().WithWeight(FontWeight.Bold)),
                new RichTextComponent(capi, how + "\n", grey)
            };
        }

        static readonly AccessTools.FieldRef<ItemstackTextComponent, DummySlot> SlotOf = AccessTools.FieldRefAccess<ItemstackTextComponent, DummySlot>("slot");

        /// <summary>The page as the game writes it, less what the player hasn't uncovered.</summary>
        public RichTextComponentBase[] Reduce(RichTextComponentBase[] parts, ItemStack stack)
        {
            var (intro, sections) = Wiki.TakeApart(parts);
            var result = new List<RichTextComponentBase>(intro);
            if (HidesBurning(stack)) DropLines(result, "Burn temperature: {0}°C", "Burn duration: {0}s");

            bool seen = Seen.Found(stack), held = recipes.HasHeld(stack);
            var ways = recipes.WaysTo(stack);
            string lacking = ways.Count == 0 && held && recipes.Nearest(stack) is KnownWay nearest ? Some(recipes.Unheld(nearest)) : "";
            string created = Lang.Get("Created by"), broken = Lang.Get("Drops when broken"), alloyed = Lang.Get("Alloyed from");
            var get = Wiki.GetTitles.Select(title => Lang.Get(title)).ToHashSet();
            var use = Wiki.UseTitles.Select(title => Lang.Get(title)).ToHashSet();

            var categories = new WikiCategories();
            if (ways.Count > 0) result.AddRange(HowToMake(created, ways, categories));
            // Never had it, and can't make it: the way to get it is told in full
            else if (!held) result.AddRange(howToGet.Parts(stack, Open));
            else if (lacking.Length > 0) result.AddRange(Missing(created, Lang.Get("research:part-recipe", lacking)));

            foreach (var (title, its) in sections)
            {
                if (title == created)
                {
                    // Ways that aren't recipes, such as what an animal or a plant turns into
                    if (held && ways.Count == 0 && lacking.Length == 0) result.AddRange(OnlyKnown(title, its, "research:part-sources", null));
                    continue;
                }
                if (title == broken)
                {
                    if (Seen.Did(Uncovered.Broke, stack)) result.AddRange(its);
                    else if (seen) result.AddRange(Missing(title, Lang.Get("research:part-drops")));
                }
                else if (get.Contains(title))
                {
                    if (held) result.AddRange(title == alloyed ? Whole(title, its, stack) : OnlyKnown(title, its, "research:part-sources", null));
                }
                else if (use.Contains(title))
                {
                    // What can be made right now is pictured further up
                    if (held) result.AddRange(OnlyKnown(title, its, "research:part-uses", recipes.MadeWith(stack.Collectible, true)));
                }
                else if (seen) result.AddRange(its);
            }
            if (seen && HidesBurning(stack)) result.AddRange(Missing(Lang.Get("research:part-burning"), Lang.Get("research:part-burning-how")));
            result.AddRange(Wiki.Lists(capi, "research:wiki-fits", categories.All, Open));
            return result.ToArray();
        }

        static List<ItemStack> Pictured(RichTextComponentBase part) => part switch
        {
            SlideshowItemstackTextComponent { overrideCurrentItemStack: null, ShowTooltip: true } show => show.Itemstacks.Where(stack => stack != null).ToList(),
            ItemstackTextComponent one when SlotOf(one).Itemstack is ItemStack stack => new() { stack },
            _ => null
        };

        /// <summary>A mix is only told as a whole.</summary>
        List<RichTextComponentBase> Whole(string title, List<RichTextComponentBase> parts, ItemStack stack)
        {
            var unknown = parts.SelectMany(part => Pictured(part) ?? new()).Where(one => !Seen.Found(one)).ToList();
            return unknown.Count == 0 || Seen.Did(Uncovered.Alloyed, stack) ? parts : Missing(title, Lang.Get("research:part-sources", Some(unknown)));
        }

        /// <summary>Takes the pictures of things the player doesn't know off a section.</summary>
        /// <param name="told">Things that the page shows already.</param>
        List<RichTextComponentBase> OnlyKnown(string title, List<RichTextComponentBase> parts, string how, List<ItemStack> told)
        {
            var elsewhere = told?.Select(stack => (object)families.Of(stack) ?? stack.Collectible).ToHashSet();
            var kept = new List<RichTextComponentBase>();
            var unknown = new List<ItemStack>();
            int pictures = 0;
            foreach (RichTextComponentBase part in parts)
            {
                if (Pictured(part) is not { Count: > 0 } all)
                {
                    kept.Add(part);
                    continue;
                }
                unknown.AddRange(all.Where(stack => !Seen.Knows(stack)));
                var known = all.Where(stack => Seen.Knows(stack) && elsewhere?.Contains((object)families.Of(stack) ?? stack.Collectible) != true).ToList();
                if (known.Count == 0) continue;
                pictures++;
                if (part is SlideshowItemstackTextComponent show) show.Itemstacks = known.ToArray();
                kept.Add(part);
            }
            // Only words, such as the names of animals
            if (pictures == 0 && unknown.Count == 0) return told == null ? parts : new();
            if (unknown.Count == 0) return pictures == 0 ? new() : kept;
            string more = Lang.Get(how, Some(unknown));
            if (pictures == 0) return Missing(title, more);
            kept.Add(new ClearFloatTextComponent(capi, 3));
            kept.Add(new RichTextComponent(capi, more + "\n", CairoFont.WhiteDetailText().WithColor(new[] { 0.6, 0.57, 0.52, 1 })));
            return kept;
        }

        /// <summary>Names a few things, one of each kind, and counts the rest.</summary>
        string Some(IEnumerable<ItemStack> stacks)
        {
            var titles = stacks.Select(recipes.TitleOf).Distinct().ToList();
            string few = string.Join(", ", titles.Take(MaxNamed));
            return titles.Count > MaxNamed ? Lang.Get("research:part-more", few, titles.Count - MaxNamed) : few;
        }

        // ---- Text ----

        /// <summary>That a plant is made of plant and burns is no help to someone who wants to pick it. The stage is told with the harvest.</summary>
        public void DropMaterialFacts(List<RichTextComponentBase> intro) => DropLines(intro, "Material: ", "Burn temperature: {0}°C", "Burn duration: {0}s", "Stage: {0}/{1}");

        void DropLines(List<RichTextComponentBase> intro, params string[] keys)
        {
            var starts = keys.Select(key => Lang.GetUnformatted(key).Split('{')[0].Trim()).Where(start => start.Length > 0).ToList();
            for (int i = intro.Count - 1; i >= 0; i--)
            {
                if (intro[i].GetType() != typeof(RichTextComponent)) continue;
                var text = (RichTextComponent)intro[i];
                var lines = text.DisplayText.Split('\n');
                var kept = lines.Where(line => !starts.Any(line.TrimStart().StartsWith)).ToArray();
                if (kept.Length == lines.Length) continue;
                if (kept.All(string.IsNullOrWhiteSpace)) intro.RemoveAt(i);
                else intro[i] = new RichTextComponent(capi, string.Join("\n", kept), text.Font);
            }
        }

        // ---- Recipes ----

        List<RichTextComponentBase> HowToMake(string title, List<KnownWay> ways, WikiCategories categories)
        {
            var parts = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14), new RichTextComponent(capi, title + "\n", CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold)) };
            var grids = GridRecipes(ways);
            foreach (WikiRecipe recipe in grids) recipe.Legend(categories);
            foreach (WikiRecipe recipe in grids)
            {
                parts.Add(new ClearFloatTextComponent(capi, 7));
                parts.Add(new WikiRecipeTile(capi, recipe, categories, Open));
            }
            // Everything that isn't laid out in the grid: the place, and what to bring there
            foreach (var kind in ways.Where(way => way.Kind != KnownRecipes.Grid && way.Kind != "barrel").GroupBy(way => way.Kind))
            {
                Step(parts, Lang.Get("research:make-" + kind.Key), kind.SelectMany(way => way.Ingredients.Where(ingredient => ingredient != null).SelectMany(recipes.HeldFor)));
            }
            foreach (KnownWay way in ways.Where(way => way.Kind == "barrel"))
            {
                double hours = (way.Recipe as BarrelRecipe)?.SealHours ?? 0;
                Step(parts, hours > 0 ? Lang.Get("research:make-barrel-sealed", Math.Round(hours)) : Lang.Get("research:make-barrel"), way.Ingredients.Where(ingredient => ingredient != null).SelectMany(recipes.HeldFor));
            }
            return parts;
        }

        void Step(List<RichTextComponentBase> parts, string words, IEnumerable<ItemStack> from)
        {
            parts.Add(new ClearFloatTextComponent(capi, 7));
            ThingPage.AddText(capi, parts, words);
            parts.Add(new WikiListTile(capi, from.DistinctBy(stack => stack.Collectible).ToList(), Open));
        }

        /// <summary>The grid recipes with only what the player has held in their slots.</summary>
        public List<WikiRecipe> GridRecipes(List<KnownWay> ways)
        {
            var resolved = new List<GridRecipeAndUnnamedIngredients>();
            foreach (KnownWay way in ways.Where(way => way.Kind == KnownRecipes.Grid))
            {
                var recipe = (GridRecipe)way.Recipe;
                var any = new Dictionary<int, ItemStack[]>();
                for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
                {
                    CraftingRecipeIngredient ingredient = recipe.ResolvedIngredients[i];
                    if (ingredient != null && ingredient.MatchingType != EnumRecipeMatchType.Exact) any[i] = recipes.HeldFor(ingredient);
                }
                resolved.Add(new GridRecipeAndUnnamedIngredients { Recipe = recipe, UnnamedIngredients = any });
            }
            return WikiRecipe.Combine(resolved.ToArray(), Enumerable.Empty<GridRecipe>());
        }
    }
}

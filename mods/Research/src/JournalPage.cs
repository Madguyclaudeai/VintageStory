using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// A page of the player's own journal. It says what they have found out about a thing, and grows as they hold more: unlike the full wiki,
    /// a recipe here only shows what they have had in hand.
    /// </summary>
    public class JournalPage
    {
        readonly ICoreClientAPI capi;
        readonly KnownRecipes recipes;
        readonly WikiFamilies families;
        readonly System.Func<string, bool> hasPage;
        readonly ActionConsumable<string> openPage;
        readonly System.Func<ItemStack, bool> visit;
        readonly HowToGet howToGet;

        /// <param name="visit">Makes a page for something that isn't in the journal, to be opened next.</param>
        public JournalPage(ICoreClientAPI capi, KnownRecipes recipes, WikiFamilies families, System.Func<string, bool> hasPage, ActionConsumable<string> openPage, System.Func<ItemStack, bool> visit, HowToGet howToGet)
        {
            this.visit = visit;
            this.howToGet = howToGet;
            this.capi = capi;
            this.recipes = recipes;
            this.families = families;
            this.hasPage = hasPage;
            this.openPage = openPage;
        }

        /// <summary>The journal's own page for a thing: the thing itself, or how to make its kind.</summary>
        public string PageFor(ItemStack stack)
        {
            string thing = JournalNews.PageOf(stack.Collectible);
            string make = families.Of(stack) is WikiFamily family ? JournalNews.MakePrefix + family.Key : null;
            return hasPage(thing) || make == null || !hasPage(make) ? thing : make;
        }

        void Open(ItemStack stack)
        {
            string page = PageFor(stack);
            if (hasPage(page) || visit(stack)) openPage(page);
            else capi.TriggerIngameError(this, "research-unknown", Lang.Get("research:page-unknown"));
        }

        /// <param name="intro">The picture, name and description.</param>
        /// <param name="lines">What the player noted, as sentences.</param>
        /// <param name="findings">What came from what, as they saw it.</param>
        /// <param name="wiki">Opens the thing's page in the full wiki, or null where that isn't offered.</param>
        public RichTextComponentBase[] Compose(ItemStack stack, List<RichTextComponentBase> intro, IEnumerable<string> lines, IEnumerable<RichTextComponentBase> findings, Action wiki)
        {
            var parts = intro;
            Collecting collect = Wiki.AddTools(capi, parts, stack, recipes, Open);
            if (collect?.ForHarvest == true) DropMaterialFacts(parts);
            bool held = recipes.HasHeld(stack);
            var ways = recipes.WaysTo(stack);
            string status = Lang.Get(held ? "research:wiki-held" : "research:wiki-unheld");
            if (ways.Count > 0) status += " " + Lang.Get("research:wiki-canmake");
            parts.Add(new ClearFloatTextComponent(capi, 7));
            // Nobody ever holds a growing crop
            if (held || ways.Count > 0 || collect?.Whole != ToolFit.Useless) ThingPage.AddText(capi, parts, "<font color=\"" + (held ? "#9edb8f" : "#f2c14e") + "\">" + status + "</font>");
            string notes = string.Join("\n", lines);
            if (notes.Length > 0) ThingPage.AddText(capi, parts, notes);

            if (ways.Count > 0) parts.AddRange(HowToMake(ways));
            var toGet = held || ways.Count > 0 ? new() : howToGet.Parts(stack, Open);
            parts.AddRange(toGet);
            parts.AddRange(Wiki.Uses(capi, stack, recipes, Open));
            parts.Add(new ClearFloatTextComponent(capi, 14));
            parts.AddRange(findings);
            parts.Add(new ClearFloatTextComponent(capi, 7));
            if (toGet.Count == 0) ThingPage.AddText(capi, parts, "<font color=\"#b8a88f\"><i>" + Lang.Get("research:journal-grows") + "</i></font>");
            if (wiki != null)
            {
                parts.Add(new ClearFloatTextComponent(capi, 7));
                parts.Add(new LinkTextComponent(capi, Lang.Get("research:journal-wiki") + "\n", CairoFont.WhiteSmallText(), _ => wiki()));
            }
            return parts.ToArray();
        }

        /// <summary>That a plant is made of plant and burns is no help to someone who wants to pick it. The stage is told with the harvest.</summary>
        void DropMaterialFacts(List<RichTextComponentBase> intro)
        {
            var starts = new[] { "Material: ", "Burn temperature: {0}°C", "Burn duration: {0}s", "Stage: {0}/{1}" }.Select(key => Lang.GetUnformatted(key).Split('{')[0].Trim()).Where(start => start.Length > 0).ToList();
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

        List<RichTextComponentBase> HowToMake(List<KnownWay> ways)
        {
            var parts = Wiki.Section(capi, "research:journal-make", null);
            var categories = new WikiCategories();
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
            parts.AddRange(Wiki.Lists(capi, "research:journal-fits", categories.All, Open));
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

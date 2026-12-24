using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Turns the game's handbook into a wiki that is quicker to read: recipes stand still and list everything that fits.</summary>
    public static class Wiki
    {
        /// <summary>The handbook, or null before the world has loaded.</summary>
        public static GuiDialogHandbook Handbook(ICoreAPI api) => HandbookOf(api.ModLoader.GetModSystem<ModSystemSurvivalHandbook>());

        static readonly AccessTools.FieldRef<ModSystemSurvivalHandbook, GuiDialogHandbook> HandbookOf = AccessTools.FieldRefAccess<ModSystemSurvivalHandbook, GuiDialogHandbook>("dialog");

        public static string PageOf(ICoreClientAPI capi, ItemStack stack) =>
            stack.Collectible.GetCollectibleInterface<IHandBookPageCodeProvider>()?.HandbookPageCodeForStack(capi.World, stack) ?? GuiHandbookItemStackPage.PageCodeForStack(stack);

        /// <summary>Replaces every picture on a page that flips through versions of a thing, and lists the categories at the end.</summary>
        /// <param name="families">Which things share a page, and so one picture where the game lists them side by side.</param>
        /// <param name="others">Recipes for other versions of the thing, to show together with its own.</param>
        public static RichTextComponentBase[] StandStill(ICoreClientAPI capi, RichTextComponentBase[] parts, ActionConsumable<string> openPage, WikiFamilies families = null, GridRecipe[] others = null)
        {
            parts = Gather(parts, families);
            void Open(ItemStack stack) => openPage(PageOf(capi, stack));
            var categories = new WikiCategories();
            var result = new List<RichTextComponentBase>();
            var replaced = new List<RichTextComponentBase>();

            // Recipes get the first letters and lists; what else has many versions comes after
            var recipes = parts.OfType<SlideshowGridRecipeTextComponent>().ToDictionary(grid => grid, grid => WikiRecipe.Combine(grid.GridRecipesAndUnnamedIngredients, capi.World.GridRecipes));
            if (recipes.Count > 0 && others?.Length is > 0 and < MaxResolved && Together(capi, others) is List<WikiRecipe> together)
            {
                foreach (var grid in recipes.Keys.ToList()) recipes[grid] = new List<WikiRecipe>();
                recipes[parts.OfType<SlideshowGridRecipeTextComponent>().First()] = together;
            }
            foreach (WikiRecipe recipe in recipes.Values.SelectMany(some => some)) recipe.Legend(categories);
            int fitting = categories.All.Count;

            for (int i = 0; i < parts.Length; i++)
            {
                if (parts[i] is SlideshowGridRecipeTextComponent grid)
                {
                    replaced.Add(grid);
                    foreach (WikiRecipe recipe in recipes[grid])
                    {
                        result.Add(new ClearFloatTextComponent(capi, 7));
                        result.Add(new WikiRecipeTile(capi, recipe, categories, Open));
                    }
                    // The game follows a grid with "=", the result and what is left over, which are on the new tile already
                    while (i + 1 < parts.Length && (parts[i + 1] is RichTextComponent { DisplayText: "=" } || parts[i + 1] is SlideshowItemstackTextComponent { overrideCurrentItemStack: not null })) replaced.Add(parts[++i]);
                }
                else if (parts[i] is SlideshowItemstackTextComponent { overrideCurrentItemStack: null } show && show.Itemstacks.Count(stack => stack != null) > 1)
                {
                    // Small pictures of the tool a thing takes: one of them says enough
                    if (!show.ShowTooltip) show.Itemstacks = new[] { show.Itemstacks.First(stack => stack != null) };
                    if (!show.ShowTooltip) result.Add(show);
                    else
                    {
                        replaced.Add(show);
                        result.Add(new WikiSlotTile(capi, show, categories, Open));
                    }
                }
                else result.Add(parts[i]);
            }

            void List(string title, IEnumerable<WikiCategory> some)
            {
                if (!some.Any()) return;
                result.Add(new ClearFloatTextComponent(capi, 14));
                result.Add(new RichTextComponent(capi, Lang.Get(title) + "\n", CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold)));
                foreach (WikiCategory category in some)
                {
                    result.Add(new ClearFloatTextComponent(capi, 7));
                    result.Add(new RichTextComponent(capi, category.Letter + ": " + category.Name + " (" + category.Stacks.Count + ")\n", CairoFont.WhiteSmallText()));
                    result.Add(new WikiListTile(capi, category.Stacks, Open));
                }
                result.Add(new ClearFloatTextComponent(capi, 7));
            }
            List("research:wiki-fits", categories.All.Take(fitting));
            List("research:wiki-versions", categories.All.Skip(fitting));
            foreach (RichTextComponentBase part in replaced) part.Dispose();
            return result.ToArray();
        }

        /// <summary>More recipes than this for all versions together would bury the ones for the version the page is about.</summary>
        const int MaxTogether = 6;
        /// <summary>Finding out what fits so many recipes would hold up the page.</summary>
        const int MaxResolved = 300;

        /// <summary>Where the game lists many versions of a thing one after another, such as the figureheads an axe can make, puts them in one place.</summary>
        static RichTextComponentBase[] Gather(RichTextComponentBase[] parts, WikiFamilies families)
        {
            if (families == null) return parts;
            var result = new List<RichTextComponentBase>();
            var row = new Dictionary<WikiFamily, SlideshowItemstackTextComponent>();
            foreach (RichTextComponentBase part in parts)
            {
                if (part is not SlideshowItemstackTextComponent { overrideCurrentItemStack: null, ShowTooltip: true, ShowStackSize: false, ExtraTooltipText: null } show)
                {
                    row.Clear();
                    result.Add(part);
                    continue;
                }
                ItemStack first = show.Itemstacks.FirstOrDefault(stack => stack != null);
                WikiFamily family = first == null ? null : families.Of(GuiHandbookItemStackPage.PageCodeForStack(first));
                if (family != null && row.TryGetValue(family, out SlideshowItemstackTextComponent place))
                {
                    place.Itemstacks = place.Itemstacks.Concat(show.Itemstacks).ToArray();
                    show.Dispose();
                    continue;
                }
                if (family != null) row[family] = show;
                result.Add(show);
            }
            return result.ToArray();
        }

        /// <summary>The recipes for every version of a thing as few that stand for all, or null if they have too little in common.</summary>
        static List<WikiRecipe> Together(ICoreClientAPI capi, GridRecipe[] all)
        {
            // The game's own component finds out what a slot with a wildcard takes
            var resolver = new SlideshowGridRecipeTextComponent(capi, all, 40, EnumFloat.None, null, ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks"));
            var together = WikiRecipe.Combine(resolver.GridRecipesAndUnnamedIngredients, capi.World.GridRecipes);
            resolver.Dispose();
            return together.Count > MaxTogether || together.Any(recipe => recipe.NotEveryMix) ? null : together;
        }

        /// <summary>A list with up to this many lines goes at the top of the page.</summary>
        const int MaxRowsOnTop = 12;

        /// <summary>Tells the versions of a thing apart, on top of what the game says about one of them.</summary>
        static RichTextComponentBase[] AddVersions(ICoreClientAPI capi, WikiFamily family, ItemStack shown, RichTextComponentBase[] parts, ActionConsumable<string> openPage)
        {
            var (columns, rows) = WikiStats.Compare(capi, family.Versions);
            var table = new WikiVersionsTile(capi, columns, rows, shown, stack => openPage(PageOf(capi, stack)));
            bool onTop = rows.Count <= MaxRowsOnTop && table.BoundsPerLine[0].Height < GuiElement.scaled(450);

            var top = new List<RichTextComponentBase>();
            void Say(List<RichTextComponentBase> where, string text, CairoFont font) => where.AddRange(VtmlUtil.Richtextify(capi, text + "\n", font));
            Say(top, "<strong>" + family.Title + "</strong>", CairoFont.WhiteSmallishText());
            Say(top, Lang.Get("research:wiki-count", family.Versions.Count, shown.GetName()) + " " + Lang.Get(onTop ? "research:wiki-pick" : "research:wiki-below"), CairoFont.WhiteDetailText());
            top.Add(new ClearFloatTextComponent(capi, 7));
            if (onTop)
            {
                top.Add(table);
                top.Add(new ClearFloatTextComponent(capi, 14));
                return top.Concat(parts).ToArray();
            }
            var bottom = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14) };
            Say(bottom, "<strong>" + Lang.Get("research:wiki-allversions") + "</strong>", CairoFont.WhiteSmallText());
            bottom.Add(new ClearFloatTextComponent(capi, 7));
            bottom.Add(table);
            return top.Concat(parts).Concat(bottom).ToArray();
        }

        /// <summary>Adds what the player has written down about a thing.</summary>
        static IEnumerable<RichTextComponentBase> Notes(ICoreClientAPI capi, ItemStack stack, KnowledgeBook book)
        {
            string subject = Subjects.Of(stack);
            var lines = new ThingPage(capi, stack, book.Facts.Values.Where(fact => fact.Subject == subject).ToList(), book).FactLines(capi).ToList();
            if (lines.Count == 0) return Array.Empty<RichTextComponentBase>();
            var parts = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14) };
            ThingPage.AddText(capi, parts, "<strong>" + Lang.Get("research:wiki-notes") + "</strong>\n" + string.Join("\n", lines));
            return parts;
        }

        /// <summary>Points to the pages about how a thing is used, below its description, and to those of the creatures that have to do with it.</summary>
        static RichTextComponentBase[] AddLinks(ICoreClientAPI capi, ItemStack stack, RichTextComponentBase[] parts, WikiTopics topics)
        {
            parts = topics.LinkCreatures(parts).ToArray();
            string links = topics.LinksFor(stack), found = WikiTables.PlaceOf(capi, topics, stack);
            if (links == null && found == null) return parts;

            int place = Array.FindIndex(parts, part => part is ClearFloatTextComponent);
            if (place < 0) place = parts.Length;
            var added = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14) };
            if (links != null) ThingPage.AddText(capi, added, "<strong>" + Lang.Get("research:wiki-howitworks") + "</strong>\n" + links);
            if (links != null && found != null) added.Add(new ClearFloatTextComponent(capi, 14));
            if (found != null) ThingPage.AddText(capi, added, "<strong>" + Lang.Get("research:wiki-place") + "</strong>\n" + WikiTopics.Format(found));
            return parts.Take(place).Concat(added).Concat(parts.Skip(place)).ToArray();
        }

        public static RichTextComponentBase[] Improve(ICoreClientAPI capi, GuiHandbookPage page, RichTextComponentBase[] parts, KnowledgeBook book, WikiTopics topics, WikiFamilies families, ActionConsumable<string> openPage)
        {
            ItemStack stack = (page as GuiHandbookItemStackPage)?.Stack;
            if (stack == null) return StandStill(capi, parts, openPage, families);

            WikiFamily family = families.Of(GuiHandbookItemStackPage.PageCodeForStack(stack));
            if (family?.Versions.Count < 2) family = null;
            var notes = Notes(capi, stack, book);
            parts = AddLinks(capi, stack, StandStill(capi, parts, openPage, families, family == null ? null : families.RecipesFor(family)), topics);
            if (family != null) parts = AddVersions(capi, family, stack, parts, openPage);
            return parts.Concat(notes).ToArray();
        }
    }

    [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "onComposePage")]
    static class HandbookPagePatch
    {
        static void Postfix(GuiHandbookPage page, GuiComposer detailViewGui, ActionConsumable<string> openDetailPageFor)
        {
            // Guides flip through pictures as decoration
            if (page is GuiHandbookTextPage or GuiHandbookTutorialPage) return;
            ICoreClientAPI capi = detailViewGui.Api;
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            GuiElementRichtext text = detailViewGui.GetRichtext("richtext");
            if (client == null || text == null) return;
            try
            {
                text.Components = Wiki.Improve(capi, page, text.Components, client.Book, client.Topics, client.Families, openDetailPageFor);
            }
            catch (Exception e)
            {
                // Another mod's page may hold something unexpected; the game's own version of it still works
                capi.Logger.Error("[research] Could not rework the handbook page {0}: {1}", page.PageCode, e);
            }
        }
    }
}

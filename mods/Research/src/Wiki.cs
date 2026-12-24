using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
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
        public static RichTextComponentBase[] StandStill(ICoreClientAPI capi, RichTextComponentBase[] parts, ActionConsumable<string> openPage)
        {
            void Open(ItemStack stack) => openPage(PageOf(capi, stack));
            var categories = new WikiCategories();
            var result = new List<RichTextComponentBase>();
            var replaced = new List<RichTextComponentBase>();

            // Recipes get the first letters and lists; what else has many versions comes after
            var recipes = parts.OfType<SlideshowGridRecipeTextComponent>().ToDictionary(grid => grid, grid => WikiRecipe.Combine(grid.GridRecipesAndUnnamedIngredients, capi.World.GridRecipes));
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
            string links = topics.LinksFor(stack);
            if (links == null) return parts;

            int place = Array.FindIndex(parts, part => part is ClearFloatTextComponent);
            if (place < 0) place = parts.Length;
            var added = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14) };
            ThingPage.AddText(capi, added, "<strong>" + Lang.Get("research:wiki-howitworks") + "</strong>\n" + links);
            return parts.Take(place).Concat(added).Concat(parts.Skip(place)).ToArray();
        }

        public static RichTextComponentBase[] Improve(ICoreClientAPI capi, GuiHandbookPage page, RichTextComponentBase[] parts, KnowledgeBook book, WikiTopics topics, ActionConsumable<string> openPage)
        {
            var notes = page is GuiHandbookItemStackPage thing ? Notes(capi, thing.Stack, book) : Array.Empty<RichTextComponentBase>();
            parts = StandStill(capi, parts, openPage);
            if (page is GuiHandbookItemStackPage about && about.Stack != null) parts = AddLinks(capi, about.Stack, parts, topics);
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
                text.Components = Wiki.Improve(capi, page, text.Components, client.Book, client.Topics, openDetailPageFor);
            }
            catch (Exception e)
            {
                // Another mod's page may hold something unexpected; the game's own version of it still works
                capi.Logger.Error("[research] Could not rework the handbook page {0}: {1}", page.PageCode, e);
            }
        }
    }
}

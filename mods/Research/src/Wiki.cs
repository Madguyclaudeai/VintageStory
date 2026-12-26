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

            result.AddRange(Lists(capi, "research:wiki-fits", categories.All.Take(fitting), Open));
            result.AddRange(Lists(capi, "research:wiki-versions", categories.All.Skip(fitting), Open));
            foreach (RichTextComponentBase part in replaced) part.Dispose();
            return result.ToArray();
        }

        /// <summary>What the letters on a page stand for.</summary>
        public static List<RichTextComponentBase> Lists(ICoreClientAPI capi, string title, IEnumerable<WikiCategory> some, Action<ItemStack> open)
        {
            var result = new List<RichTextComponentBase>();
            if (!some.Any()) return result;
            result.Add(new ClearFloatTextComponent(capi, 14));
            result.Add(new RichTextComponent(capi, Lang.Get(title) + "\n", CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold)));
            foreach (WikiCategory category in some)
            {
                result.Add(new ClearFloatTextComponent(capi, 7));
                result.Add(new RichTextComponent(capi, category.Letter + ": " + category.Name + " (" + category.Stacks.Count + ")\n", CairoFont.WhiteSmallText()));
                result.Add(new WikiListTile(capi, MaterialOrder.SortList(category.Stacks), open));
            }
            result.Add(new ClearFloatTextComponent(capi, 7));
            return result;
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

        /// <summary>The name for all versions of a thing, and the table that tells them apart.</summary>
        static (List<RichTextComponentBase> Title, List<RichTextComponentBase> Table) Versions(ICoreClientAPI capi, WikiFamily family, ItemStack shown, Action<ItemStack> open, JournalPage journal)
        {
            var versions = journal?.Kinds(family, shown) ?? family.Versions;
            var (columns, rows) = WikiStats.Compare(capi, versions, journal?.HiddenStats(shown));
            int all = CountNames(family.Versions), found = CountNames(journal == null ? versions : versions.Where(journal.Seen.Found).ToList());
            var title = new List<RichTextComponentBase>(VtmlUtil.Richtextify(capi, "<strong>" + family.Title + "</strong>\n", CairoFont.WhiteSmallishText()));
            string count = journal == null ? Lang.Get("research:wiki-count", family.Versions.Count, shown.GetName()) + " " + Lang.Get("research:wiki-below") : Lang.Get(found < all ? "research:journal-kinds" : "research:journal-kinds-all", found, all, shown.GetName());
            title.AddRange(VtmlUtil.Richtextify(capi, count + "\n", CairoFont.WhiteDetailText()));
            title.Add(new ClearFloatTextComponent(capi, 7));
            if (journal != null && found < 2) return (title, new());
            var table = Section(capi, "research:wiki-allversions", Lang.Get("research:wiki-pick"));
            table.Add(new ClearFloatTextComponent(capi, 7));
            table.Add(new WikiVersionsTile(capi, columns, rows, shown, open));
            table.Add(new ClearFloatTextComponent(capi, 3));
            if (found < all) table.AddRange(VtmlUtil.Richtextify(capi, Uncovered.Grey(Lang.Get("research:part-kinds", all - found)) + "\n", CairoFont.WhiteDetailText()));
            return (title, table);
        }

        static int CountNames(List<ItemStack> stacks) => stacks.Select(stack => stack.GetName()).Distinct().Count();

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

        /// <summary>What the game heads a page's sections with: how to get the thing, and what it is for. The rest follows after.</summary>
        internal static readonly string[] GetTitles = { "Created by", "Obtained by breaking", "handbook-obtainedby-block-harvesting", "Obtained by killing", "handbook-obtainedby-killing-harvesting", "Found in", "Occurs in host rock", "Alloyed from", "Drops when broken", "research:journal-get" };
        internal static readonly string[] UseTitles = { "Ingredient for", "Alloy for" };

        /// <summary>Takes a page apart at its headings. What comes before the first one is the description.</summary>
        internal static (List<RichTextComponentBase> Intro, List<(string Title, List<RichTextComponentBase> Parts)> Sections) TakeApart(RichTextComponentBase[] parts)
        {
            var known = GetTitles.Concat(UseTitles).Select(title => Lang.Get(title)).ToHashSet();
            var intro = new List<RichTextComponentBase>();
            var sections = new List<(string Title, List<RichTextComponentBase> Parts)>();
            for (int i = 0; i < parts.Length; i++)
            {
                bool Heads(int at) => at < parts.Length && parts[at].GetType() == typeof(RichTextComponent) && ((RichTextComponent)parts[at]).Font?.FontWeight == FontWeight.Bold && ((RichTextComponent)parts[at]).DisplayText.EndsWith('\n');
                string TitleAt(int at) => ((RichTextComponent)parts[at]).DisplayText.Trim();
                bool gap = parts[i] is ClearFloatTextComponent;
                if (gap ? Heads(i + 1) : Heads(i) && known.Contains(TitleAt(i)))
                {
                    sections.Add((TitleAt(gap ? i + 1 : i), new() { parts[i] }));
                    if (gap) sections[^1].Parts.Add(parts[++i]);
                }
                else (sections.Count == 0 ? intro : sections[^1].Parts).Add(parts[i]);
            }
            return (intro, sections);
        }

        /// <summary>Whether something that grows or lies in the world gives a thing when broken.</summary>
        static bool IsNatural(ICoreAPI api, CollectibleObject thing) => ObjectCacheUtil.GetOrCreate(api, "research-natural", () =>
            api.World.Blocks.Where(block => block?.Code != null && block.CreativeInventoryTabs?.Any(tab => tab is "flora" or "terrain") == true).SelectMany(block => block.Drops ?? Array.Empty<BlockDropItemStack>())
                .Select(drop => drop?.ResolvedItemstack?.Collectible).Where(one => one != null).ToHashSet()).Contains(thing);

        internal static List<RichTextComponentBase> Section(ICoreClientAPI capi, string title, string text)
        {
            // The same kind of heading as the game's, so that a page can be taken apart at it
            var parts = new List<RichTextComponentBase> { new ClearFloatTextComponent(capi, 14), new RichTextComponent(capi, Lang.Get(title) + "\n", CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold).WithLineHeightMultiplier(1.2)) };
            if (text != null) ThingPage.AddText(capi, parts, text);
            return parts;
        }

        /// <summary>How many things that can be made with something are pictured at the top, and how many of them are named.</summary>
        const int MaxPictured = 22, MaxNamed = 3;

        /// <summary>What someone who has a thing can do with it.</summary>
        internal static List<RichTextComponentBase> Uses(ICoreClientAPI capi, ItemStack stack, KnownRecipes recipes, Action<ItemStack> open)
        {
            var parts = new List<RichTextComponentBase>();
            var now = recipes.MadeWith(stack.Collectible, true);
            if (now.Count > 0)
            {
                parts.AddRange(Section(capi, "research:wiki-now", Lang.Get("research:wiki-now-1")));
                parts.Add(new WikiListTile(capi, now.Take(MaxPictured).ToList(), open));
            }
            return parts;
        }

        /// <summary>What a material is used for, in words, or null.</summary>
        public static string MainUses(ItemStack stack, KnownRecipes recipes)
        {
            var titles = recipes.MadeWith(stack.Collectible, false).Select(recipes.TitleOf).Distinct().ToList();
            var lines = new List<string>();
            if (titles.Count > 0) lines.Add(titles.Count > MaxNamed ? Lang.Get("research:wiki-mainuse-more", string.Join(", ", titles.Take(MaxNamed)), titles.Count - MaxNamed) : Lang.Get("research:wiki-mainuse", string.Join(", ", titles)));
            if (stack.Collectible.CombustibleProps?.SmeltedStack?.ResolvedItemstack is ItemStack heated) lines.Add(Lang.Get("research:wiki-mainuse-fire", heated.GetName()));
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        /// <summary>Puts the tools for a block beside its picture, right below the name.</summary>
        internal static Collecting AddTools(ICoreClientAPI capi, List<RichTextComponentBase> intro, ItemStack stack, KnownRecipes recipes, Action<ItemStack> open)
        {
            if (stack.Block == null) return null;
            Collecting collect = Collecting.For(capi, stack);
            if (ToolRatings.For(capi, stack.Block) is not { Count: > 0 } tools) return collect;
            int name = intro.FindIndex(part => part is RichTextComponent text && text.DisplayText.Contains('\n'));
            intro.InsertRange(name + 1, new RichTextComponentBase[] { new WikiToolsTile(capi, tools, collect, stack.Block.RequiredMiningTier, recipes, open), new RichTextComponent(capi, "\n", CairoFont.WhiteDetailText()) });
            return collect;
        }

        /// <summary>The page of a thing. The wiki shows all of it.</summary>
        /// <param name="parts">The page as the game writes it.</param>
        /// <param name="journal">For the same page in a player's journal: what they have uncovered of it.</param>
        public static RichTextComponentBase[] Improve(ICoreClientAPI capi, GuiHandbookPage page, RichTextComponentBase[] parts, KnowledgeBook book, WikiTopics topics, WikiFamilies families, ActionConsumable<string> openPage, KnownRecipes recipes = null, JournalPage journal = null)
        {
            ItemStack stack = (page as GuiHandbookItemStackPage)?.Stack;
            if (stack == null) return StandStill(capi, parts, openPage, families);
            void Open(ItemStack other)
            {
                if (journal != null) journal.Open(other);
                else openPage(PageOf(capi, other));
            }

            WikiFamily family = journal == null ? families.Of(GuiHandbookItemStackPage.PageCodeForStack(stack)) : families.Of(stack);
            if (family?.Versions.Count < 2) family = null;
            var (intro, sections) = TakeApart(topics.LinkCreatures(StandStill(capi, journal?.Reduce(parts, stack) ?? parts, openPage, families, family == null || journal != null ? null : families.RecipesFor(family))).ToArray());
            var result = new List<RichTextComponentBase>();
            var (title, table) = family == null ? (new(), new()) : Versions(capi, family, stack, Open, journal);

            Collecting collect = AddTools(capi, intro, stack, recipes, Open);
            if (collect?.ForHarvest == true) journal?.DropMaterialFacts(intro);

            // The game's own order of the titles is by how it works them out; this is by what helps most
            List<RichTextComponentBase> Take(string[] titles)
            {
                var names = titles.Select(one => Lang.Get(one)).ToList();
                var some = sections.Where(section => names.Contains(section.Title)).OrderBy(section => names.IndexOf(section.Title)).ToList();
                sections.RemoveAll(some.Contains);
                return some.SelectMany(section => section.Parts).ToList();
            }
            // Reeds are cut, even though a basket can be taken apart into reeds
            var get = Take(IsNatural(capi, stack.Collectible) ? GetTitles.Skip(1).Append(GetTitles[0]).ToArray() : GetTitles);
            bool drops = get.OfType<RichTextComponent>().Any(part => part.DisplayText.Trim() == Lang.Get("Drops when broken")), gettable = get.OfType<RichTextComponent>().Any(part => part.Font?.FontWeight == FontWeight.Bold && part.DisplayText.Trim() != Lang.Get("Drops when broken"));
            var use = Take(UseTitles);
            if (journal?.Seen.Found(stack) != false && WikiTables.PlaceOf(capi, topics, stack) is string place) get.AddRange(Section(capi, "research:wiki-place", WikiTopics.Format(place)));
            var links = topics.LinksFor(stack, journal?.Seen) is string about ? Section(capi, "research:wiki-howitworks", about) : new();

            result.AddRange(title);
            result.AddRange(intro);
            bool held = recipes?.HasHeld(stack) == true;
            if (recipes != null)
            {
                bool canMake = family == null ? families.Of(stack) is WikiFamily only && recipes.Known().ContainsKey(only.Key) : recipes.Known().ContainsKey(family.Key);
                string status = Lang.Get(held ? "research:wiki-held" : "research:wiki-unheld") + (canMake ? " " + Lang.Get("research:wiki-canmake") : !held && gettable ? " " + Lang.Get("research:wiki-unheld-get") : !held && drops && journal == null ? " " + Lang.Get("research:wiki-unheld-break") : "");
                if (held && journal == null && MainUses(stack, recipes) is string main) status += "\n" + main;
                result.Add(new ClearFloatTextComponent(capi, 7));
                if (held || canMake || gettable || collect?.Whole != ToolFit.Useless) ThingPage.AddText(capi, result, "<font color=\"" + (held ? "#9edb8f" : "#f2c14e") + "\">" + status + "</font>");
                if (held) result.AddRange(Uses(capi, stack, recipes, Open));
            }
            result.AddRange(held ? use.Concat(get) : get.Concat(links).Concat(use));
            result.AddRange(table);
            if (held) result.AddRange(links);
            result.AddRange(sections.SelectMany(section => section.Parts));
            result.AddRange(journal?.Notes() ?? Notes(capi, stack, book));
            if (journal?.FullWiki != null)
            {
                result.Add(new ClearFloatTextComponent(capi, 14));
                result.Add(new LinkTextComponent(capi, Lang.Get("research:journal-wiki") + "\n", CairoFont.WhiteSmallText(), _ => journal.FullWiki()));
            }
            return result.ToArray();
        }
    }

    [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "onComposePage")]
    static class HandbookPagePatch
    {
        static void Postfix(GuiHandbookPage page, GuiComposer detailViewGui, ActionConsumable<string> openDetailPageFor)
        {
            // Guides flip through pictures as decoration
            if (page is GuiHandbookTextPage or GuiHandbookTutorialPage or TextPage) return;
            ICoreClientAPI capi = detailViewGui.Api;
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            GuiElementRichtext text = detailViewGui.GetRichtext("richtext");
            if (client == null || text == null) return;
            try
            {
                text.Components = Wiki.Improve(capi, page, text.Components, client.Book, client.Topics, client.Families, openDetailPageFor, client.Recipes);
            }
            catch (Exception e)
            {
                // Another mod's page may hold something unexpected; the game's own version of it still works
                capi.Logger.Error("[research] Could not rework the handbook page {0}: {1}", page.PageCode, e);
            }
        }
    }
}

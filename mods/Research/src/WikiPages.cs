using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Text.RegularExpressions;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Which versions of a thing share a page, from config/wiki/pages.json of any mod.</summary>
    public class WikiPageRule
    {
        /// <summary>Item and block codes. Each may contain *.</summary>
        public string[] Things = Array.Empty<string>();
        /// <summary>The variant groups that make for a page of their own. Everything else goes on one page.</summary>
        public string[] By = Array.Empty<string>();
        /// <summary>For the title, from the language file: "page-name", or "page-name-variant" with <see cref="By"/>. Also joins different things with the same name.</summary>
        public string Name;
    }

    public class WikiPagesFile
    {
        public WikiPageRule[] Pages = Array.Empty<WikiPageRule>();
        /// <summary>The things in each category. The first that fits counts, before anything the game itself says about a thing.</summary>
        public Dictionary<string, string[]> Categories = new();
        /// <summary>What is told on the page of something bigger instead of being listed.</summary>
        public WikiWholeRule[] Wholes = Array.Empty<WikiWholeRule>();
        /// <summary>Things that the game's handbook leaves out, though players come across them. Those that share a page with one of these need no mention.</summary>
        public string[] Include = Array.Empty<string>();
    }

    public static class WikiIncluded
    {
        /// <summary>Has the handbook make pages for what it leaves out. To be called before it does.</summary>
        public static void Apply(ICoreAPI api)
        {
            var included = api.Assets.GetMany<WikiPagesFile>(api.Logger, "config/wiki/pages.json").Values.SelectMany(file => WikiTopic.Patterns(file.Include)).ToArray();
            foreach (CollectibleObject thing in api.World.Collectibles)
            {
                if (thing?.Code == null || !included.Any(pattern => WildcardUtil.Match(pattern, thing.Code))) continue;
                // Versions of a block can share their attributes
                var attributes = thing.Attributes?.Token?.DeepClone() as JObject ?? new JObject();
                if (attributes["handbook"] is not JObject handbook) attributes["handbook"] = handbook = new JObject();
                handbook["exclude"] = false;
                handbook["include"] = true;
                thing.Attributes = new JsonObject(attributes);
            }
        }
    }

    /// <summary>All versions of one thing, such as the hammers of every metal.</summary>
    public class WikiFamily
    {
        public string Key, Title, Category;
        public List<ItemStack> Versions = new();
        /// <summary>The version that decided the category.</summary>
        public ItemStack SortedBy;

        /// <summary>The version that search words fit best, or null if the title fits them just as well.</summary>
        public ItemStack BestFor(string[] words)
        {
            int Score(string name) => words.Sum(word => Regex.IsMatch(name, @"\b" + Regex.Escape(word) + @"\b") ? 3 : name.Contains(word) ? 1 : 0);
            names ??= Versions.Select(stack => stack.GetName().ToSearchFriendly().ToLowerInvariant()).ToArray();
            int best = -1, most = Score(Title.ToSearchFriendly().ToLowerInvariant());
            for (int i = 0; i < names.Length; i++)
            {
                int score = Score(names[i]);
                if (score > most) (best, most) = (i, score);
            }
            return best < 0 ? null : Versions[best];
        }
        string[] names;
    }

    /// <summary>Sorts the things of the handbook into pages, and the pages into categories.</summary>
    public class WikiFamilies
    {
        public const string CategoryPrefix = "wiki-";

        /// <summary>Lists every block there is, whatever other category it is in.</summary>
        public const string AllBlocks = "allblocks";

        /// <summary>The tabs beside the handbook, and what is one step inside each. Codes without the prefix are kinds of pages that aren't about a thing.</summary>
        public static readonly (string Code, string[] Categories)[] Groups =
        {
            ("guides", new[] { "guide", "wikitopic", "tutorial" }),
            ("flora", new[] { "wikitopic-flora", "wiki-plants", "wiki-farming" }),
            ("fauna", new[] { "wikitopic-fauna", "wikicreature", "wiki-animals" }),
            ("geology", new[] { "wikitopic-geology", "wiki-ground", "wiki-ores" }),
            ("food", new[] { "wikitopic-food", "wiki-ingredients", "wiki-meals", "wiki-drink" }),
            ("gear", new[] { "wikitopic-gear", "wiki-tools", "wiki-combat", "wiki-clothing" }),
            ("construction", new[] { "wikitopic-construction", "wiki-machines", "wiki-mechanics", "wiki-building", "wiki-furniture" }),
            ("materials", new[] { "wikitopic-materials", "wiki-metal", "wiki-liquids", "wiki-materials" }),
            ("ruins", new[] { "wiki-ruins", "wikistory" }),
            ("blocks", new[] { AllBlocks })
        };

        /// <summary>Whether a category is one of things that players make, rather than find.</summary>
        public static bool IsCrafted(string category) => GroupOf(CategoryPrefix + category) is "food" or "gear" or "construction" or "materials";

        /// <summary>Whether a page is listed in a category.</summary>
        public static bool IsIn(GuiHandbookPage page, string category) => page is not ThingPage { Unfound: true } && (category == AllBlocks ? page is GuiHandbookItemStackPage { Stack.Block: not null } : page.CategoryCode == category && page is not ThingPage { IsPart: true });

        /// <summary>The kinds of things.</summary>
        public static readonly string[] Categories = Groups.SelectMany(group => group.Categories).Where(code => code.StartsWith(CategoryPrefix)).Select(code => code.Substring(CategoryPrefix.Length)).ToArray();

        /// <summary>The group of a category. What other mods add stands with the guides.</summary>
        public static string GroupOf(string category) => Groups.FirstOrDefault(group => group.Categories.Contains(category)).Code ?? "guides";

        /// <summary>Variant groups that only say what a thing is made of, or how it stands in the world.</summary>
        static readonly HashSet<string> SameThing = new()
        {
            "metal", "wood", "rock", "stone", "material", "color", "colour", "glass", "cover", "side", "rot", "rotation", "orientation", "horizontalorientation", "verticalorientation", "position",
            "knobOrientation", "attachment", "updown", "vertical", "facing", "xz", "grade", "height", "flow", "grasscoverage", "rockwithdeposit", "variant", "variants", "stage", "size", "tier", "part", "amount", "pattern", "layout"
        };

        public static readonly HashSet<EnumTool> Weapons = new() { EnumTool.Sword, EnumTool.Spear, EnumTool.Bow, EnumTool.Shield, EnumTool.Sling, EnumTool.Club, EnumTool.Mace, EnumTool.Halberd, EnumTool.Polearm, EnumTool.Warhammer, EnumTool.Javelin };

        readonly ICoreAPI api;
        readonly List<(AssetLocation[] Things, WikiPageRule Rule)> rules = new();
        readonly List<(AssetLocation Thing, string Category)> sorted = new();
        readonly Dictionary<string, WikiFamily> byPage = new();
        readonly List<WikiWholeRule> wholes = new();
        /// <summary>What is a part of what. Null before the pages are sorted.</summary>
        public WikiWholes Wholes { get; private set; }
        public List<WikiFamily> All { get; private set; } = new();

        public WikiFamilies(ICoreAPI api)
        {
            this.api = api;
            foreach (WikiPagesFile file in api.Assets.GetMany<WikiPagesFile>(api.Logger, "config/wiki/pages.json").Values)
            {
                wholes.AddRange(file.Wholes);
                rules.AddRange(file.Pages.Select(rule => (WikiTopic.Patterns(rule.Things), rule)));
                sorted.AddRange(file.Categories.SelectMany(category => WikiTopic.Patterns(category.Value).Select(thing => (thing, category.Key))));
            }
        }

        readonly Dictionary<CollectibleObject, WikiFamily> byThing = new();
        volatile bool ready;
        /// <summary>Whether the pages have been sorted. The game loads them on another thread after joining.</summary>
        public bool Ready => ready;
        public event Action Sorted;

        public WikiFamily Of(string pageCode) => byPage.GetValueOrDefault(pageCode);
        /// <summary>The page of a thing, whatever its attributes.</summary>
        public WikiFamily Of(CollectibleObject thing) => ready ? byThing.GetValueOrDefault(thing) : null;
        public WikiFamily Of(ItemStack stack) => ready ? byPage.GetValueOrDefault(GuiHandbookItemStackPage.PageCodeForStack(stack)) ?? byThing.GetValueOrDefault(stack.Collectible) : null;

        public void Sort(IEnumerable<ItemStack> stacks)
        {
            ready = false;
            byPage.Clear();
            byThing.Clear();
            var families = new Dictionary<string, WikiFamily>();
            var ruleOf = new Dictionary<CollectibleObject, WikiPageRule>();
            foreach (ItemStack stack in stacks)
            {
                CollectibleObject thing = stack.Collectible;
                if (!ruleOf.TryGetValue(thing, out WikiPageRule rule)) rule = ruleOf[thing] = rules.Find(one => one.Things.Any(pattern => WildcardUtil.Match(pattern, thing.Code))).Rule;
                string key = KeyOf(stack, rule);
                if (!families.TryGetValue(key, out WikiFamily family)) family = families[key] = new WikiFamily { Key = key };
                family.Versions.Add(stack);
            }
            foreach (WikiFamily family in families.Values)
            {
                CollectibleObject thing = family.Versions[0].Collectible;
                family.Title = TitleOf(family, ruleOf[thing]);
                family.SortedBy = family.Versions[0];
                family.Category = CategoryOf(family.SortedBy);
            }

            // What goes by one name needs only one page
            var joined = new Dictionary<WikiFamily, WikiFamily>();
            All = families.Values.GroupBy(family => family.Versions[0].Class + family.Versions[0].Collectible.Code.Domain + family.Versions[0].Collectible.FirstCodePart() + family.Title).Select(same =>
            {
                WikiFamily family = same.First();
                foreach (WikiFamily other in same.Skip(1))
                {
                    family.Versions.AddRange(other.Versions);
                    joined[other] = family;
                }
                return family;
            }).ToList();
            foreach (var same in All.GroupBy(family => family.Title.ToLowerInvariant()).Where(same => same.Count() > 1)) TellApart(same.ToList());
            All = All.OrderBy(family => family.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (WikiFamily family in All)
            {
                family.Versions = MaterialOrder.Sort(family.Versions).ToList();
                foreach (ItemStack stack in family.Versions)
                {
                    byPage[GuiHandbookItemStackPage.PageCodeForStack(stack)] = family;
                    byThing.TryAdd(stack.Collectible, family);
                }
            }
            // The handbook leaves out what grows in the world, such as the trunks of trees
            foreach (CollectibleObject thing in api.World.Collectibles)
            {
                if (thing?.Code == null || byThing.ContainsKey(thing)) continue;
                WikiPageRule rule = rules.Find(one => one.Things.Any(pattern => WildcardUtil.Match(pattern, thing.Code))).Rule;
                if (families.TryGetValue(KeyOf(new ItemStack(thing), rule), out WikiFamily family)) byThing[thing] = joined.GetValueOrDefault(family) ?? family;
            }
            Wholes = new WikiWholes(wholes, All);
            ready = true;
            Sorted?.Invoke();
        }

        /// <summary>An item and a block can go by one name, such as a piece of anthracite and the rock it's found in. The block then says which it is.</summary>
        static void TellApart(List<WikiFamily> same)
        {
            if (same.All(family => family.Versions[0].Class == EnumItemClass.Block)) return;
            foreach (WikiFamily family in same)
            {
                if (family.Versions[0].Block is not Block block) continue;
                string kind = block.BlockMaterial switch { EnumBlockMaterial.Ore => "ore", EnumBlockMaterial.Plant => "plant", _ => "block" };
                family.Title = Lang.Get("research:page-title-" + kind, family.Title);
            }
        }

        static string KeyOf(ItemStack stack, WikiPageRule rule)
        {
            CollectibleObject thing = stack.Collectible;
            string kind = stack.Class + "|" + thing.Code.Domain + ":" + thing.FirstCodePart();
            if (rule != null)
            {
                string by = string.Join("|", rule.By.Select(group => thing.Variant[group]));
                return rule.Name == null ? kind + "|" + by : "page|" + rule.Name + "|" + by;
            }
            // The game's own idea of what is alike, but every food is a page of its own
            string[] alike = stack.ItemAttributes?["handbook"]?["groupBy"].AsArray<string>();
            if (alike?.Length > 0 && thing.NutritionProps == null) return kind + "|" + alike[0];
            return kind + "|" + string.Join("|", thing.Variant.Where(variant => !SameThing.Contains(variant.Key)).Select(variant => variant.Value));
        }

        static string TitleOf(WikiFamily family, WikiPageRule rule)
        {
            string shared = WikiNames.Shared(family.Versions.Select(stack => stack.GetName()).Distinct().ToList());
            if (rule?.Name == null) return shared;
            CollectibleObject thing = family.Versions[0].Collectible;
            return Lang.GetIfExists("research:page-" + string.Join("-", rule.By.Select(group => thing.Variant[group]).Prepend(rule.Name)), shared) ?? Lang.GetIfExists("research:page-" + rule.Name, shared) ?? shared;
        }

        public string CategoryOf(ItemStack stack) => WikiSorting.Of(api, stack, sorted).Category;

        /// <summary>How the page of a thing got its category.</summary>
        public WikiSorting SortingOf(WikiFamily family) => WikiSorting.Of(api, family.SortedBy, sorted);

        /// <summary>Recipes that make any version of a thing.</summary>
        public GridRecipe[] RecipesFor(WikiFamily family)
        {
            recipes ??= api.World.GridRecipes.Where(recipe => recipe.ShowInCreatedBy && recipe.Output?.ResolvedItemStack != null).ToLookup(recipe => recipe.Output.ResolvedItemStack.Collectible);
            return family.Versions.Select(stack => stack.Collectible).Distinct().SelectMany(thing => recipes[thing]).ToArray();
        }
        ILookup<CollectibleObject, GridRecipe> recipes;
    }

    /// <summary>The entry of a thing in the handbook's lists. The game's pages of its versions stay for links to them, but aren't listed.</summary>
    public class WikiFamilyPage : GuiHandbookItemStackPage
    {
        public const string Prefix = "wiki-page-";
        static readonly AccessTools.FieldRef<GuiHandbookItemStackPage, bool> Unlisted = AccessTools.FieldRefAccess<GuiHandbookItemStackPage, bool>("isDuplicate");

        public WikiFamily Family { get; }
        readonly Dictionary<string, GuiHandbookItemStackPage> pages;
        readonly string pageCode, title;
        string text;
        string[] words = Array.Empty<string>();
        bool markedHeld;
        /// <summary>For the names of things the player has held.</summary>
        public static readonly double[] HeldColor = { 0.62, 0.86, 0.56, 1 };

        /// <summary>What stands in the search box.</summary>
        public static string[] SearchWords { get; set; } = Array.Empty<string>();

        /// <summary>Takes in what is being searched for. Returns whether there is anything.</summary>
        public static bool SearchFor(string text)
        {
            SearchWords = (text ?? "").ToSearchFriendly().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return SearchWords.Length > 0;
        }

        public override string PageCode => pageCode;
        /// <summary>Not a tab. A search and the list of all blocks still have these.</summary>
        public const string PartCategory = "wiki-part";
        public override string CategoryCode => isPart ? PartCategory : WikiFamilies.CategoryPrefix + Family.Category;
        readonly bool isPart;
        public override bool IsDuplicate => false;
        public override bool IsCraftable => Family.Versions.Any(stack => PageOf(stack).IsCraftable);

        WikiFamilyPage(ICoreClientAPI capi, WikiFamily family, Dictionary<string, GuiHandbookItemStackPage> pages, bool isPart) : base(capi, family.Versions[0])
        {
            this.isPart = isPart;
            Family = family;
            this.pages = pages;
            pageCode = Prefix + family.Key;
            title = family.Title.ToSearchFriendly();
            searchWeightOffset = family.Versions.Max(stack => PageOf(stack).searchWeightOffset);
        }

        GuiHandbookItemStackPage PageOf(ItemStack stack) => pages[PageCodeForStack(stack)];

        /// <summary>The game's page of the version to show: the one that was searched for, else the first.</summary>
        public GuiHandbookItemStackPage Shown => PageOf(Stack);

        public override PageText GetPageText()
        {
            if (words != SearchWords)
            {
                words = SearchWords;
                ItemStack best = words.Length == 0 ? null : Family.BestFor(words);
                Stack = best ?? Family.Versions[0];
                dummySlot.Itemstack = Stack;
                TextCacheTitle = best == null ? title : Shown.TextCacheTitle;
            }
            text ??= string.Join("\n", Family.Versions.Select(stack => PageOf(stack).TextCacheAll).Distinct());
            return new PageText { Title = TextCacheTitle, Text = text };
        }

        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWidth, double cellHeight)
        {
            bool held = ResearchSystem.Of(capi)?.Client?.Recipes.HasHeld(Stack) == true;
            if (Texture == null || held != markedHeld)
            {
                markedHeld = held;
                Texture?.Dispose();
                // This writes the name of the version, and sets up what drawing the picture needs
                Recompose(capi);
                Texture.Dispose();
                Texture = new TextTextureUtil(capi).GenTextTexture(Family.Title, held ? CairoFont.WhiteSmallText().WithColor(HeldColor) : CairoFont.WhiteSmallText());
            }
            base.RenderListEntryTo(capi, dt, x, y, cellWidth, cellHeight);
        }

        public override void ComposePage(GuiComposer detailViewGui, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openDetailPageFor) =>
            Shown.ComposePage(detailViewGui, textBounds, allstacks, openDetailPageFor);

        /// <summary>The game can put pages into groups that fold out. A family is such a group already.</summary>
        public static IEnumerable<GuiHandbookPage> Flat(IEnumerable<IFlatListItem> items) =>
            items.SelectMany(item => item is INestedListItemWithChildren group ? Flat(group.Children) : item is GuiHandbookPage page ? new[] { page } : Array.Empty<GuiHandbookPage>());

        /// <summary>Takes the game's pages out of the lists and puts one for each family in.</summary>
        public static List<GuiHandbookPage> Merge(ICoreClientAPI capi, List<GuiHandbookPage> pages, WikiFamilies families, System.Func<ItemStack, bool> hasOther)
        {
            var things = new Dictionary<string, GuiHandbookItemStackPage>();
            foreach (GuiHandbookPage page in pages)
            {
                // Other mods may have pages of their own making
                if (page.GetType() != typeof(GuiHandbookItemStackPage) || page.IsDuplicate) continue;
                var thing = (GuiHandbookItemStackPage)page;
                if (!hasOther(thing.Stack)) things[page.PageCode] = thing;
                Unlisted(thing) = true;
            }
            families.Sort(things.Values.Select(page => page.Stack));
            var merged = families.All.Select(family => (GuiHandbookPage)new WikiFamilyPage(capi, family, things, families.Wholes.IsPart(family) && WikiWholes.IsTucked(family))).ToList();
            return merged.Concat(pages).ToList();
        }
    }

    [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "onCreatePagesAsync")]
    static class HandbookPagesPatch
    {
        static void Postfix(ref List<IFlatListItem> __result, ICoreClientAPI ___capi)
        {
            ResearchClient client = ResearchSystem.Of(___capi)?.Client;
            if (client == null || ___capi.IsShuttingDown) return;
            var pages = WikiFamilyPage.Flat(__result).ToList();
            // The pages that aren't about a thing, for the journal to share
            client.WikiPages = pages.Where(page => page is not GuiHandbookItemStackPage && !page.IsDuplicate).ToList();
            pages.InsertRange(0, GuidePage.Whole(___capi));
            __result = WikiFamilyPage.Merge(___capi, pages, client.Families, client.Topics.HasCreature).ToList<IFlatListItem>();
            client.Outdate();
        }
    }

    /// <summary>
    /// The game's handbook window with the wiki's tabs, lists and search.
    /// It is a class of its own because Harmony can't be used on the window the game builds on, GuiDialogHandbook&lt;T&gt;:
    /// .NET compiles a busy method a second time, and for a generic class the patches are then lost without a word.
    /// </summary>
    public class WikiHandbook : GuiDialogSurvivalHandbook
    {
        /// <summary>The one that was made last, which is the one in use.</summary>
        static WikiHandbook current;

        /// <summary>The tab whose pages were listed last, outside of a search.</summary>
        string listed;
        bool listing;

        public WikiHandbook(ICoreClientAPI capi, OnCreatePagesDelegate<LoadCraftableInfoWorkSpace> createPages, OnComposePageDelegate composePage) : base(capi, createPages, composePage)
        {
            listed = currentCatgoryCode;
            current = this;
        }

        bool Searching => !string.IsNullOrWhiteSpace(currentSearchText);

        /// <summary>The entry of the list in the history, if that is what is open.</summary>
        BrowseHistoryElement Listed => browseHistory.Count > 0 && browseHistory.Peek().Page == null ? browseHistory.Peek() : null;

        /// <summary>Makes the list. A search goes through everything, whatever tab is open.</summary>
        void List()
        {
            // A search with a pattern already went through everything
            if (listing || currentFilterRegex != null) return;
            bool searching = WikiFamilyPage.SearchFor(currentSearchText);
            if (!searching) currentCatgoryCode ??= Listed?.CategoryCode ?? HandbookTabs.First;
            string tab = currentCatgoryCode;
            listing = true;
            try
            {
                if (searching || tab is WikiFamilies.AllBlocks or Bookmarks.Category) currentCatgoryCode = null;
                FilterItems();
            }
            finally
            {
                listing = false;
                currentCatgoryCode = tab;
            }
            if (!searching)
            {
                listed = tab;
                // The game takes the tab from here when it makes the window anew
                if (Listed is BrowseHistoryElement at) at.CategoryCode = tab;
                if (tab is WikiFamilies.AllBlocks or Bookmarks.Category)
                    shownHandbookListItems.RemoveAll(page => tab == Bookmarks.Category ? ResearchSystem.Of(capi)?.Client?.Bookmarks.Has((GuiHandbookPage)page) != true : !WikiFamilies.IsIn((GuiHandbookPage)page, tab));
            }
            HandbookTabs.Mark(overviewGui, tabs, searching ? null : tab);
        }

        protected override GuiTab[] genTabs(out int curTab)
        {
            // The game forgets the tab when the window closes. It opens on the one that was open last, whose pages are still listed.
            if (!Searching && Listed is { CategoryCode: null } at) at.CategoryCode = currentCatgoryCode = listed ?? HandbookTabs.First;
            bool marked = ResearchSystem.Of(capi)?.Client?.Bookmarks.Any == true;
            // The last bookmark may be gone, or the game may remember the tab from another world
            string open = currentCatgoryCode == null || currentCatgoryCode == Bookmarks.Category && !marked ? HandbookTabs.First : currentCatgoryCode;
            GuiTab[] tabs = HandbookTabs.Tabs(categoryCodes, open);
            if (marked) tabs = HandbookTabs.WithBookmarks(tabs);
            curTab = Math.Max(HandbookTabs.IndexOf(tabs, open), 0);
            return tabs;
        }

        protected override void OnTabClicked(int index, GuiTab tab)
        {
            SelectTab((tab as HandbookTab).CategoryCode, false);
        }

        /// <summary>A click on a tab ends a search, and opens the group that the tab is in.</summary>
        public new void SelectTab(string code, bool updateGui = true)
        {
            if (code != null)
            {
                currentSearchText = "";
                currentFilterRegex = null;
                if (Listed is BrowseHistoryElement at)
                {
                    at.SearchText = "";
                    at.FilterRegex = null;
                    at.PosY = 0;
                }
            }
            base.SelectTab(code, updateGui);
            if (code != null) initOverviewGui();
        }

        /// <summary>The item that places a creature leads to the page of the creature.</summary>
        public override bool OpenDetailPageFor(string pageCode) => base.OpenDetailPageFor(ResearchSystem.Of(capi)?.Client?.Topics?.CreaturePageFor(pageCode) ?? pageCode);

        public override void OnRenderGUI(float deltaTime)
        {
            // The game marks a tab whenever it makes the window anew, also during a search
            if (Searching) HandbookTabs.Mark(null, tabs, null);
            base.OnRenderGUI(deltaTime);
        }

        /// <summary>Puts this window in the place of the game's.</summary>
        [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "Event_LevelFinalize")]
        static class MakePatch
        {
            static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> code)
            {
                Type[] takes = { typeof(ICoreClientAPI), typeof(OnCreatePagesDelegate<LoadCraftableInfoWorkSpace>), typeof(OnComposePageDelegate) };
                var (games, ours) = (AccessTools.Constructor(typeof(GuiDialogSurvivalHandbook), takes), AccessTools.Constructor(typeof(WikiHandbook), takes));
                int made = 0;
                foreach (CodeInstruction step in code)
                {
                    if (step.opcode == OpCodes.Newobj && Equals(step.operand, games))
                    {
                        step.operand = ours;
                        made++;
                    }
                    yield return step;
                }
                if (made != 1) throw new InvalidOperationException("Expected the handbook to be made once, found " + made);
            }
        }

        /// <summary>The game ends every change of the list with this, which is the place to make ours.</summary>
        [HarmonyPatch(typeof(GuiElementNestedList), nameof(GuiElementNestedList.CalcTotalHeight))]
        static class ListPatch
        {
            static void Prefix(GuiElementNestedList __instance)
            {
                if (current?.overviewGui?.GetNestedList("stacklist") == __instance) current.List();
            }
        }

        /// <summary>A link to a tab.</summary>
        [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "onHandBookLinkClicked")]
        static class LinkPatch
        {
            const string ToTab = "handbook://tab-";
            static bool Prefix(LinkTextComponent comp, GuiDialogSurvivalHandbook ___dialog)
            {
                if (___dialog is not WikiHandbook handbook || !comp.Href.StartsWith(ToTab, StringComparison.Ordinal)) return true;
                if (!handbook.IsOpened()) handbook.TryOpen();
                handbook.SelectTab(comp.Href.Substring(ToTab.Length));
                return false;
            }
        }
    }

    [HarmonyPatch(typeof(GuiHandbookMealRecipePage), nameof(GuiHandbookMealRecipePage.CategoryCode), MethodType.Getter)]
    static class HandbookMealPatch
    {
        static void Postfix(ref string __result) => __result = WikiFamilies.CategoryPrefix + "meals";
    }

    /// <summary>The tabs beside the handbook and the journal.</summary>
    public static class HandbookTabs
    {
        /// <summary>Where the handbook opens the first time.</summary>
        public const string First = "guide";
        /// <summary>Stands before the names of what is inside a group.</summary>
        public const string Inside = "•  ";

        /// <summary>Marks the tab whose pages are listed, or none if null.</summary>
        public static void Mark(GuiComposer gui, GuiTab[] tabs, string open)
        {
            int index = open == null ? -1 : IndexOf(tabs, open);
            if (index >= 0) gui?.GetVerticalTab("verticalTabs")?.SetValue(index, false);
            else if (open == null) foreach (GuiTab tab in tabs ?? Array.Empty<GuiTab>()) tab.Active = false;
        }

        public static GuiTab[] WithBookmarks(GuiTab[] tabs)
        {
            tabs[0].PaddingTop = 18;
            tabs = tabs.Prepend(new HandbookTab { CategoryCode = Bookmarks.Category, Name = Lang.Get("research:tab-bookmarks") }).ToArray();
            for (int i = 0; i < tabs.Length; i++) tabs[i].DataInt = i;
            return tabs;
        }

        /// <summary>The tab that lists this category. Not the heading of a group, which only leads to one.</summary>
        public static int IndexOf(GuiTab[] tabs, string category) => Array.FindIndex(tabs ?? Array.Empty<GuiTab>(), tab => tab is HandbookTab and not GroupTab && ((HandbookTab)tab).CategoryCode == category);

        /// <param name="codes">The categories of the game and of other mods.</param>
        /// <param name="open">The category that is listed. Only its group shows what is inside. None if null.</param>
        /// <param name="has">Whether there is anything in a category. The others are left out.</param>
        public static GuiTab[] Tabs(IEnumerable<string> codes, string open, System.Func<string, bool> has = null)
        {
            var others = codes.Where(code => code != "stack" && !WikiFamilies.Groups.Any(group => group.Categories.Contains(code))).ToList();
            string openGroup = open is null or Bookmarks.Category ? null : WikiFamilies.GroupOf(open);
            var tabs = new List<GuiTab>();
            foreach (var (group, all) in WikiFamilies.Groups)
            {
                var categories = (group == "guides" ? all.Concat(others) : all).Where(code => has?.Invoke(code) != false).ToArray();
                if (categories.Length == 0) continue;
                string name = Lang.Get("research:group-" + group);
                int gap = tabs.Count == 0 ? 0 : 6;
                // Nothing to unfold
                if (all.Length == 1)
                {
                    tabs.Add(new HandbookTab { CategoryCode = categories[0], Name = name, PaddingTop = gap });
                    continue;
                }
                tabs.Add(new GroupTab { CategoryCode = categories[0], Name = name, PaddingTop = gap });
                if (group != openGroup) continue;
                foreach (string code in categories)
                    tabs.Add(new HandbookTab { CategoryCode = code, Name = Inside + (Lang.GetIfExists("research:category-" + code) ?? Lang.Get("handbook-category-" + code)) });
            }
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            return tabs.ToArray();
        }
    }

    /// <summary>The name of a group of tabs. A click opens the group, at the first thing inside.</summary>
    public class GroupTab : HandbookTab { }

    /// <summary>The game gives the tabs beside the handbook a fixed width, and cuts the first letters off when a name needs more.</summary>
    [HarmonyPatch(typeof(Vintagestory.API.Client.GuiComposerHelpers), nameof(Vintagestory.API.Client.GuiComposerHelpers.AddVerticalTabs))]
    public static class HandbookTabWidthPatch
    {
        static void Prefix(GuiTab[] tabs, ElementBounds bounds)
        {
            // Only tabs that hang on the left side of a handbook window, so they can grow away from it
            if (tabs.Length == 0 || !tabs.All(tab => tab is HandbookTab) || bounds.fixedX != -bounds.fixedWidth) return;
            bounds.fixedWidth = Math.Max(bounds.fixedWidth, WidthFor(tabs));
            bounds.fixedX = -bounds.fixedWidth;
            bounds.fixedHeight = Math.Max(bounds.fixedHeight, HeightFor(tabs));
        }

        /// <summary>As GuiElementVerticalTabs works it out: the longest name with 3 on both sides, and a little for the edge.</summary>
        public static double WidthFor(GuiTab[] tabs)
        {
            CairoFont font = CairoFont.WhiteDetailText().WithFontSize(17);
            return Math.Ceiling(tabs.Max(tab => font.GetTextExtents(tab.Name).Width) / RuntimeEnv.GUIScale) + 14;
        }

        public static double HeightFor(GuiTab[] tabs) => tabs.Sum(tab => tab.PaddingTop + 30);
    }
}

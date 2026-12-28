using System;
using System.Collections.Generic;
using System.Linq;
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
using Vintagestory.GameContent.Mechanics;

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
            ("engineering", new[] { "wikitopic-engineering", "wiki-tools", "wiki-combat", "wiki-clothing", "wiki-mechanics", "wiki-building", "wiki-furniture" }),
            ("geology", new[] { "wikitopic-geology", "wiki-ground", "wiki-ores" }),
            ("processing", new[] { "wikitopic-processing", "wiki-machines", "wiki-materials", "wiki-metal", "wiki-food", "wiki-liquids" }),
            ("ruins", new[] { "wiki-ruins", "wikistory" }),
            ("blocks", new[] { AllBlocks })
        };

        /// <summary>Whether a category is one of things that players make, rather than find.</summary>
        public static bool IsCrafted(string category) => GroupOf(CategoryPrefix + category) is "engineering" or "processing";

        /// <summary>Whether a page is listed in a category.</summary>
        public static bool IsIn(GuiHandbookPage page, string category) => category == AllBlocks ? page is GuiHandbookItemStackPage { Stack.Block: not null } : page.CategoryCode == category && page is not ThingPage { IsPart: true };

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

        /// <summary>The creative inventory's tabs, the most telling first.</summary>
        static readonly (string Tab, string Category)[] Tabs =
        {
            ("clothing", "clothing"), ("tools", "tools"), ("creatures", "animals"), ("mechanics", "mechanics"), ("clutter", "ruins"), ("flora", "plants"),
            ("construction", "building"), ("terrain", "ground"), ("aquatic", "ground"), ("decorative", "furniture")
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
                family.Category = CategoryOf(family.Versions[0]);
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

        public string CategoryOf(ItemStack stack)
        {
            CollectibleObject thing = stack.Collectible;
            var tags = api.CollectibleTagRegistry.SlowEnumerateTagNames(thing.GetTags(stack)).Where(tag => tag.StartsWith(CategoryPrefix)).Select(tag => tag.Substring(CategoryPrefix.Length)).ToList();
            if (tags.Find(Categories.Contains) is string tagged) return tagged;

            string category = sorted.Find(one => WildcardUtil.Match(one.Thing, thing.Code)).Category;
            // Many mods name their things the way the game does, such as ingot-something
            if (category == null && thing.Code.Domain != "game") category = sorted.Find(one => one.Category != "ruins" && one.Thing.Domain == "game" && WildcardUtil.Match(one.Thing.Path, thing.Code.Path)).Category;
            if (category == null || !Categories.Contains(category)) category = Guess(stack);
            // A tag can also name just the tab, and leave it to the rest to say where in there
            string group = tags.Find(tag => TabTags.ContainsKey(tag));
            return group == null || GroupOf(CategoryPrefix + category) == group ? category : TabTags[group];
        }

        /// <summary>The tags that name a tab, and what to list a thing under when nothing says more.</summary>
        public static readonly Dictionary<string, string> TabTags = new()
        {
            ["flora"] = "plants", ["fauna"] = "animals", ["engineering"] = "building", ["geology"] = "ground", ["processing"] = "materials"
        };

        /// <summary>Where a thing seems to belong that nothing is known about, such as one of another mod: by what it does, then the creative inventory's tabs, then its material.</summary>
        public static string Guess(ItemStack stack)
        {
            CollectibleObject thing = stack.Collectible;
            if (thing.GetTool(new DummySlot(stack)) is EnumTool tool) return Weapons.Contains(tool) ? "combat" : "tools";
            if (ByKind(thing) is string kind) return kind;
            bool liquid = thing.Attributes?["waterTightContainerProps"].Exists == true;
            if (thing.NutritionProps != null) return !liquid && thing.NutritionProps.FoodCategory is EnumFoodCategory.Fruit or EnumFoodCategory.Vegetable ? "farming" : "food";
            if (liquid && stack.Class == EnumItemClass.Item) return "liquids";
            if (thing.Attributes?["protectionModifiers"].Exists == true) return "combat";
            if (thing.Attributes?["backpack"].Exists == true) return "clothing";

            var tabs = (thing.CreativeInventoryTabs ?? Array.Empty<string>()).Concat((thing.CreativeInventoryStacks ?? Array.Empty<CreativeTabAndStackList>()).SelectMany(list => list.Tabs)).ToHashSet();
            string material = stack.Block == null ? null : ByMaterial(stack.Block.BlockMaterial);
            // Soil with grass on it is also under flora, and rock under construction
            if (tabs.Contains("terrain") && (material == "ground" || tabs.Contains("construction") && !tabs.Contains("flora"))) return "ground";
            foreach (var (tab, its) in Tabs)
            {
                if (!tabs.Contains(tab)) continue;
                // These two hold more than their name says
                return tab is "terrain" or "aquatic" ? material ?? its : its;
            }
            return material ?? (stack.Class == EnumItemClass.Item ? "materials" : "building");
        }

        /// <summary>What the game's own code for a thing tells, which other mods use as well. Null if nothing.</summary>
        static string ByKind(CollectibleObject thing) => thing switch
        {
            ItemPlantableSeed or BlockCrop or BlockFarmland => "farming",
            BlockMushroom => "plants",
            ItemOre or BlockLooseOres or BlockCrystal => "ores",
            ItemIngot => "metal",
            ItemClay or ItemStone or BlockLooseStones or BlockLooseRock => "ground",
            BlockToolMold or BlockIngotMold or BlockAnimalTrap => "tools",
            BlockBomb or ItemArrow => "combat",
            IMechanicalPowerBlock => "mechanics",
            BlockAnvil or BlockForge or BlockSmeltingContainer or BlockBarrel or BlockFirepit or BlockBloomery or BlockClayOven => "machines",
            BlockGenericTypedContainer => "furniture",
            BlockSeashell => "animals",
            _ => null
        };

        /// <summary>What a block's material tells, or null. A block whose file names none counts as stone, so stone tells nothing.</summary>
        static string ByMaterial(EnumBlockMaterial material) => material switch
        {
            EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves => "plants",
            EnumBlockMaterial.Ore => "ores",
            EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Snow or EnumBlockMaterial.Ice or EnumBlockMaterial.Water or EnumBlockMaterial.Lava => "ground",
            _ => null
        };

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
        public static string[] SearchWords = Array.Empty<string>();

        public override string PageCode => pageCode;
        /// <summary>Not a tab. A search and the list of all blocks still have these.</summary>
        public const string PartCategory = "wiki-part";
        public override string CategoryCode => isPart ? PartCategory : WikiFamilies.CategoryPrefix + Family.Category;
        readonly bool isPart;
        public override bool IsDuplicate => false;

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
            var merged = families.All.Select(family => (GuiHandbookPage)new WikiFamilyPage(capi, family, things, families.Wholes.IsPart(family))).ToList();
            return merged.Concat(pages).ToList();
        }
    }

    [HarmonyPatch(typeof(ModSystemSurvivalHandbook), "onCreatePagesAsync")]
    static class HandbookPagesPatch
    {
        static void Postfix(ref List<GuiHandbookPage> __result, ICoreClientAPI ___capi)
        {
            ResearchClient client = ResearchSystem.Of(___capi)?.Client;
            if (client == null || ___capi.IsShuttingDown) return;
            // The pages that aren't about a thing, for the journal to share
            client.WikiPages = __result.Where(page => page is not GuiHandbookItemStackPage && !page.IsDuplicate).ToList();
            __result.InsertRange(0, GuidePage.Whole(___capi));
            __result = WikiFamilyPage.Merge(___capi, __result, client.Families, client.Topics.HasCreature);
            client.Outdate();
        }
    }

    [HarmonyPatch(typeof(GuiDialogHandbook), nameof(GuiDialogHandbook.FilterItems))]
    static class HandbookSearchPatch
    {
        /// <summary>A search goes through everything, whatever tab is open.</summary>
        static void Prefix(GuiDialogHandbook __instance, string ___currentSearchText, ref string ___currentCatgoryCode, out string __state)
        {
            string text = (___currentSearchText ?? "").ToSearchFriendly().ToLowerInvariant();
            WikiFamilyPage.SearchWords = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (__instance is GuiDialogSurvivalHandbook && WikiFamilyPage.SearchWords.Length == 0) ___currentCatgoryCode ??= HandbookTabsPatch.First;
            __state = ___currentCatgoryCode;
            if (WikiFamilyPage.SearchWords.Length > 0 || __instance is JournalDialog || __state == WikiFamilies.AllBlocks) ___currentCatgoryCode = null;
        }

        /// <summary>Marks the tab whose pages are listed. The game doesn't when the tab was clicked next to an open page, or when a link starts a search.</summary>
        static void Postfix(GuiDialogHandbook __instance, GuiTab[] ___tabs, GuiComposer ___overviewGui, List<IFlatListItem> ___shownHandbookPages, double ___listHeight, ref string ___currentCatgoryCode, string __state)
        {
            ___currentCatgoryCode = __state;
            bool searching = WikiFamilyPage.SearchWords.Length > 0;
            if (!searching) (__instance as JournalDialog)?.Narrow();
            if (!searching && __instance is GuiDialogSurvivalHandbook && __state == WikiFamilies.AllBlocks)
            {
                ___shownHandbookPages.RemoveAll(page => !WikiFamilies.IsIn((GuiHandbookPage)page, __state));
                if (___overviewGui?.GetFlatList("stacklist") is GuiElementFlatList list)
                {
                    list.CalcTotalHeight();
                    ___overviewGui.GetScrollbar("scrollbar").SetHeights((float)___listHeight, (float)list.insideBounds.fixedHeight);
                }
            }
            int index = HandbookTabsPatch.IndexOf(___tabs, ___currentCatgoryCode);
            if (index >= 0) ___overviewGui?.GetVerticalTab("verticalTabs")?.SetValue(index, false);
            if (searching) foreach (GuiTab tab in ___tabs ?? Array.Empty<GuiTab>()) tab.Active = false;
        }
    }

    [HarmonyPatch(typeof(GuiDialogHandbook), nameof(GuiDialogHandbook.selectTab))]
    static class HandbookSelectPatch
    {
        /// <summary>A click on a tab ends a search, and opens the group that the tab is in.</summary>
        static void Postfix(GuiDialogHandbook __instance, ref string ___currentSearchText)
        {
            if (__instance is not GuiDialogSurvivalHandbook) return;
            ___currentSearchText = null;
            __instance.initOverviewGui();
            __instance.FilterItems();
        }
    }

    [HarmonyPatch(typeof(GuiDialogHandbook), nameof(GuiDialogHandbook.OpenDetailPageFor))]
    static class HandbookOpenPatch
    {
        /// <summary>The item that places a creature leads to the page of the creature.</summary>
        static void Prefix(GuiDialogHandbook __instance, ICoreClientAPI ___capi, ref string pageCode)
        {
            if (__instance is GuiDialogSurvivalHandbook) pageCode = ResearchSystem.Of(___capi)?.Client?.Topics.CreaturePageFor(pageCode) ?? pageCode;
        }
    }

    [HarmonyPatch(typeof(GuiHandbookMealRecipePage), nameof(GuiHandbookMealRecipePage.CategoryCode), MethodType.Getter)]
    static class HandbookMealPatch
    {
        static void Postfix(ref string __result) => __result = WikiFamilies.CategoryPrefix + "food";
    }

    [HarmonyPatch(typeof(GuiDialogSurvivalHandbook), "genTabs")]
    public static class HandbookTabsPatch
    {
        /// <summary>Where the handbook opens the first time.</summary>
        public const string First = "guide";
        /// <summary>Stands before the names of what is inside a group.</summary>
        public const string Inside = "•  ";

        static void Postfix(ref GuiTab[] __result, ref int curTab, List<string> ___categoryCodes, string ___currentCatgoryCode)
        {
            __result = Tabs(___categoryCodes, ___currentCatgoryCode ?? First);
            curTab = Math.Max(IndexOf(__result, ___currentCatgoryCode), IndexOf(__result, First));
        }

        /// <summary>The tab that lists this category. Not the heading of a group, which only leads to one.</summary>
        public static int IndexOf(GuiTab[] tabs, string category) => Array.FindIndex(tabs ?? Array.Empty<GuiTab>(), tab => tab is HandbookTab and not GroupTab && ((HandbookTab)tab).CategoryCode == category);

        /// <param name="codes">The categories of the game and of other mods.</param>
        /// <param name="open">The category that is listed. Only its group shows what is inside. None if null.</param>
        /// <param name="has">Whether there is anything in a category. The others are left out.</param>
        public static GuiTab[] Tabs(IEnumerable<string> codes, string open, System.Func<string, bool> has = null)
        {
            var others = codes.Where(code => code != "stack" && !WikiFamilies.Groups.Any(group => group.Categories.Contains(code))).ToList();
            string openGroup = open == null ? null : WikiFamilies.GroupOf(open);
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

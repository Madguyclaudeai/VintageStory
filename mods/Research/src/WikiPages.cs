using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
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
        /// <summary>In the order of the tabs.</summary>
        public static readonly string[] Categories = { "tools", "combat", "clothing", "food", "plants", "animals", "ground", "materials", "storage", "machines", "building", "furniture", "ruins" };
        public const string CategoryPrefix = "wiki-";

        /// <summary>Variant groups that only say what a thing is made of, or how it stands in the world.</summary>
        static readonly HashSet<string> SameThing = new()
        {
            "metal", "wood", "rock", "stone", "material", "color", "colour", "glass", "cover", "side", "rot", "rotation", "orientation", "horizontalorientation", "verticalorientation", "position",
            "knobOrientation", "attachment", "updown", "vertical", "facing", "xz", "grade", "height", "flow", "grasscoverage", "rockwithdeposit", "variant", "variants", "stage", "size", "tier", "part", "amount", "pattern", "layout"
        };

        /// <summary>The creative inventory's tabs, the most telling first.</summary>
        static readonly (string Tab, string Category)[] Tabs =
        {
            ("clothing", "clothing"), ("tools", "tools"), ("creatures", "animals"), ("mechanics", "machines"), ("clutter", "ruins"), ("flora", "plants"),
            ("construction", "building"), ("terrain", "ground"), ("aquatic", "ground"), ("decorative", "furniture")
        };

        public static readonly HashSet<EnumTool> Weapons = new() { EnumTool.Sword, EnumTool.Spear, EnumTool.Bow, EnumTool.Shield, EnumTool.Sling, EnumTool.Club, EnumTool.Mace, EnumTool.Halberd, EnumTool.Polearm, EnumTool.Warhammer, EnumTool.Javelin };

        readonly ICoreAPI api;
        readonly List<(AssetLocation[] Things, WikiPageRule Rule)> rules = new();
        readonly List<(AssetLocation Thing, string Category)> sorted = new();
        readonly Dictionary<string, WikiFamily> byPage = new();
        public List<WikiFamily> All { get; private set; } = new();

        public WikiFamilies(ICoreAPI api)
        {
            this.api = api;
            foreach (WikiPagesFile file in api.Assets.GetMany<WikiPagesFile>(api.Logger, "config/wiki/pages.json").Values)
            {
                rules.AddRange(file.Pages.Select(rule => (WikiTopic.Patterns(rule.Things), rule)));
                sorted.AddRange(file.Categories.SelectMany(category => WikiTopic.Patterns(category.Value).Select(thing => (thing, category.Key))));
            }
        }

        public WikiFamily Of(string pageCode) => byPage.GetValueOrDefault(pageCode);

        public void Sort(IEnumerable<ItemStack> stacks)
        {
            byPage.Clear();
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
            All = families.Values.GroupBy(family => family.Versions[0].Class + family.Versions[0].Collectible.Code.Domain + family.Versions[0].Collectible.FirstCodePart() + family.Title).Select(same =>
            {
                WikiFamily family = same.First();
                foreach (WikiFamily other in same.Skip(1)) family.Versions.AddRange(other.Versions);
                return family;
            }).OrderBy(family => family.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            foreach (WikiFamily family in All)
            {
                family.Versions = family.Versions.OrderBy(stack => stack.Collectible.GetToolTier(new DummySlot(stack))).ThenBy(stack => stack.GetName(), StringComparer.CurrentCultureIgnoreCase).ToList();
                foreach (ItemStack stack in family.Versions) byPage[GuiHandbookItemStackPage.PageCodeForStack(stack)] = family;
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

        string CategoryOf(ItemStack stack)
        {
            CollectibleObject thing = stack.Collectible;
            string category = sorted.Find(one => WildcardUtil.Match(one.Thing, thing.Code)).Category;
            if (category != null && Categories.Contains(category)) return category;
            if (thing.GetTool(new DummySlot(stack)) is EnumTool tool) return Weapons.Contains(tool) ? "combat" : "tools";
            if (thing.NutritionProps != null) return "food";
            foreach (var (tab, its) in Tabs) if (thing.CreativeInventoryTabs?.Contains(tab) == true) return its;
            return stack.Class == EnumItemClass.Item ? "materials" : "building";
        }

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

        /// <summary>What stands in the search box.</summary>
        public static string[] SearchWords = Array.Empty<string>();

        public override string PageCode => pageCode;
        public override string CategoryCode => WikiFamilies.CategoryPrefix + Family.Category;
        public override bool IsDuplicate => false;

        WikiFamilyPage(ICoreClientAPI capi, WikiFamily family, Dictionary<string, GuiHandbookItemStackPage> pages) : base(capi, family.Versions[0])
        {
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
            if (Texture == null)
            {
                // This writes the name of the version, and sets up what drawing the picture needs
                Recompose(capi);
                Texture.Dispose();
                Texture = new TextTextureUtil(capi).GenTextTexture(Family.Title, CairoFont.WhiteSmallText());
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
            var merged = families.All.Select(family => (GuiHandbookPage)new WikiFamilyPage(capi, family, things)).ToList();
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
            __result = WikiFamilyPage.Merge(___capi, __result, client.Families, client.Topics.HasCreature);
        }
    }

    [HarmonyPatch(typeof(GuiDialogHandbook), nameof(GuiDialogHandbook.FilterItems))]
    static class HandbookSearchPatch
    {
        static void Prefix(string ___currentSearchText)
        {
            string text = (___currentSearchText ?? "").ToSearchFriendly().ToLowerInvariant();
            WikiFamilyPage.SearchWords = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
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
        static void Postfix(ref GuiTab[] __result, ref int curTab, List<string> ___categoryCodes, string ___currentCatgoryCode)
        {
            __result = Tabs(___categoryCodes);
            curTab = Math.Max(1, Array.FindIndex(__result, tab => ((HandbookTab)tab).CategoryCode == ___currentCatgoryCode));
            if (___currentCatgoryCode == "tutorial") curTab = 0;
        }

        /// <param name="codes">The categories of the game and of other mods.</param>
        public static GuiTab[] Tabs(IEnumerable<string> codes)
        {
            var own = new[] { "tutorial", null, "wikitopic", "wikicreature" }.Concat(WikiFamilies.Categories.Select(category => WikiFamilies.CategoryPrefix + category)).Append(WikiTopicPage.StoryTab).ToList();
            return own.Concat(codes.Where(code => code != "stack" && !own.Contains(code))).Select((code, i) => (GuiTab)new HandbookTab
            {
                DataInt = i, CategoryCode = code, PaddingTop = i == 1 ? 10 : 0, Name = Lang.Get("handbook-category-" + (code ?? (i == 0 ? "tutorials" : "everything")))
            }).ToArray();
        }
    }
}

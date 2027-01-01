using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Research
{
    /// <summary>The ways to tell where a thing belongs, the one that counts most first.</summary>
    public enum SortBy { Tag, List, Name, Type, Tab, Material, Nothing }

    /// <summary>What one way says about a thing.</summary>
    /// <param name="Basis">What it goes by, such as the tag or the code that fits.</param>
    /// <param name="Category">Where the thing would be listed, or null if this way can't tell.</param>
    public record SortAnswer(SortBy By, string Basis, string Category);

    /// <summary>
    /// Finds the category of a thing: by a tag of its own, by the lists in config/wiki/pages.json, by a name like one of the game's things,
    /// by its type, then by the creative inventory's tabs and by its material. The answers of all of them are kept, so that a wrong guess can be traced.
    /// </summary>
    public class WikiSorting
    {
        /// <summary>The creative inventory's tabs, the most telling first.</summary>
        static readonly (string Tab, string Category)[] Tabs =
        {
            ("clothing", "clothing"), ("tools", "tools"), ("creatures", "animals"), ("mechanics", "mechanics"), ("clutter", "ruins"), ("flora", "plants"),
            ("construction", "building"), ("terrain", "ground"), ("aquatic", "ground"), ("decorative", "furniture")
        };

        /// <summary>The tags that name a tab, and what to list a thing under when nothing says more. The last two are the tabs of 0.9.5 to 0.9.7, which were split up.</summary>
        public static readonly Dictionary<string, (string Default, string[] Groups)> TabTags = new()
        {
            ["flora"] = ("plants", new[] { "flora" }), ["fauna"] = ("animals", new[] { "fauna" }), ["geology"] = ("ground", new[] { "geology" }), ["food"] = ("ingredients", new[] { "food" }),
            ["gear"] = ("tools", new[] { "gear" }), ["construction"] = ("building", new[] { "construction" }), ["materials"] = ("materials", new[] { "materials" }),
            ["engineering"] = ("building", new[] { "gear", "construction" }), ["processing"] = ("materials", new[] { "materials", "construction" })
        };

        public ItemStack Stack { get; private set; }
        /// <summary>All tags of the thing, not only those for the wiki.</summary>
        public string[] Tags { get; private set; }
        /// <summary>One for each way but the last.</summary>
        public List<SortAnswer> Answers { get; } = new();
        /// <summary>The way that decided.</summary>
        public SortBy By { get; private set; }
        public string Category { get; private set; }
        /// <summary>Where the thing would be if there were neither a tag nor a list for it.</summary>
        public string Guess { get; private set; }

        public SortAnswer this[SortBy by] => Answers.Find(answer => answer.By == by);

        public static WikiSorting Of(ICoreAPI api, ItemStack stack, List<(AssetLocation Thing, string Category)> lists)
        {
            CollectibleObject thing = stack.Collectible;
            var result = new WikiSorting { Stack = stack, Tags = api.CollectibleTagRegistry.SlowEnumerateTagNames(thing.GetTags(stack)).ToArray() };
            SortAnswer Add(SortBy by, string basis, string category)
            {
                var answer = new SortAnswer(by, basis, category);
                result.Answers.Add(answer);
                return answer;
            }

            var (listed, its) = lists.Find(one => WildcardUtil.Match(one.Thing, thing.Code));
            if (!WikiFamilies.Categories.Contains(its)) its = null;
            // Many mods name their things the way the game does, such as ingot-something
            var (alike, theirs) = thing.Code.Domain == "game" ? default : lists.Find(one => one.Category != "ruins" && one.Thing.Domain == "game" && WildcardUtil.Match(one.Thing.Path, thing.Code.Path));
            if (!WikiFamilies.Categories.Contains(theirs)) theirs = null;
            var (type, kind) = ByType(stack);
            string[] tabs = (thing.CreativeInventoryTabs ?? Array.Empty<string>()).Concat((thing.CreativeInventoryStacks ?? Array.Empty<CreativeTabAndStackList>()).SelectMany(list => list.Tabs)).Distinct().ToArray();
            var (tab, tabCategory) = ByTab(tabs);
            string material = stack.Block == null ? null : ByMaterial(stack.Block.BlockMaterial);

            // The terrain and aquatic tabs hold more than their names say, and soil with grass on it is also under flora
            bool materialFirst = material != null && (tab is null or "terrain" or "aquatic" || material == "ground" && tabs.Contains("terrain"));
            // Rock is under construction as well. That says enough about it
            if (materialFirst && material != "ground" && tabs.Contains("terrain") && tabs.Contains("construction")) materialFirst = false;
            (SortBy By, string Category) guess = theirs != null ? (SortBy.Name, theirs) : kind != null ? (SortBy.Type, kind) : materialFirst ? (SortBy.Material, material) : tab != null ? (SortBy.Tab, tabCategory) :
                (SortBy.Nothing, stack.Class == EnumItemClass.Item ? "materials" : "building");
            result.Guess = guess.Category;
            var decided = its != null ? (SortBy.List, its) : guess;

            var own = result.Tags.Where(one => one.StartsWith(WikiFamilies.CategoryPrefix)).Select(one => one.Substring(WikiFamilies.CategoryPrefix.Length)).ToList();
            string exact = own.Find(one => WikiFamilies.Categories.Contains(one) && !TabTags.ContainsKey(one)), group = own.Find(TabTags.ContainsKey);
            // A tag can also name just the tab, and leave it to the rest to say where in there
            if (exact == null && group != null) exact = TabTags[group].Groups.Contains(WikiFamilies.GroupOf(WikiFamilies.CategoryPrefix + decided.Item2)) ? decided.Item2 : TabTags[group].Default;

            Add(SortBy.Tag, string.Join(", ", own.Select(one => WikiFamilies.CategoryPrefix + one)), exact);
            Add(SortBy.List, listed?.ToString(), its);
            Add(SortBy.Name, alike?.ToString(), theirs);
            Add(SortBy.Type, type, kind);
            Add(SortBy.Tab, string.Join(", ", tabs), tabCategory);
            Add(SortBy.Material, stack.Block?.BlockMaterial.ToString(), material);
            (result.By, result.Category) = exact != null ? (SortBy.Tag, exact) : decided;
            return result;
        }

        /// <summary>What a thing is or does, as the game's code sees it. Other mods use the same types.</summary>
        static (string Basis, string Category) ByType(ItemStack stack)
        {
            CollectibleObject thing = stack.Collectible;
            if (thing.GetTool(new DummySlot(stack)) is EnumTool tool) return ("tool: " + tool, WikiFamilies.Weapons.Contains(tool) ? "combat" : "tools");
            string name = thing.GetType().Name;
            if (ByClass(thing) is string kind) return (name, kind);
            bool liquid = thing.Attributes?["waterTightContainerProps"].Exists == true;
            if (liquid && stack.Class == EnumItemClass.Item)
                return thing.Attributes["waterTightContainerProps"]["nutritionPropsPerLitre"].Exists ? ("drink", "drink") : ("liquid", "liquids");
            var food = thing.NutritionProps;
            if (food?.FoodCategory is EnumFoodCategory.Fruit or EnumFoodCategory.Vegetable) return ("food: " + food.FoodCategory, stack.Class == EnumItemClass.Block ? "farming" : "ingredients");
            // What still has to be cooked, or is only eaten as part of a meal
            bool cooks = thing.CombustibleProps is { SmeltedStack: not null, SmeltingType: EnumSmeltType.Cook or EnumSmeltType.Bake } && (food != null || thing.CombustibleProps.SmeltedStack.ResolvedItemstack?.Collectible.NutritionProps != null);
            if (cooks || food == null && thing.Attributes?["nutritionPropsWhenInMeal"].Exists == true) return ("food to cook", "ingredients");
            if (food != null) return ("food: " + food.FoodCategory, "meals");
            if (thing.Attributes?["protectionModifiers"].Exists == true) return ("armor", "combat");
            if (thing.Attributes?["backpack"].Exists == true) return ("bag", "clothing");
            return (name, null);
        }

        static string ByClass(CollectibleObject thing) => thing switch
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

        static (string Tab, string Category) ByTab(string[] tabs) =>
            tabs.Contains("terrain") && tabs.Contains("construction") && !tabs.Contains("flora") ? ("terrain", "ground") : Tabs.FirstOrDefault(one => tabs.Contains(one.Tab));

        /// <summary>What a block's material tells, or null. A block whose file names none counts as stone, so stone tells nothing.</summary>
        static string ByMaterial(EnumBlockMaterial material) => material switch
        {
            EnumBlockMaterial.Plant or EnumBlockMaterial.Leaves => "plants",
            EnumBlockMaterial.Ore => "ores",
            EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Snow or EnumBlockMaterial.Ice or EnumBlockMaterial.Water or EnumBlockMaterial.Lava => "ground",
            _ => null
        };

        // ---- For testing ----

        /// <summary>Whether this player sees how things were sorted. Most have no use for it; who has the developer tool installed does.</summary>
        public static bool IsShown(ICoreClientAPI capi) => ResearchSystem.Of(capi)?.Config.ShowSorting?.ToLowerInvariant() switch
        {
            "on" => true,
            "off" => false,
            _ => capi.ModLoader.IsModEnabled("debugexport")
        };

        static string NameOf(SortBy by) => Lang.Get("research:sorting-" + by.ToString().ToLowerInvariant());

        /// <summary>A category with the tab it is in.</summary>
        static string Place(string category)
        {
            if (category == null) return Lang.Get("research:sorting-none");
            string code = WikiFamilies.CategoryPrefix + category;
            return Lang.Get("research:group-" + WikiFamilies.GroupOf(code)) + ", " + (Lang.GetIfExists("research:category-" + code) ?? Lang.Get("handbook-category-" + code));
        }

        /// <summary>The lines for the bottom of a page: where the thing is, what decided that, and what each of the ways says.</summary>
        /// <param name="wholes">The names of the pages it is a part of, or null.</param>
        /// <param name="seen">For a journal, which doesn't name what the player hasn't found.</param>
        public string Describe(WikiFamily family, string wholes, Uncovered seen = null)
        {
            static string Safe(string text) => text.Replace("<", "&lt;").Replace(">", "&gt;");
            var lines = new List<string> { Lang.Get("research:sorting-place", Place(Category)) };
            if (wholes != null) lines.Add(Lang.Get("research:sorting-part", wholes));
            lines.Add(Lang.Get("research:sorting-by", NameOf(By)));
            lines.Add(Lang.Get("research:sorting-tags", Tags.Length == 0 ? Lang.Get("research:sorting-notags") : Safe(string.Join(", ", Tags))));
            if (family.Versions.Count > 1 && seen?.Found(Stack) != false) lines.Add(Lang.Get("research:sorting-version", Safe(Stack.GetName())));
            lines.Add("");
            lines.Add(Lang.Get("research:sorting-each"));
            foreach (SortAnswer answer in Answers)
            {
                string line = NameOf(answer.By) + (string.IsNullOrEmpty(answer.Basis) ? "" : " (" + Safe(answer.Basis) + ")") + ": " + Place(answer.Category);
                lines.Add("• " + (answer.By == By ? "<font color=\"#9edb8f\">" + line + "</font>" : line));
            }
            return string.Join("\n", lines);
        }

        /// <summary>Writes how every page was sorted into a table that a spreadsheet can open.</summary>
        /// <returns>How many pages it has.</returns>
        public static int Write(string path, WikiFamilies families)
        {
            static string Cell(string text) => "\"" + (text ?? "").Replace("\"", "\"\"") + "\"";
            var ways = new[] { SortBy.Tag, SortBy.List, SortBy.Name, SortBy.Type, SortBy.Tab, SortBy.Material };
            var rows = new List<string> { string.Join(",", new[] { "Mod", "Name", "Code", "Kind", "Listed under", "Part of another page", "Decided by", "All tags" }.Concat(ways.SelectMany(way => new[] { NameOf(way), NameOf(way) + ": goes by" })).Select(Cell)) };
            foreach (WikiFamily family in families.All.OrderBy(family => family.SortedBy.Collectible.Code.Domain))
            {
                WikiSorting sorting = families.SortingOf(family);
                AssetLocation code = family.SortedBy.Collectible.Code;
                rows.Add(string.Join(",", new[] { code.Domain, family.Title, code.Path, family.SortedBy.Class.ToString(), Place(sorting.Category), families.Wholes.IsPart(family) ? "yes" : "", NameOf(sorting.By), string.Join(", ", sorting.Tags) }
                    .Concat(ways.SelectMany(way => new[] { sorting[way].Category == null ? "" : Place(sorting[way].Category), sorting[way].Basis })).Select(Cell)));
            }
            // With the mark at the start, Excel reads letters like é right
            File.WriteAllLines(path, rows, new UTF8Encoding(true));
            return rows.Count - 1;
        }
    }
}

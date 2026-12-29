using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Tables made from what is loaded, so that they are right with other mods as well.</summary>
    public static partial class WikiTables
    {
        public static readonly List<(string Code, System.Func<ICoreClientAPI, WikiTopics, string> Make)> All = new()
        {
            ("alloys", (capi, _) => Alloys(capi)), ("barrel", (capi, _) => Barrel(capi)), ("crops", (capi, _) => Crops(capi)), ("fuels", (capi, _) => Fuels(capi)),
            ("metals", (capi, _) => Metals(capi)), ("tools", (capi, _) => Tools(capi)),
            ("classes", (capi, _) => Classes(capi)), ("controls", (capi, _) => Controls(capi)), ("creatures", Creatures), ("fish", Fish), ("food", (capi, _) => Food(capi)), ("light", (capi, _) => Light(capi)),
            ("ores", Ores), ("plants", Plants), ("settings", (capi, _) => Settings(capi)), ("trees", Trees), ("weapons", (capi, _) => Weapons(capi))
        };

        /// <summary>A table stands with the pages on the same subject.</summary>
        public static string TabOf(string code) => code switch
        {
            "crops" or "plants" or "trees" => "wikitopic-flora",
            "creatures" or "fish" => "wikitopic-fauna",
            "tools" or "weapons" => "wikitopic-gear",
            "light" => "wikitopic-construction",
            "ores" => "wikitopic-geology",
            "alloys" or "barrel" or "fuels" or "metals" => "wikitopic-materials",
            "food" => "wikitopic-food",
            _ => "wikitopic"
        };

        static string Text(string key, params object[] args) => Lang.Get("research:table-" + key, args);

        static string Number(double value) => Math.Round(value, value < 0.1 ? 2 : value < 10 ? 1 : 0).ToString(GlobalConstants.DefaultCultureInfo);

        /// <summary>Each thing in the handbook once.</summary>
        static IEnumerable<ItemStack> Things(ICoreClientAPI capi) =>
            (ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks") ?? Array.Empty<ItemStack>()).DistinctBy(stack => stack.Collectible).Where(stack => only?.Invoke(stack) != false);

        /// <summary>While a table is made for a journal: what may be in it.</summary>
        static System.Func<ItemStack, bool> only;

        /// <summary>What a player has to find for a table to be in their journal. Those that aren't here are there from the start.</summary>
        static readonly Dictionary<string, AssetLocation[]> Openers = new Dictionary<string, string[]>
        {
            ["alloys"] = new[] { "game:ingot-*", "game:nugget-*" }, ["metals"] = new[] { "game:ingot-*" }, ["barrel"] = new[] { "game:barrel" }, ["crops"] = new[] { "game:crop-*", "game:seeds-*" },
            ["light"] = new[] { "game:torch-*", "game:oillamp-*", "game:lantern-*", "game:candle" }, ["ores"] = new[] { "game:ore-*", "game:nugget-*", "game:looseores-*" },
            ["plants"] = new[] { "game:flower-*", "game:crop-*", "game:mushroom-*", "game:fruitingbush-*", "game:tallplant-*" }, ["trees"] = new[] { "game:log-*", "game:sapling-*", "game:treeseed-*", "game:leaves*" }
        }.ToDictionary(entry => entry.Key, entry => WikiTopic.Patterns(entry.Value));

        public static bool OpensWhen(string code, Uncovered seen) => code switch
        {
            "fuels" => seen.DidAny(Uncovered.Burned),
            "tools" => seen.FoundAny(thing => thing.Tool != null),
            "weapons" => seen.FoundAny(thing => thing.Tool is EnumTool tool && (WikiFamilies.Weapons.Contains(tool) || tool == EnumTool.Knife)),
            "food" => seen.FoundAny(thing => thing.NutritionProps != null),
            "creatures" or "fish" => seen.Book.Facts.Values.Any(fact => Subjects.CreatureOf(fact.Subject) != null),
            _ => !Openers.TryGetValue(code, out var things) || seen.FoundAny(things)
        };

        /// <summary>A table with only the lines the player has uncovered.</summary>
        public static string Partly(string code, Uncovered seen, System.Func<string> make, WikiTopics topics)
        {
            string whole = make();
            only = code == "fuels" ? stack => seen.Found(stack) && seen.Did(Uncovered.Burned, stack) : seen.Found;
            try
            {
                string part = seen.Rows(make(), topics);
                int all = Lines(whole), here = Lines(part);
                // What is only counted by names isn't told apart by its links
                return part.Contains("#9a9184") || here >= all ? part : part + "\n\n" + Uncovered.Grey(Lang.Get("research:part-rows", all - here));
            }
            finally { only = null; }
        }

        static int Lines(string text) => text.Split('\n').Count(line => line.StartsWith("- "));

        /// <summary>Names of things with the same numbers: a few in full with a link, the rest counted.</summary>
        /// <param name="spelled">Up to how many things of one kind are named one by one.</param>
        static string Names(ICoreClientAPI capi, IEnumerable<ItemStack> stacks, int most = 6, int spelled = 1)
        {
            // One of each kind: all the wooden stairs need only one mention
            var kinds = stacks.GroupBy(stack => stack.Class + stack.Collectible.Code.Domain + stack.Collectible.FirstCodePart()).ToList();
            var names = kinds.Take(most).Select(kind =>
            {
                var different = kind.Select(stack => stack.GetName()).Distinct().ToList();
                if (different.Count > 1 && different.Count <= spelled) return string.Join(", ", kind.DistinctBy(stack => stack.GetName()).Select(stack => WikiTopics.Link(capi, stack)));
                return WikiTopics.Link(capi, kind.First(), different.Count > 1 ? WikiNames.Describe(different) : different[0]);
            });
            string list = string.Join(", ", names);
            return kinds.Count > most ? Text("more", list, kinds.Count - most) : list;
        }

        static string Fuels(ICoreClientAPI capi)
        {
            var fuels = Things(capi).Select(stack => (stack, props: stack.Collectible.GetCombustibleProperties(capi.World, stack, null))).Where(fuel => fuel.props?.BurnTemperature > 0 && fuel.props.BurnDuration > 0);
            return Text("fuels-intro") + "\n\n" + string.Join("\n", fuels.GroupBy(fuel => (fuel.props.BurnTemperature, fuel.props.BurnDuration)).OrderByDescending(group => group.Key.BurnTemperature).ThenByDescending(group => group.Key.BurnDuration)
                .Select(group => "- " + Text("fuels-line", group.Key.BurnTemperature, Number(group.Key.BurnDuration), Names(capi, group.Select(fuel => fuel.stack)))));
        }

        static string Metals(ICoreClientAPI capi)
        {
            var metals = Things(capi).Where(stack => stack.Item != null && stack.Collectible.FirstCodePart() == "ingot")
                .Select(stack => (stack, melts: stack.Collectible.GetCombustibleProperties(capi.World, stack, null)?.MeltingPoint ?? 0)).Where(metal => metal.melts > 0);
            return Text("metals-intro") + "\n\n" + string.Join("\n", metals.OrderBy(metal => metal.melts).Select(metal =>
            {
                double works = metal.stack.ItemAttributes?["workableTemperature"].AsDouble(metal.melts / 2.0) ?? metal.melts / 2.0;
                return "- " + Text(works > 0 ? "metals-line" : "metals-cold", WikiTopics.Link(capi, metal.stack), metal.melts, Number(works));
            }));
        }

        static string Alloys(ICoreClientAPI capi) => Text("alloys-intro") + "\n\n" + string.Join("\n", capi.GetMetalAlloys().Where(alloy => alloy.Enabled && alloy.Output?.ResolvedItemstack != null)
            .OrderBy(alloy => alloy.Output.ResolvedItemstack.GetName(), StringComparer.CurrentCulture).Select(alloy =>
                "- **" + WikiTopics.Link(capi, alloy.Output.ResolvedItemstack) + ":** " + string.Join(", ", alloy.Ingredients.Where(part => part.ResolvedItemstack != null)
                    .Select(part => Text("alloys-part", Number(part.MinRatio * 100), Number(part.MaxRatio * 100), WikiTopics.Link(capi, part.ResolvedItemstack))))));

        /// <summary>In good conditions, with the length of a month in this world.</summary>
        internal static string DaysToGrow(ICoreClientAPI capi, BlockCropProperties props)
        {
            int daysPerMonth = Math.Max(1, capi.World.Calendar?.DaysPerMonth ?? 9);
            return Number(props.TotalGrowthDays > 0 ? props.TotalGrowthDays / 12.0 * daysPerMonth : props.TotalGrowthMonths * daysPerMonth);
        }

        static string Crops(ICoreClientAPI capi)
        {
            var crops = capi.World.Blocks.Where(block => block?.Code != null && block.CropProps != null).GroupBy(block => block.Code.Domain + ":" + block.CodeWithoutParts(1)).Select(stages => stages.First());
            return Text("crops-intro") + "\n\n" + string.Join("\n", crops.Select(crop => (crop, name: new ItemStack(crop).GetName())).OrderBy(one => one.name, StringComparer.CurrentCulture).Select(one =>
            {
                BlockCropProperties props = one.crop.CropProps;
                return "- **" + WikiTopics.Link(capi, new ItemStack(one.crop), one.name) + ":** " + Text("crops-line", props.RequiredNutrient, Number(props.NutrientConsumption), DaysToGrow(capi, props), Number(props.ColdDamageBelow), Number(props.HeatDamageAbove));
            }));
        }

        static string Tools(ICoreClientAPI capi)
        {
            var tools = Things(capi).Where(stack => stack.Collectible.Tool != null && stack.Collectible.Durability > 1);
            return Text("tools-intro") + string.Concat(tools.GroupBy(stack => stack.Collectible.Tool.Value).OrderBy(group => group.Key.ToString(), StringComparer.Ordinal).Select(group =>
                "\n\n# " + (Lang.GetIfExists("research:tool-" + group.Key.ToString().ToLowerInvariant()) ?? group.Key.ToString()) + "\n" + string.Join("\n", MaterialOrder.Sort(group)
                    .GroupBy(stack => (stack.Collectible.ToolTier, stack.Collectible.GetMaxDurability(stack), Speed: stack.Collectible.MiningSpeed?.Count > 0 ? stack.Collectible.MiningSpeed.Values.Max() : 0))
                    .OrderBy(same => same.Key.ToolTier)
                    .Select(same => "- " + string.Join(", ", same.DistinctBy(stack => stack.GetName()).Take(6).Select(stack => WikiTopics.Link(capi, stack))) + ": "
                        + (same.Key.ToolTier > 0 ? Text("tools-tier", same.Key.ToolTier) + ", " : "") + Text("tools-durability", same.Key.Item2) + (same.Key.Speed > 0 ? ", " + Text("tools-speed", Number(same.Key.Speed)) : "")))));
        }

        static string Barrel(ICoreClientAPI capi)
        {
            var recipes = capi.GetBarrelRecipes().Where(recipe => recipe.Enabled && recipe.Output?.ResolvedItemStack != null && recipe.Ingredients != null);
            // The game has a recipe for each colour, wood and grain
            var kinds = recipes.GroupBy(recipe => (recipe.Output.ResolvedItemStack.Collectible.FirstCodePart(), recipe.SealHours, string.Join("+", recipe.Ingredients.Select(part => part.ResolvedItemStack?.Collectible.FirstCodePart() ?? part.Code?.Path))));
            return Text("barrel-intro") + "\n\n" + string.Join("\n", kinds.Select(kind =>
            {
                BarrelRecipe one = kind.First();
                string from = string.Join(" + ", Enumerable.Range(0, one.Ingredients.Length).Select(i =>
                {
                    BarrelRecipeIngredient part = one.Ingredients[i];
                    var stacks = kind.Select(recipe => recipe.Ingredients.ElementAtOrDefault(i)?.ResolvedItemStack).Where(stack => stack != null).ToList();
                    string name = stacks.Count == 0 ? part.Code?.ToShortString() ?? "?" : WikiTopics.Link(capi, stacks[0], WikiNames.Describe(stacks.Select(stack => stack.GetName()).ToList()));
                    return Amount(part.Litres, part.Quantity) + name;
                }));
                var made = kind.Select(recipe => recipe.Output.ResolvedItemStack).ToList();
                string to = Amount(one.Output.Litres, made[0].StackSize) + WikiTopics.Link(capi, made[0], WikiNames.Describe(made.Select(stack => stack.GetName()).ToList()));
                return (Name: made[0].GetName(), Line: "- **" + to + ":** " + from + ", " + (one.SealHours > 0 ? Text("barrel-sealed", Number(one.SealHours)) : Text("barrel-now")));
            }).OrderBy(line => line.Name, StringComparer.CurrentCulture).Select(line => line.Line).Distinct());
        }

        static string Amount(float litres, int quantity) => litres > 0 ? Text("litres", Number(litres)) + " " : quantity > 1 ? quantity + " × " : "";
    }
}

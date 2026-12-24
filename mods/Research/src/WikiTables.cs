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
    public static class WikiTables
    {
        public static readonly List<(string Code, System.Func<ICoreClientAPI, string> Make)> All = new()
        {
            ("alloys", Alloys), ("barrel", Barrel), ("crops", Crops), ("fuels", Fuels), ("metals", Metals), ("tools", Tools)
        };

        static string Text(string key, params object[] args) => Lang.Get("research:table-" + key, args);

        static string Number(double value) => Math.Round(value, value < 0.1 ? 2 : value < 10 ? 1 : 0).ToString(GlobalConstants.DefaultCultureInfo);

        /// <summary>Each thing in the handbook once.</summary>
        static IEnumerable<ItemStack> Things(ICoreClientAPI capi) =>
            (ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks") ?? Array.Empty<ItemStack>()).DistinctBy(stack => stack.Collectible);

        /// <summary>Names of things with the same numbers: a few in full with a link, the rest counted.</summary>
        static string Names(ICoreClientAPI capi, IEnumerable<ItemStack> stacks, int most = 6)
        {
            // One of each kind: all the wooden stairs need only one mention
            var kinds = stacks.GroupBy(stack => stack.Class + stack.Collectible.Code.Domain + stack.Collectible.FirstCodePart()).ToList();
            var names = kinds.Take(most).Select(kind =>
            {
                var different = kind.Select(stack => stack.GetName()).Distinct().ToList();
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

        static string Crops(ICoreClientAPI capi)
        {
            int daysPerMonth = Math.Max(1, capi.World.Calendar?.DaysPerMonth ?? 9);
            var crops = capi.World.Blocks.Where(block => block?.Code != null && block.CropProps != null).GroupBy(block => block.Code.Domain + ":" + block.CodeWithoutParts(1)).Select(stages => stages.First());
            return Text("crops-intro") + "\n\n" + string.Join("\n", crops.Select(crop => (crop, name: new ItemStack(crop).GetName())).OrderBy(one => one.name, StringComparer.CurrentCulture).Select(one =>
            {
                BlockCropProperties props = one.crop.CropProps;
                double days = props.TotalGrowthDays > 0 ? props.TotalGrowthDays / 12.0 * daysPerMonth : props.TotalGrowthMonths * daysPerMonth;
                return "- **" + one.name + ":** " + Text("crops-line", props.RequiredNutrient, Number(props.NutrientConsumption), Number(days), Number(props.ColdDamageBelow), Number(props.HeatDamageAbove));
            }));
        }

        static string Tools(ICoreClientAPI capi)
        {
            var tools = Things(capi).Where(stack => stack.Collectible.Tool != null && stack.Collectible.Durability > 1);
            return Text("tools-intro") + string.Concat(tools.GroupBy(stack => stack.Collectible.Tool.Value).OrderBy(group => group.Key.ToString(), StringComparer.Ordinal).Select(group =>
                "\n\n# " + (Lang.GetIfExists("research:tool-" + group.Key.ToString().ToLowerInvariant()) ?? group.Key.ToString()) + "\n" + string.Join("\n", group
                    .GroupBy(stack => (stack.Collectible.ToolTier, stack.Collectible.GetMaxDurability(stack), Speed: stack.Collectible.MiningSpeed?.Count > 0 ? stack.Collectible.MiningSpeed.Values.Max() : 0))
                    .OrderBy(same => same.Key.ToolTier).ThenBy(same => same.Key.Item2)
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

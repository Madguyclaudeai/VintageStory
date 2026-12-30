using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace CraftingBench
{
    /// <summary>One file in assets/&lt;modid&gt;/config/benchrecipes/. All files are added together. Codes may hold * wildcards.</summary>
    public class BenchRuleFile
    {
        /// <summary>A recipe that uses up any of these needs the bench.</summary>
        public string[] BenchIngredients = [];
        /// <summary>A recipe worked with any of these tools (names from EnumTool) needs the bench.</summary>
        public string[] BenchTools = [];
        /// <summary>Recipes that make these need the bench, whatever they are made from.</summary>
        public string[] BenchOutputs = [];
        /// <summary>Recipes that make these stay in the hand. Wins over ingredients and tools, but not over BenchOutputs.</summary>
        public string[] HandOutputs = [];
        /// <summary>Like HandOutputs, but matches the recipe's own name, which is its file path unless the recipe sets one.</summary>
        public string[] HandRecipes = [];
    }

    /// <summary>Server settings, ModConfig/craftingbench.json.</summary>
    public class BenchConfig
    {
        /// <summary>False lets every recipe be made in the inventory as well. The bench keeps its other uses.</summary>
        public bool RequireBench = true;
        public string[] AlsoAtBench = [];
        public string[] AlsoByHand = [];
    }

    /// <summary>
    /// Draws the line between hand and bench recipes. The server decides once and writes the answer into each recipe's attributes,
    /// which the game sends to clients. Any other mod can read it: recipe.Attributes?["craftingbench"].AsBool()
    /// </summary>
    public class BenchRules
    {
        public const string Mark = "craftingbench";

        readonly IWorldAccessor world;
        readonly AssetLocation[] benchIngredients, benchOutputs, handOutputs, handRecipes;
        readonly HashSet<CollectibleObject> benchTools;

        public static bool NeedsBench(IRecipeBase recipe) => (recipe as RecipeBase)?.Attributes?[Mark].AsBool() == true;

        public BenchRules(ICoreAPI api, BenchConfig config)
        {
            world = api.World;
            var files = api.Assets.GetMany<BenchRuleFile>(api.Logger, "config/benchrecipes/").Values.ToList();
            benchIngredients = Codes(files.SelectMany(file => file.BenchIngredients));
            benchOutputs = Codes(files.SelectMany(file => file.BenchOutputs).Concat(config.AlsoAtBench));
            handOutputs = Codes(files.SelectMany(file => file.HandOutputs).Concat(config.AlsoByHand));
            handRecipes = Codes(files.SelectMany(file => file.HandRecipes));

            var tools = new HashSet<EnumTool>();
            foreach (string name in files.SelectMany(file => file.BenchTools))
            {
                if (Enum.TryParse(name, true, out EnumTool tool)) tools.Add(tool);
                else api.Logger.Warning("[craftingbench] Unknown tool '{0}' in config/benchrecipes", name);
            }
            benchTools = world.Items.Where(item => item?.Code != null && item.Tool is EnumTool tool && tools.Contains(tool)).ToHashSet<CollectibleObject>();
        }

        static AssetLocation[] Codes(IEnumerable<string> codes) => codes.Distinct().Select(code => new AssetLocation(code)).ToArray();

        static bool Matches(AssetLocation[] patterns, AssetLocation code) => code != null && patterns.Any(pattern => WildcardUtil.Match(pattern, code));

        /// <summary>Marks every recipe, and returns how many need the bench.</summary>
        public int MarkAll()
        {
            int count = 0;
            foreach (GridRecipe recipe in world.GridRecipes)
            {
                // A recipe can also decide for itself in its own JSON: attributes: { craftingbench: true }
                bool bench = recipe.Attributes?[Mark].Exists == true ? recipe.Attributes[Mark].AsBool() : Decide(recipe);
                if (!bench) continue;
                count++;
                if (recipe.Attributes?.Token is JObject token) token[Mark] = true;
                else recipe.Attributes = new JsonObject(new JObject { [Mark] = true });
            }
            return count;
        }

        public bool Decide(GridRecipe recipe)
        {
            AssetLocation output = recipe.Output?.ResolvedItemStack?.Collectible.Code ?? recipe.Output?.Code;
            if (Matches(benchOutputs, output)) return true;
            if (Matches(handOutputs, output) || Matches(handRecipes, recipe.Name)) return false;

            return recipe.ResolvedIngredients?.Any(ingredient => ingredient != null
                && (ingredient.ConsumeProperties.Consume ? Matches(benchIngredients, ingredient.Code) : IsBenchTool(ingredient))) == true;
        }

        /// <summary>Items can't be compared the usual way this early in startup, because they don't know the game yet.</summary>
        bool IsBenchTool(CraftingRecipeIngredient ingredient)
        {
            if (ingredient.ResolvedItemStack?.Collectible is CollectibleObject exact) return benchTools.Contains(exact);
            return benchTools.Any(tool => (ingredient.Code == null || WildcardUtil.Match(ingredient.Code, tool.Code, ingredient.AllowedVariants))
                && (ingredient.Tags.IsEmpty || ingredient.Tags.Matches(tool.Tags)));
        }
    }
}

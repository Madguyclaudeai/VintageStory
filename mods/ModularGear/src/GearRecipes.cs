using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;

namespace ModularGear
{
    public enum GearOp
    {
        Assemble,
        Handle,
        Binding,
        String,
        Guard,
        NewHead,
        Sharpen,
        Disassemble,
        MendArmor
    }

    /// <summary>Generates the grid recipes that build, mend and take apart every modular tool.</summary>
    public class GearRecipes
    {
        private const string OpKey = "modulargear";
        public const string HaftTag = "modulargear-haft";
        public const string WhetstoneTag = "modulargear-whetstone";
        /// <summary>Metal bits from a cut-up head. An ingot makes 20, and vanilla heads take one or two.</summary>
        private const int ScrapBits = 10;

        private readonly ICoreServerAPI api;
        private readonly bool classExclusiveRecipes;
        public int Loaded;
        public int Failed;

        public GearRecipes(ICoreServerAPI api)
        {
            this.api = api;
            classExclusiveRecipes = api.World.Config.GetBool("classExclusiveRecipes", true);
        }

        public static string TagOf(string kind) => "modulargear-" + kind;

        /// <summary>Null for recipes that aren't from this mod.</summary>
        public static GearOp? GetOp(IRecipeBase recipe)
        {
            JsonObject op = (recipe?.RecipeOutput as CraftingRecipeIngredient)?.RecipeAttributes?[OpKey];
            return op?.Exists == true && Enum.TryParse(op.AsString(), out GearOp value) ? value : null;
        }

        public void AddFor(Item tool, ToolSetup setup, GearProfile profile)
        {
            string code = tool.Code.ToString();
            JObject self = Exact(code);

            if (setup.HasPart(PartKind.Handle)) Add(GearOp.Handle, code, self, Tagged(PartKind.Handle));
            if (setup.HasPart(PartKind.Binding)) Add(GearOp.Binding, code, self, Tagged(PartKind.Binding));
            if (setup.HasPart(PartKind.String)) Add(GearOp.String, code, self, Tagged(PartKind.String));
            if (setup.HasPart(PartKind.Guard)) Add(GearOp.Guard, code, self, Tagged(PartKind.Guard));
            if (setup.Sharpenable) Add(GearOp.Sharpen, code, self, Tool(WhetstoneTag));

            foreach (var (pattern, newHead) in profile.NewHead)
            {
                if (!WildcardUtil.Match(new AssetLocation(pattern), tool.Code)) continue;
                JObject ingredient = Exact(newHead.Code);
                ingredient["quantity"] = newHead.Quantity;
                Add(GearOp.NewHead, code, self, ingredient);
                break;
            }

            if (setup.HeadItem == null) return;

            Add(GearOp.Disassemble, setup.HeadItem, self);
            if (!profile.Assemble) return;

            // Vanilla's own recipe covers the plain stick
            Add(GearOp.Assemble, code, Exact(setup.HeadItem), new JObject { ["type"] = "item", ["tags"] = new JArray(HaftTag) });
            if (setup.HasPart(PartKind.Binding)) Add(GearOp.Assemble, code, Exact(setup.HeadItem), Tagged(PartKind.Handle), Tagged(PartKind.Binding));
        }

        /// <summary>A worn-out metal head is cut up with a chisel, the way vanilla cuts up ingots and work items.</summary>
        public void AddScrap(string itemCode, string metal)
        {
            string bits = "game:metalbit-" + metal;
            if (api.World.GetItem(new AssetLocation(bits)) == null) return;

            Register(new JObject
            {
                ["ingredientPattern"] = "C,H",
                ["width"] = 1,
                ["height"] = 2,
                ["averageDurability"] = false,
                ["ingredients"] = new JObject { ["C"] = Tool("tool-chisel"), ["H"] = Exact(itemCode) },
                ["output"] = new JObject { ["type"] = "item", ["code"] = bits, ["quantity"] = ScrapBits }
            }, "scrap-" + new AssetLocation(itemCode).Path);
        }

        /// <summary>Beats the dents out of a piece of armour. What it is mended with is left out if the game has no such item.</summary>
        public void AddMending(Item piece, string material)
        {
            if (api.World.GetItem(new AssetLocation(material)) == null) return;
            string code = piece.Code.ToString();
            Add(GearOp.MendArmor, code, Exact(code), Exact(material), Tool("tool-hammer"));
        }

        private static JObject Exact(string code) => new JObject { ["type"] = "item", ["code"] = code };

        private static JObject Tagged(string kind) => new JObject { ["type"] = "item", ["tags"] = new JArray(TagOf(kind)) };

        private static JObject Tool(string tag) => new JObject { ["type"] = "item", ["tags"] = new JArray(tag), ["isTool"] = true };

        private void Add(GearOp op, string output, params JObject[] inputs)
        {
            JObject ingredients = new JObject();
            string pattern = "";
            for (int i = 0; i < inputs.Length; i++)
            {
                string key = ((char)('A' + i)).ToString();
                pattern += key;
                ingredients[key] = inputs[i].DeepClone();
            }

            Register(new JObject
            {
                ["ingredientPattern"] = pattern,
                ["width"] = inputs.Length,
                ["height"] = 1,
                ["shapeless"] = true,
                ["averageDurability"] = false,
                // Mending and taking apart would bury the real recipe in the handbook
                ["showInCreatedBy"] = op == GearOp.Assemble,
                ["ingredients"] = ingredients,
                ["output"] = new JObject
                {
                    ["type"] = "item",
                    ["code"] = output,
                    ["quantity"] = 1,
                    ["recipeAttributes"] = new JObject { [OpKey] = op.ToString(), ["applyquenchablebuffs"] = op == GearOp.Assemble }
                }
            }, op.ToString().ToLowerInvariant() + "-" + new AssetLocation(output).Path);
        }

        private void Register(JObject json, string name)
        {
            GridRecipe recipe = json.ToObject<GridRecipe>("game");
            RecipeLoader.LoadRecipe(api, new AssetLocation("modulargear", name), recipe, classExclusiveRecipes,
                r => api.RegisterCraftingRecipe((GridRecipe)r), ref Loaded, ref Failed);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace SmithingExpansion
{
    /// <summary>One entry of a config/forming/*.json file.</summary>
    public class FormingRecipeDef
    {
        public bool Enabled = true;
        /// <summary>The machine's "machine" attribute, e.g. rollingmill.</summary>
        public string Machine;
        /// <summary>What the machine is set up to make, e.g. plate. The order of first appearance is the order it cycles in.</summary>
        public string Profile;
        /// <summary>Item or block code with one *; what it matches fills {metal} in the output code.</summary>
        public string Input;
        public int InputQuantity = 1;
        public string Output;
        public int OutputQuantity = 1;
        /// <summary>Time for one piece at speed 1.</summary>
        public float Seconds = 6;
        /// <summary>Only works at forging heat, the same limit as on the anvil.</summary>
        public bool Hot;
        public string[] SkipMetals = Array.Empty<string>();
    }

    public class FormingRecipe
    {
        public string Profile;
        public int InputQuantity;
        public ItemStack Output;
        public float Seconds;
        public bool Hot;
    }

    /// <summary>
    /// What the forming machines can do, read from config/forming/ in every mod's domain. Other mods add
    /// recipes by shipping their own file there; the first match wins.
    /// </summary>
    public class FormingRecipes
    {
        private readonly Dictionary<(string machine, string profile, AssetLocation input), FormingRecipe> recipes = new();
        private readonly Dictionary<string, string[]> profiles = new();

        public int Count => recipes.Count;

        public FormingRecipes(ICoreAPI api, ILogger logger)
        {
            foreach (var file in api.Assets.GetMany<JToken>(logger, "config/forming/").OrderBy(f => f.Key.ToString()))
            {
                var defs = file.Value is JArray array ? array.ToObject<FormingRecipeDef[]>() : new[] { file.Value.ToObject<FormingRecipeDef>() };
                foreach (FormingRecipeDef def in defs.Where(d => d.Enabled))
                {
                    if (Add(api.World, def, file.Key.Domain) == 0) logger.Warning("{0}: nothing usable for {1} -> {2}", file.Key, def.Input, def.Output);
                }
            }
            logger.Notification("{0} forming recipes loaded", recipes.Count);
        }

        private int Add(IWorldAccessor world, FormingRecipeDef def, string domain)
        {
            var input = AssetLocation.Create(def.Input, domain);
            int added = 0;
            foreach (CollectibleObject collectible in world.SearchItems(input).Cast<CollectibleObject>().Concat(world.SearchBlocks(input)))
            {
                string metal = WildcardUtil.GetWildcardValue(input, collectible.Code) ?? "";
                if (def.SkipMetals.Contains(metal)) continue;
                var outputCode = AssetLocation.Create(def.Output.Replace("{metal}", metal), domain);
                CollectibleObject output = (CollectibleObject)world.GetItem(outputCode) ?? world.GetBlock(outputCode);
                if (output == null || output.Id == 0) continue; // e.g. a metal that has ingots but no rods

                if (recipes.TryAdd((def.Machine, def.Profile, collectible.Code), new FormingRecipe
                {
                    Profile = def.Profile,
                    InputQuantity = def.InputQuantity,
                    Output = new ItemStack(output, def.OutputQuantity),
                    Seconds = def.Seconds,
                    Hot = def.Hot
                })) added++;
            }
            if (added > 0)
            {
                string[] known = Profiles(def.Machine);
                if (!known.Contains(def.Profile)) profiles[def.Machine] = known.Append(def.Profile).ToArray();
            }
            return added;
        }

        public string[] Profiles(string machine) => machine != null && profiles.TryGetValue(machine, out string[] list) ? list : Array.Empty<string>();

        public FormingRecipe Find(string machine, string profile, ItemStack stack)
        {
            if (stack?.Collectible?.Code == null || machine == null || profile == null) return null;
            return recipes.TryGetValue((machine, profile, stack.Collectible.Code), out FormingRecipe recipe) ? recipe : null;
        }

        /// <summary>True if the machine can use the stack in any of its set-ups.</summary>
        public bool Accepts(string machine, ItemStack stack) => Profiles(machine).Any(p => Find(machine, p, stack) != null);
    }
}

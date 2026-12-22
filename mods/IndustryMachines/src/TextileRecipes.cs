using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace IndustryMachines
{
    public class TextileStackDef
    {
        /// <summary>
        /// Block or item code. One ingredient of a recipe may have a *; what it matches fills any
        /// {placeholder} in the output code.
        /// </summary>
        public string Code;
        public int Quantity = 1;
    }

    /// <summary>One entry of a config/textiles/*.json file.</summary>
    public class TextileRecipeDef
    {
        public bool Enabled = true;
        /// <summary>"spinningwheel" or "loom": the machine block's "machine" attribute.</summary>
        public string Machine;
        /// <summary>The fibre to spin, or the loom's warp.</summary>
        public TextileStackDef Input;
        /// <summary>The loom's weft, if it differs from the warp.</summary>
        public TextileStackDef Weft;
        public TextileStackDef Output;
        /// <summary>Values of the * to leave out.</summary>
        public string[] SkipVariants = Array.Empty<string>();
        /// <summary>Seconds of work for one output.</summary>
        public float Seconds = 4;
    }

    public class TextileRecipe
    {
        public string Machine;
        public AssetLocation Input, Weft;
        public int InputQuantity, WeftQuantity;
        public ItemStack Output;
        public float Seconds;

        public bool TakesInput(ItemStack stack) => stack != null && Input.Equals(stack.Collectible.Code);
        public bool TakesWeft(ItemStack stack) => stack == null ? Weft == null : Weft != null && Weft.Equals(stack.Collectible.Code);
    }

    /// <summary>
    /// Everything the machines can make, read from config/textiles/ in every mod's domain. Other mods
    /// add fibres and cloths by shipping their own file there.
    /// </summary>
    public class TextileRecipes
    {
        private static readonly Regex Placeholder = new Regex(@"\{\w+\}");

        private readonly List<TextileRecipe> all = new List<TextileRecipe>();

        public IReadOnlyList<TextileRecipe> All => all;

        public TextileRecipes(ICoreAPI api, ILogger logger)
        {
            foreach (var file in api.Assets.GetMany<JToken>(logger, "config/textiles/").OrderBy(f => f.Key.ToString()))
            {
                var defs = file.Value is JArray array ? array.ToObject<TextileRecipeDef[]>() : new[] { file.Value.ToObject<TextileRecipeDef>() };
                foreach (TextileRecipeDef def in defs)
                {
                    if (!def.Enabled) continue;
                    if (def.Machine == null || def.Input?.Code == null || def.Output?.Code == null)
                    {
                        logger.Error("{0}: a textile recipe needs a machine, an input and an output", file.Key);
                        continue;
                    }
                    if (Add(api.World, def, file.Key.Domain) == 0)
                    {
                        logger.Warning("{0}: nothing found for {1} -> {2}", file.Key, def.Input.Code, def.Output.Code);
                    }
                }
            }
            logger.Notification("{0} textile recipes loaded", all.Count);
        }

        private int Add(IWorldAccessor world, TextileRecipeDef def, string domain)
        {
            int added = 0;
            bool weftVaries = def.Weft?.Code.Contains('*') == true;
            AssetLocation varying = AssetLocation.Create(weftVaries ? def.Weft.Code : def.Input.Code, domain);

            var matches = world.SearchItems(varying).Cast<CollectibleObject>().Concat(world.SearchBlocks(varying));
            foreach (CollectibleObject match in matches)
            {
                string wildcard = WildcardUtil.GetWildcardValue(varying, match.Code) ?? "";
                if (def.SkipVariants.Contains(wildcard)) continue;

                AssetLocation input = weftVaries ? AssetLocation.Create(def.Input.Code, domain) : match.Code;
                AssetLocation weft = weftVaries ? match.Code : def.Weft == null ? null : AssetLocation.Create(def.Weft.Code, domain);
                CollectibleObject output = Find(world, AssetLocation.Create(Placeholder.Replace(def.Output.Code, wildcard), domain));
                if (output == null || Find(world, input) == null || (weft != null && Find(world, weft) == null)) continue;

                all.Add(new TextileRecipe
                {
                    Machine = def.Machine,
                    Input = input,
                    InputQuantity = def.Input.Quantity,
                    Weft = weft,
                    WeftQuantity = def.Weft?.Quantity ?? 0,
                    Output = new ItemStack(output, def.Output.Quantity),
                    Seconds = def.Seconds
                });
                added++;
            }
            return added;
        }

        private static CollectibleObject Find(IWorldAccessor world, AssetLocation code)
        {
            CollectibleObject found = (CollectibleObject)world.GetItem(code) ?? world.GetBlock(code);
            return found == null || found.Id == 0 ? null : found;
        }

        public IEnumerable<TextileRecipe> For(string machine) => all.Where(r => r.Machine == machine);
    }
}

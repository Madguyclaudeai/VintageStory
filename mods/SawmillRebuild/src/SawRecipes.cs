using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace SawmillRebuild
{
    /// <summary>One entry of assets/(any mod)/config/sawing/*.json.</summary>
    public class SawEntry
    {
        public class Part
        {
            public EnumItemClass Type = EnumItemClass.Block;
            public string Code;
            public int Quantity = 1;
        }

        public Part Input;
        public Part Output;
        public string[] SkipVariants;
        /// <summary>Also match blocks of other mods that use the same names.</summary>
        public bool AnyMod;
        /// <summary>Seconds for one input at normal axle speed.</summary>
        public float Seconds = SawRecipes.DefaultSeconds;
        [JsonIgnore] public string Domain;
    }

    /// <summary>What one piece of input turns into.</summary>
    public class SawResult
    {
        public ItemStack Output;
        public float Seconds;
    }

    /// <summary>Knows what a mill can saw. Loaded on both sides from the same files.</summary>
    public class SawRecipes
    {
        public const float DefaultSeconds = 6;

        readonly ICoreAPI api;
        readonly List<SawEntry> entries = new();
        readonly Dictionary<AssetLocation, SawResult> cache = new();

        public SawRecipes(ICoreAPI api) => this.api = api;

        public void Load()
        {
            entries.Clear();
            cache.Clear();
            foreach (var (location, list) in api.Assets.GetMany<SawEntry[]>(api.Logger, "config/sawing/"))
            {
                foreach (SawEntry entry in list)
                {
                    if (entry?.Input?.Code == null || entry.Output?.Code == null || entry.Output.Quantity < 1 || entry.Seconds <= 0)
                    {
                        api.Logger.Warning("[sawmillrebuild] Skipped an entry of {0}: it needs an input, an output, a quantity and a time above 0", location);
                        continue;
                    }
                    entry.Domain = location.Domain;
                    entries.Add(entry);
                }
            }
            // A mod's own entry goes before the ones for wood in general.
            entries.Sort((a, b) => a.AnyMod.CompareTo(b.AnyMod));
        }

        public SawResult Find(ItemStack stack)
        {
            CollectibleObject obj = stack?.Collectible;
            if (obj?.Code == null) return null;
            if (cache.TryGetValue(obj.Code, out SawResult known) && (known == null || known.Output.Collectible != null)) return known;
            return cache[obj.Code] = find(obj);
        }

        SawResult find(CollectibleObject obj)
        {
            foreach (SawEntry entry in entries)
            {
                if (entry.Input.Type != obj.ItemClass) continue;
                AssetLocation pattern = AssetLocation.Create(entry.Input.Code, entry.Domain);
                if (!entry.AnyMod && pattern.Domain != obj.Code.Domain) continue;
                if (!capture(pattern.Path, obj.Code.Path, out string name, out string value)) continue;
                if (value != null && entry.SkipVariants?.Contains(value) == true) return null;

                string outCode = name == null ? entry.Output.Code : entry.Output.Code.Replace("{" + name + "}", value);
                AssetLocation loc = AssetLocation.Create(outCode, entry.AnyMod ? obj.Code.Domain : entry.Domain);
                CollectibleObject made = get(entry.Output.Type, loc) ?? get(entry.Output.Type, new AssetLocation("game", loc.Path));
                if (made != null) return new SawResult { Output = new ItemStack(made, entry.Output.Quantity), Seconds = entry.Seconds };
            }
            return fromHandRecipe(obj);
        }

        /// <summary>
        /// Woods of other mods with names of their own: a log that a hand saw turns into something can be sawn here too.
        /// Planks come out double, as with the game's logs. Everything else is the same as by hand.
        /// </summary>
        SawResult fromHandRecipe(CollectibleObject obj)
        {
            if (!HandSaw.IsLog(obj.Code)) return null;
            var stack = new ItemStack(obj);
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                CraftingRecipeIngredient log = HandSaw.LogIngredient(api, recipe);
                if (log == null || !log.SatisfiesAsIngredient(stack)) continue;
                ItemStack made = recipe.Output.ResolvedItemStack;
                // An output with a {wood} in it is only settled when crafted, so ask the recipe.
                if (made?.Collectible == null || recipe.Output.Code.Path.Contains('{')) continue;
                made = made.Clone();
                made.StackSize = recipe.Output.Quantity * (HandSaw.IsPlank(made.Collectible.Code) ? 2 : 1);
                return new SawResult { Output = made, Seconds = DefaultSeconds };
            }
            return null;
        }

        CollectibleObject get(EnumItemClass type, AssetLocation code)
        {
            CollectibleObject found = type == EnumItemClass.Block ? api.World.GetBlock(code) : api.World.GetItem(code);
            return found == null || found.IsMissing ? null : found;
        }

        // "log-placed-{wood}-ud" against "log-placed-oak-ud" gives wood = oak. A plain * works too, without a name.
        static bool capture(string pattern, string path, out string name, out string value)
        {
            name = value = null;
            int from = pattern.IndexOf('{'), to = pattern.IndexOf('}');
            if (from < 0 || to < from) return WildcardUtil.Match(pattern, path);
            string before = pattern[..from], after = pattern[(to + 1)..];
            if (path.Length <= before.Length + after.Length || !path.StartsWith(before, StringComparison.Ordinal) || !path.EndsWith(after, StringComparison.Ordinal)) return false;
            name = pattern[(from + 1)..to];
            value = path[before.Length..^after.Length];
            return true;
        }
    }

    /// <summary>The recipes for a saw in the crafting grid.</summary>
    public static class HandSaw
    {
        public static bool IsLog(AssetLocation code) => code != null && code.Path.Split('-', '/').Any(part => part is "log" or "logsection" or "debarkedlog");

        public static bool IsPlank(AssetLocation code) => code != null && code.Path.StartsWith("plank-", StringComparison.Ordinal);

        /// <summary>The log of a recipe that takes one log and a saw and nothing else. Null for any other recipe.</summary>
        public static CraftingRecipeIngredient LogIngredient(ICoreAPI api, GridRecipe recipe)
        {
            if (recipe?.ResolvedIngredients == null || recipe.Output?.Code == null) return null;
            CraftingRecipeIngredient log = null, tool = null;
            foreach (CraftingRecipeIngredient ingredient in recipe.ResolvedIngredients)
            {
                if (ingredient == null) continue;
                if (ingredient.IsTool && tool == null) tool = ingredient;
                else if (!ingredient.IsTool && log == null) log = ingredient;
                else return null;
            }
            if (tool == null || log == null || log.Quantity != 1 || !IsLog(log.Code)) return null;
            Item saw = api.World.GetItem(new AssetLocation("game", "saw-iron"));
            return saw != null && tool.SatisfiesAsIngredient(new ItemStack(saw)) ? log : null;
        }

        /// <summary>A hand saw gives half the planks: 6 where the game gives 12.</summary>
        public static int HalvePlanks(ICoreAPI api)
        {
            int changed = 0;
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                if (!IsPlank(recipe.Output?.Code) || LogIngredient(api, recipe) == null) continue;
                int half = Math.Max(1, recipe.Output.Quantity / 2);
                recipe.Output.Quantity = half;
                if (recipe.Output.ResolvedItemStack != null) recipe.Output.ResolvedItemStack.StackSize = half;
                changed++;
            }
            return changed;
        }
    }
}

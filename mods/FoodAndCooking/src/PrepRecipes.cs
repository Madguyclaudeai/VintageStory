using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    public class PrepIngredient
    {
        /// <summary>Any one of these item or block codes. One * is allowed in each.</summary>
        public string[] Match = Array.Empty<string>();
        public int Quantity = 1;
        /// <summary>If set, Match names a liquid and this much is taken from a bucket, jug or bowl in the slot.</summary>
        public float Litres;
        /// <summary>The recipe also works without it.</summary>
        public bool Optional;

        private AssetLocation[] codes;

        public void Resolve(string domain) => codes = Match.Select(m => AssetLocation.Create(m, domain)).ToArray();

        public bool Accepts(CollectibleObject collectible) => codes.Any(c => WildcardUtil.Match(c, collectible.Code));

        /// <summary>How many times the slot can supply this ingredient.</summary>
        public int Batches(ItemSlot slot)
        {
            if (Litres <= 0) return Accepts(slot.Itemstack.Collectible) ? slot.StackSize / Math.Max(1, Quantity) : 0;

            // In a firepit's cooking slots the liquid lies loose, without its container.
            if (Accepts(slot.Itemstack.Collectible)) return slot.StackSize / LooseSize(slot.Itemstack);

            if (slot.StackSize != 1 || slot.Itemstack.Collectible is not BlockLiquidContainerBase container) return 0;
            ItemStack content = container.GetContent(slot.Itemstack);
            if (content == null || !Accepts(content.Collectible)) return 0;
            return (int)(container.GetCurrentLitres(slot.Itemstack) / Litres + 0.001f);
        }

        private int LooseSize(ItemStack liquid)
        {
            return Math.Max(1, (int)Math.Round(Litres * (BlockLiquidContainerBase.GetContainableProps(liquid)?.ItemsPerLitre ?? 1)));
        }

        public void Take(ItemSlot slot, int batches)
        {
            if (Litres > 0 && Accepts(slot.Itemstack.Collectible)) slot.TakeOut(LooseSize(slot.Itemstack) * batches);
            else if (Litres > 0)
            {
                var container = (BlockLiquidContainerBase)slot.Itemstack.Collectible;
                float perLitre = BlockLiquidContainerBase.GetContainableProps(container.GetContent(slot.Itemstack)).ItemsPerLitre;
                container.TryTakeContent(slot.Itemstack, (int)Math.Round(Litres * batches * perLitre));
            }
            else slot.TakeOut(Quantity * batches);
            slot.MarkDirty();
        }
    }

    /// <summary>One entry of a config/prep/*.json or config/firecooking/*.json file.</summary>
    public class PrepRecipe
    {
        public bool Enabled = true;
        public string Code;
        /// <summary>chop, mix, season, fill or marinate at the prep table; fry or roast over a fire.</summary>
        public string Job;
        public PrepIngredient[] Ingredients = Array.Empty<PrepIngredient>();
        /// <summary>All ingredients must be different items.</summary>
        public bool Distinct;
        public string Output;
        public int Quantity = 1;
        /// <summary>Over a fire: how long one batch takes, and how hot it has to be.</summary>
        public float Seconds = 30;
        public float Temperature = 150;

        public ItemStack ResolvedOutput;
        public bool NeedsKnife => Job == "chop";

        /// <summary>
        /// Finds which slot supplies which ingredient. Every filled slot has to be used, in any order.
        /// Returns null if they do not fit; otherwise one slot per ingredient, null for optional ones that are
        /// missing, and the batches they allow.
        /// </summary>
        public ItemSlot[] Assign(IList<ItemSlot> filled, out int batches)
        {
            batches = 0;
            if (filled.Count == 0 || filled.Count > Ingredients.Length || filled.Count < Ingredients.Count(i => !i.Optional)) return null;
            if (Distinct && filled.Select(s => s.Itemstack.Collectible.Code).Distinct().Count() < filled.Count) return null;

            var assigned = new ItemSlot[Ingredients.Length];
            if (!AssignFrom(0, filled, assigned)) return null;
            batches = Ingredients.Select((ingredient, i) => assigned[i] == null ? int.MaxValue : ingredient.Batches(assigned[i])).Min();
            return assigned;
        }

        private bool AssignFrom(int index, IList<ItemSlot> filled, ItemSlot[] assigned)
        {
            if (index == Ingredients.Length) return assigned.Count(s => s != null) == filled.Count;
            foreach (ItemSlot slot in filled)
            {
                if (assigned.Contains(slot) || Ingredients[index].Batches(slot) < 1) continue;
                assigned[index] = slot;
                if (AssignFrom(index + 1, filled, assigned)) return true;
                assigned[index] = null;
            }
            return Ingredients[index].Optional && AssignFrom(index + 1, filled, assigned);
        }
    }

    /// <summary>
    /// What the prep table, or the pan and the spit, can make. Read from a config folder in every mod's
    /// domain, so other mods can add recipes. An entry with "forEach": { "meat": ["redmeat", "fish"] } is read once per value, with
    /// {meat} replaced everywhere in it.
    /// </summary>
    public class PrepRecipes
    {
        public static readonly string[] Jobs = { "chop", "mix", "season", "fill", "marinate" };
        public static readonly string[] FireJobs = { "fry", "roast" };

        private readonly string[] jobs;

        public List<PrepRecipe> All { get; } = new List<PrepRecipe>();

        public PrepRecipes(ICoreAPI api, ILogger logger, string folder, string[] jobs)
        {
            this.jobs = jobs;
            foreach (var file in api.Assets.GetMany<JToken>(logger, folder).OrderBy(f => f.Key.ToString()))
            {
                foreach (JToken entry in file.Value as JArray ?? new JArray(file.Value))
                {
                    foreach (JToken expanded in Expand((JObject)entry)) Add(api.World, logger, file.Key, expanded.ToObject<PrepRecipe>());
                }
            }
            logger.Notification("{0} recipes loaded from {1}", All.Count, folder);
        }

        private static IEnumerable<JToken> Expand(JObject entry)
        {
            if (entry["forEach"] is not JObject forEach) return new[] { entry };

            entry.Remove("forEach");
            IEnumerable<string> texts = new[] { entry.ToString() };
            foreach (JProperty variable in forEach.Properties())
            {
                texts = texts.SelectMany(t => variable.Value.Select(v => t.Replace("{" + variable.Name + "}", (string)v))).ToList();
            }
            return texts.Select(JToken.Parse);
        }

        private void Add(IWorldAccessor world, ILogger logger, AssetLocation file, PrepRecipe recipe)
        {
            if (!recipe.Enabled) return;
            if (!jobs.Contains(recipe.Job))
            {
                logger.Warning("{0}: {1} has an unknown job {2}", file, recipe.Code, recipe.Job);
                return;
            }

            AssetLocation output = AssetLocation.Create(recipe.Output, file.Domain);
            CollectibleObject collectible = (CollectibleObject)world.GetItem(output) ?? world.GetBlock(output);
            if (collectible == null || collectible.Id == 0)
            {
                logger.Warning("{0}: {1} makes unknown item {2}", file, recipe.Code, output);
                return;
            }
            recipe.ResolvedOutput = new ItemStack(collectible, recipe.Quantity);
            foreach (PrepIngredient ingredient in recipe.Ingredients) ingredient.Resolve(file.Domain);
            All.Add(recipe);
        }

        /// <summary>True if some recipe of this job takes it, liquids aside.</summary>
        public bool Uses(string job, CollectibleObject collectible) => All.Any(r => r.Job == job && r.Ingredients.Any(i => i.Litres <= 0 && i.Accepts(collectible)));

        public PrepRecipe Find(string job, IList<ItemSlot> filled, out ItemSlot[] assigned, out int batches)
        {
            foreach (PrepRecipe recipe in All)
            {
                if (recipe.Job != job) continue;
                assigned = recipe.Assign(filled, out batches);
                if (assigned != null) return recipe;
            }
            assigned = null;
            batches = 0;
            return null;
        }
    }
}

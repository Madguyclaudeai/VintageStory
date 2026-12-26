using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>One thing a block gives, and what to do for it.</summary>
    /// <param name="How">Null if it simply comes with breaking the block.</param>
    /// <param name="Tools">What to have in hand, null being nothing. Empty if it doesn't matter.</param>
    /// <param name="Amount">How much to expect of it, or null for one.</param>
    public record Yield(ItemStack Stack, string How, List<EnumTool?> Tools, double Chance = 1, string Amount = null)
    {
        public string Words => Lang.Get(How == null ? "research:get-plain" : "research:get-line", Stack.GetName() + (Amount == null ? "" : ", " + Amount), How);
    }

    /// <summary>What a crop gives in some of its stages.</summary>
    public record CropStage(int First, int Last, List<Yield> Yields);

    /// <summary>What a player is after when they look a block up.</summary>
    public enum Purpose { Crop, Pick, Dig, Mine, Chop, Cut, Take }

    /// <summary>
    /// What a player gets from a block, apart from which tools break it: whether the block itself comes along, and what else it gives.
    /// Goes by the drops and the behaviors the game itself uses.
    /// </summary>
    public class Collecting
    {
        /// <summary>Right: breaking it gives the block itself. Works: only in some way. Useless: never. Null if it can't be told from the data.</summary>
        public ToolFit? Whole;
        /// <summary>What to know about that, or null.</summary>
        public string Words;
        public List<Yield> Yields = new();
        public ItemStack Block;
        public Purpose Purpose;
        /// <summary>It is there to be harvested or picked, so breaking it isn't the point.</summary>
        public bool ForHarvest => Purpose is Purpose.Crop or Purpose.Pick;
        /// <summary>For a crop, the ripe stages first.</summary>
        public List<CropStage> Stages = new();
        public int Stage;
        public bool IsRipe => Stages.Count > 0 && Stage >= Stages[0].First;

        static Purpose PurposeOf(Block block)
        {
            if (block.CropProps != null) return Purpose.Crop;
            if (block is BlockReeds || block.HasBehavior<BlockBehaviorFruitingBush>() || block.HasBehavior<BlockBehaviorRightClickPickup>()) return Purpose.Pick;
            return block.BlockMaterial switch
            {
                EnumBlockMaterial.Plant => Purpose.Pick,
                EnumBlockMaterial.Leaves => Purpose.Cut,
                EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand or EnumBlockMaterial.Snow => Purpose.Dig,
                EnumBlockMaterial.Stone or EnumBlockMaterial.Ore when block is not BlockClutter => Purpose.Mine,
                EnumBlockMaterial.Wood => block.FirstCodePart() == "log" ? Purpose.Chop : Purpose.Take,
                _ => Purpose.Take
            };
        }

        /// <summary>How much to expect, in words. Null for one each time.</summary>
        static string AmountOf(double average)
        {
            if (average <= 0 || Math.Abs(average - 1) < 0.05) return null;
            if (average >= 1) return Lang.Get("research:get-about", average.ToString(average < 10 && average % 1 > 0.05 ? "0.#" : "0", GlobalConstants.DefaultCultureInfo));
            return average >= 0.095 ? Lang.Get("research:get-chance", Math.Round(average * 10), 10) : average >= 0.0095 ? Lang.Get("research:get-chance", Math.Round(average * 100), 100) : Lang.Get("research:get-rare");
        }

        static double AverageOf(BlockDropItemStack drop) => drop.Quantity == null ? 1 : drop.Quantity.avg * Math.Max(1, drop.ResolvedItemstack.StackSize);

        /// <summary>A crop is worth harvesting at the end. Some already give a little before that.</summary>
        void ReadStages(ICoreAPI api, Block crop)
        {
            int count = crop.CropProps.GrowthStages;
            int.TryParse(crop.LastCodePart(), out Stage);
            var found = new List<(CropStage Stage, string Kinds)>();
            for (int stage = 1; stage <= count; stage++)
            {
                if (api.World.GetBlock(crop.CodeWithParts(stage.ToString())) is not Block block) continue;
                var drops = Sound(block.Drops).ToList();
                // The last stage stands on its own, since it gives the most
                string kinds = string.Join("|", drops.Select(drop => drop.ResolvedItemstack.Collectible.Code)) + (stage == count ? " ripe" : "");
                if (found.Count > 0 && found[^1].Kinds == kinds) found[^1] = (found[^1].Stage with { Last = stage }, kinds);
                else found.Add((new CropStage(stage, stage, drops.OrderBy(drop => drop.ResolvedItemstack.Collectible is ItemPlantableSeed).Select(drop => new Yield(drop.ResolvedItemstack, null, new(), 1, AmountOf(AverageOf(drop)))).ToList()), kinds));
            }
            Stages = found.Select(one => one.Stage).Reverse().ToList();
        }

        /// <summary>These don't change what falls, or are read here.</summary>
        static readonly Type[] Plain = { typeof(Block), typeof(BlockPlant), typeof(BlockCrop), typeof(BlockReeds), typeof(BlockBehavior), typeof(StrongBlockBehavior), typeof(BlockBehaviorReinforcable), typeof(BlockBehaviorCuttableTallGrass), typeof(BlockBehaviorFruitingBush), typeof(BlockBehaviorBreakIfFloating) };

        /// <summary>Doors, chests and the like hand out their drops in code of their own. Nothing should be said about what they don't give.</summary>
        static bool FollowsData(Block block)
        {
            static bool IsPlain(object part) => part.GetType().GetMethods().Where(method => method.Name is "GetDrops" or "OnBlockBroken").All(method => Plain.Contains(method.DeclaringType));
            return IsPlain(block) && block.BlockBehaviors.All(IsPlain) && (block.EntityClass is null or "Transient" || block.HasBehavior<BlockBehaviorFruitingBush>());
        }

        static bool IsPartOf(Block block, ItemStack stack) => stack?.Block != null && stack.Block.FirstCodePart() == block.FirstCodePart();

        static IEnumerable<BlockDropItemStack> Sound(IEnumerable<BlockDropItemStack> drops) => (drops ?? Array.Empty<BlockDropItemStack>()).Where(drop => drop?.ResolvedItemstack?.Collectible != null);

        /// <summary>Null for what can't be broken.</summary>
        public static Collecting For(ICoreClientAPI capi, ItemStack stack)
        {
            Block block = stack.Block;
            var ratings = ToolRatings.For(capi, block);
            if (ratings.Count == 0 || block.HasBehavior<BlockBehaviorUnplaceable>()) return null;
            var result = new Collecting { Block = stack, Purpose = PurposeOf(block) };
            if (result.Purpose == Purpose.Crop)
            {
                result.ReadStages(capi, block);
                result.Whole = ToolFit.Useless;
                // Crops that give nothing themselves, like the vine a pumpkin grows on
                if (result.Stages.Sum(stage => stage.Yields.Count) == 0) result.Purpose = Purpose.Pick;
                else
                {
                    result.Yields = result.Stages[0].Yields;
                    return result;
                }
            }
            void Add(ItemStack what, string how, params EnumTool?[] tools)
            {
                // Clutter has no name without its details
                if (what.GetName().Contains(':')) return;
                if (!result.Yields.Any(yield => yield.Stack.Collectible == what.Collectible)) result.Yields.Add(new Yield(what, how, tools.Length == 0 ? new() { null } : tools.ToList()));
            }

            bool reeds = block is BlockReeds && block.Variant["state"] == "normal";
            var drops = Sound(block is BlockReeds ? block.Drops : block.GetDropsForHandbook(stack, capi.World.Player)).ToList();
            // Loose stones can be broken, but are there to be picked up
            var pickup = block.GetBehavior<BlockBehaviorRightClickPickup>();
            if (pickup != null)
            {
                bool givesDrops = pickup.propertiesAtString != null && JsonObject.FromJson(pickup.propertiesAtString)["dropsPickupMode"].AsBool();
                if (!givesDrops) Add(stack, Lang.Get("research:get-pickup"));
                else foreach (var drop in drops.Where(drop => drop.Tool == null)) Add(drop.ResolvedItemstack, Lang.Get("research:get-pickup"));
            }
            foreach (var same in drops.GroupBy(drop => drop.ResolvedItemstack.Collectible))
            {
                ItemStack what = same.First().ResolvedItemstack;
                if (what.GetName().Contains(':') || result.Yields.Any(yield => yield.Stack.Collectible == what.Collectible)) continue;
                // A drop that needs no tool comes with every tool
                var free = same.Where(drop => drop.Tool == null).ToList();
                var tools = free.Count > 0 ? new() : same.Select(drop => drop.Tool).Distinct().ToList();
                double average = free.Count > 0 ? free.Sum(AverageOf) : same.Max(AverageOf);
                string how = tools.Count > 0 ? Lang.Get("research:get-break-with", string.Join(", ", tools.Select(ToolRatings.NameOf))) : result.ForHarvest ? Lang.Get("research:get-break") : null;
                if (how != null && tools.Count == 0) tools.Add(null);
                result.Yields.Add(new Yield(what, how, tools, average, AmountOf(average)));
            }
            bool always = drops.Any(drop => drop.Tool == null && (drop.Quantity == null || drop.Quantity.avg >= 1) && IsPartOf(block, drop.ResolvedItemstack));

            if (block.GetBehavior<BlockBehaviorHarvestable>() is { } harvest)
            {
                foreach (var drop in Sound(harvest.harvestedStacks)) Add(drop.ResolvedItemstack, harvest.Tool == null ? Lang.Get("research:get-harvest") : Lang.Get("research:get-harvest-with", ToolRatings.NameOf(harvest.Tool)), harvest.Tool);
            }
            if (block.GetBehavior<BlockBehaviorFruitingBush>() is { } bush)
            {
                // Nobody plants a bush for the debris it leaves
                result.Yields.Clear();
                foreach (var drop in Sound(bush.harvestedStacks)) Add(drop.ResolvedItemstack, Lang.Get("research:get-ripe"));
                if (block.Attributes?["cuttingBlockCode"].AsString() is string code && capi.World.GetBlock(AssetLocation.Create(code, block.Code.Domain)) is Block cutting) Add(new ItemStack(cutting), Lang.Get("research:get-cutting"), EnumTool.Knife);
            }
            if (reeds)
            {
                foreach (var drop in Sound(capi.World.GetBlock(block.CodeWithVariant("state", "harvested"))?.Drops)) Add(drop.ResolvedItemstack, Lang.Get("research:get-root"), EnumTool.Knife, EnumTool.Shovel);
            }

            bool some = result.Yields.Any(yield => IsPartOf(block, yield.Stack));
            string words;
            string clutter = block.GetBehavior<BlockBehaviorReparable>() == null ? null : capi.World.Config.GetString("clutterObtainable", "ifrepaired").ToLowerInvariant();
            if (clutter != null) (result.Whole, words) = clutter == "yes" ? (ToolFit.Right, "whole-yes") : (ToolFit.Works, clutter == "no" ? "whole-shatters" : "whole-repaired");
            else if (pickup != null) (result.Whole, words) = (ToolFit.Right, "whole-pickup");
            else if (always) (result.Whole, words) = (ToolFit.Right, "whole-yes");
            else if (some) (result.Whole, words) = (ToolFit.Works, "whole-some");
            else if (block.GetBehavior<BlockBehaviorBreakIfFloating>() != null) (result.Whole, words) = (ToolFit.Works, "whole-loose");
            else if (reeds) (result.Whole, words) = (ToolFit.Useless, "whole-reeds");
            else if (!FollowsData(block)) (result.Whole, words) = (null, null);
            else (result.Whole, words) = (ToolFit.Useless, result.Yields.Count > 0 ? "whole-no" : "whole-nothing");
            if (block.HasBehavior<BlockBehaviorFruitingBush>()) words = "whole-bush";
            // The list says it all: the block itself, or what to do for it
            else if (words is "whole-yes" && result.Yields.Any(yield => IsPartOf(block, yield.Stack)) || result.ForHarvest && words is "whole-yes" or "whole-pickup" or "whole-some" or "whole-no") words = null;
            result.Words = words == null ? null : Lang.Get("research:" + words);
            if (words == null && result.Yields.Count == 0) return null;
            // The block itself is what people look for first
            result.Yields = result.Yields.OrderByDescending(yield => IsPartOf(block, yield.Stack)).ToList();
            return result;
        }
    }
}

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
    /// <param name="Tools">What to have in hand, null being nothing.</param>
    /// <param name="Always">False if it takes luck.</param>
    public record Yield(ItemStack Stack, string How, List<EnumTool?> Tools, bool Always = true);

    /// <summary>
    /// What a player gets from a block, apart from which tools break it: whether the block itself comes along, and what else it gives.
    /// Goes by the drops and the behaviors the game itself uses.
    /// </summary>
    public class Collecting
    {
        /// <summary>Right: breaking it gives the block itself. Works: only in some way. Useless: never. Null if it can't be told from the data.</summary>
        public ToolFit? Whole;
        /// <summary>The same in words, or null.</summary>
        public string Words;
        public List<Yield> Yields = new();
        public ItemStack Block;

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

        static string HowToBreak(List<ToolRating> ratings, IEnumerable<EnumTool> only, bool always)
        {
            var tools = only.Select(tool => ToolRatings.NameOf(tool)).ToList();
            // Where the bare hand won't do, name the tools
            if (tools.Count == 0 && ratings.All(rating => rating.Tool != null)) tools = ratings.Select(rating => rating.Name).ToList();
            string how = tools.Count == 0 ? Lang.Get("research:get-break") : Lang.Get("research:get-break-with", string.Join(", ", tools));
            return always ? how : Lang.Get("research:get-sometimes", how);
        }

        /// <summary>Null for what can't be broken.</summary>
        public static Collecting For(ICoreClientAPI capi, ItemStack stack)
        {
            Block block = stack.Block;
            var ratings = ToolRatings.For(capi, block);
            if (ratings.Count == 0 || block.HasBehavior<BlockBehaviorUnplaceable>()) return null;
            var result = new Collecting { Block = stack };
            void Add(ItemStack what, string how, bool sure = true, params EnumTool?[] tools)
            {
                // Clutter has no name without its details
                if (what.GetName().Contains(':')) return;
                if (!result.Yields.Any(yield => yield.Stack.Collectible == what.Collectible)) result.Yields.Add(new Yield(what, how, tools.Length == 0 ? new() { null } : tools.ToList(), sure));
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
                // A drop that needs no tool comes with every tool
                var tools = same.Any(drop => drop.Tool == null) ? Enumerable.Empty<EnumTool>() : same.Select(drop => drop.Tool.Value).Distinct().ToList();
                bool sure = same.Any(drop => drop.Quantity == null || drop.Quantity.avg >= 1);
                Add(same.First().ResolvedItemstack, HowToBreak(ratings, tools, sure), sure, tools.Any() ? tools.Select(tool => (EnumTool?)tool).ToArray() : new[] { ratings.Any(rating => rating.Tool == null) ? null : ratings[0].Tool });
            }
            bool always = drops.Any(drop => drop.Tool == null && (drop.Quantity == null || drop.Quantity.avg >= 1) && IsPartOf(block, drop.ResolvedItemstack));

            if (block.GetBehavior<BlockBehaviorHarvestable>() is { } harvest)
            {
                foreach (var drop in Sound(harvest.harvestedStacks)) Add(drop.ResolvedItemstack, harvest.Tool == null ? Lang.Get("research:get-harvest") : Lang.Get("research:get-harvest-with", ToolRatings.NameOf(harvest.Tool)), true, harvest.Tool);
            }
            if (block.GetBehavior<BlockBehaviorFruitingBush>() is { } bush)
            {
                foreach (var drop in Sound(bush.harvestedStacks)) Add(drop.ResolvedItemstack, Lang.Get("research:get-ripe"));
                if (block.Attributes?["cuttingBlockCode"].AsString() is string code && capi.World.GetBlock(AssetLocation.Create(code, block.Code.Domain)) is Block cutting) Add(new ItemStack(cutting), Lang.Get("research:get-cutting"), true, EnumTool.Knife);
            }
            if (reeds)
            {
                foreach (var drop in Sound(capi.World.GetBlock(block.CodeWithVariant("state", "harvested"))?.Drops)) Add(drop.ResolvedItemstack, Lang.Get("research:get-root"), true, EnumTool.Knife, EnumTool.Shovel);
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
            result.Words = words == null ? null : Lang.Get("research:" + words);
            if (words == null && result.Yields.Count == 0) return null;
            // The block itself is what people look for first
            result.Yields = result.Yields.OrderByDescending(yield => IsPartOf(block, yield.Stack)).ToList();
            return result;
        }
    }
}

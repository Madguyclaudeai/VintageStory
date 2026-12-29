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
    /// <summary>One way to come by a thing: what to do, and with what.</summary>
    public record Source(string Words, List<ItemStack> From);

    /// <summary>
    /// How to come by something a player has never held. Unlike the rest of the journal this also names things they haven't found yet,
    /// so that nobody has to leave the game to find out; those are greyed out.
    /// </summary>
    public class HowToGet
    {
        const int MaxPictured = 8, MaxNamed = 6;

        readonly ICoreClientAPI capi;
        readonly KnownRecipes recipes;
        readonly WikiFamilies families;
        readonly List<WikiCreature> creatures;

        public HowToGet(ICoreClientAPI capi, KnownRecipes recipes, WikiFamilies families, List<WikiCreature> creatures)
        {
            this.capi = capi;
            this.recipes = recipes;
            this.families = families;
            this.creatures = creatures;
        }

        public List<Source> Of(ItemStack stack)
        {
            var sources = new List<Source>();
            void Add(string key, IEnumerable<ItemStack> from)
            {
                var found = from.DistinctBy(one => (object)families.Of(one) ?? one.Collectible).DistinctBy(recipes.TitleOf).OrderByDescending(recipes.HasHeld).Take(MaxPictured).ToList();
                if (found.Count > 0) sources.Add(new Source(Lang.Get("research:" + key), found));
            }

            Add("get-cast", Moulds(stack));
            // The way that lacks the least, for each place to work at
            foreach (KnownWay way in recipes.AllWaysTo(stack).Where(way => !TakesApart(way, stack)).GroupBy(way => way.Kind).Select(kind => kind.MinBy(way => recipes.Lacks(way))))
            {
                double hours = way.Kind == "barrel" ? (way.Recipe as BarrelRecipe)?.SealHours ?? 0 : 0;
                sources.Add(new Source(hours > 0 ? Lang.Get("research:make-barrel-sealed", Math.Round(hours)) : Lang.Get("research:make-" + way.Kind),
                    way.Ingredients.Where(ingredient => ingredient != null).Select(recipes.PictureOf).Where(one => one != null).DistinctBy(one => one.Collectible).ToList()));
            }
            Add("get-alloyed", capi.GetMetalAlloys().Where(alloy => alloy.Enabled && alloy.Output?.ResolvedItemstack?.Collectible == stack.Collectible).Take(1).SelectMany(alloy => alloy.Ingredients).Select(part => part.ResolvedItemstack).Where(part => part != null));
            // Rods and plates melt down again, but are made of the metal in the first place
            var heated = From(stack, thing => thing.CombustibleProps?.SmeltedStack?.ResolvedItemstack).Where(one => stack.Collectible is not ItemIngot || one.Collectible.Variant["metal"] == null || one.Collectible.FirstCodePart() == "metalbit").ToList();
            Add("get-melted", heated.Where(one => one.Collectible.CombustibleProps.RequiresContainer));
            Add("get-spit", heated.Where(one => SpitCooking.NeededFor(capi.World, one)));
            Add("get-heated", heated.Where(one => !one.Collectible.CombustibleProps.RequiresContainer && !SpitCooking.NeededFor(capi.World, one)));
            Add("get-ground", From(stack, thing => thing.GrindingProps?.GroundStack?.ResolvedItemstack));
            Add("get-crushed", From(stack, thing => thing.CrushingProps?.CrushedStack?.ResolvedItemstack));
            Add("get-aged", From(stack, thing => thing.TransitionableProps?.FirstOrDefault(change => change.Type != EnumTransitionType.Perish && change.TransitionedStack?.ResolvedItemstack?.Collectible == stack.Collectible)?.TransitionedStack.ResolvedItemstack));
            Add("get-blocks", BlocksWith(stack));

            var animals = creatures.Where(creature => creature.Drops.Any(drop => drop.Block == (stack.Block != null) && drop.Code == stack.Collectible.Code.ToString()))
                .Select(creature => capi.World.GetEntityType(new AssetLocation(creature.Code))).Where(type => type != null)
                .Select(type => WikiCreature.GroupName(WikiCreature.GroupOf(type))).Distinct().ToList();
            if (animals.Count > 0) sources.Add(new Source(Lang.Get("research:get-creatures", string.Join(", ", animals.Take(MaxNamed))), new()));
            return sources;
        }

        /// <summary>Whether a recipe only gives back what its ingredient was made of, like the gear from an amulet.</summary>
        bool TakesApart(KnownWay way, ItemStack stack) => stack.Collectible is ItemIngot && way.Kind == KnownRecipes.Grid ||
            way.Ingredients.Any(part => part != null && recipes.PictureOf(part) is ItemStack from && recipes.AllWaysTo(from).Any(back => back.Ingredients.Any(needed => needed?.SatisfiesAsIngredient(stack, false) == true)));

        /// <summary>The moulds that give the thing, and its metal. Only for metals that a crucible can melt.</summary>
        IEnumerable<ItemStack> Moulds(ItemStack stack)
        {
            string metal = stack.Collectible.Variant["metal"] ?? stack.Collectible.Variant["material"] ?? stack.Collectible.LastCodePart();
            if (capi.World.GetItem(new AssetLocation("ingot-" + metal)) is not Item ingot || capi.World.GetItem(new AssetLocation("metalbit-" + metal))?.CombustibleProps is not { SmeltedStack: not null } melting || melting.MeltingPoint > HottestFire) yield break;
            bool Gives(Block mould)
            {
                var drops = (mould.Attributes?["drops"].Exists == true ? mould.Attributes["drops"].AsObject<JsonItemStack[]>(null, mould.Code.Domain) : null) ?? new[] { mould.Attributes?["drop"].AsObject<JsonItemStack>(null, mould.Code.Domain) };
                return drops.Any(drop => drop?.Code != null && drop.Type == stack.Class && drop.Code.Domain == stack.Collectible.Code.Domain && drop.Code.Path.Replace("{metal}", metal) == stack.Collectible.Code.Path);
            }
            foreach (Block mould in capi.World.Blocks.Where(block => block is BlockToolMold && block.Code != null && Gives(block)).DistinctBy(block => block.FirstCodePart()).Take(1))
            {
                yield return new ItemStack(mould);
                yield return new ItemStack(ingot);
            }
        }

        int HottestFire => ObjectCacheUtil.GetOrCreate(capi, "research-hottest", () => new[] { capi.World.Collectibles.Max(fuel => fuel.CombustibleProps?.BurnTemperature ?? 0) })[0];

        IEnumerable<ItemStack> From(ItemStack stack, System.Func<CollectibleObject, ItemStack> becomes) => capi.World.Collectibles
            .Where(thing => thing?.Code != null && becomes(thing)?.Collectible == stack.Collectible).Select(thing => new ItemStack(thing));

        IEnumerable<ItemStack> BlocksWith(ItemStack stack)
        {
            bool Is(BlockDropItemStack drop) => drop?.ResolvedItemstack?.Collectible == stack.Collectible;
            bool Gives(Block block) => block.FirstCodePart() != stack.Block?.FirstCodePart() &&
                (block.Drops?.Any(Is) == true || block.GetBehavior<BlockBehaviorHarvestable>()?.harvestedStacks?.Any(Is) == true || block.GetBehavior<BlockBehaviorFruitingBush>()?.harvestedStacks?.Any(Is) == true);
            return capi.World.Blocks.Where(block => block?.Code != null && Gives(block)).Select(block => new ItemStack(block))
                // The same thing in another form is no news
                .Where(source => stack.Block == null || source.GetName() != stack.GetName());
        }

        /// <summary>The same as part of a page.</summary>
        public List<RichTextComponentBase> Parts(ItemStack stack, Action<ItemStack> open)
        {
            var sources = Of(stack);
            // A block's own page tells how to break it already
            if (sources.Count == 0 && stack.Block != null) return new();
            var parts = Wiki.Section(capi, "research:journal-get", null);
            if (sources.Count == 0) ThingPage.AddText(capi, parts, Lang.Get("research:get-nowhere"));
            foreach (Source source in sources)
            {
                parts.Add(new ClearFloatTextComponent(capi, 7));
                ThingPage.AddText(capi, parts, source.Words);
                if (source.From.Count > 0) parts.Add(new WikiListTile(capi, source.From, open, one => !recipes.HasHeld(one)));
            }
            if (sources.Any(source => source.From.Any(one => !recipes.HasHeld(one))))
            {
                parts.Add(new ClearFloatTextComponent(capi, 7));
                ThingPage.AddText(capi, parts, "<font color=\"#b8a88f\">" + Lang.Get("research:get-grey") + "</font>");
            }
            return parts;
        }
    }
}

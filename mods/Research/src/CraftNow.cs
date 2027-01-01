using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>A line of the "Craft now" window: something that can be made with what the player carries, or that lacks one thing.</summary>
    public class CraftOption
    {
        /// <summary>The wiki's page for all versions of it, or null.</summary>
        public WikiFamily Family;
        public KnownWay Way;
        /// <summary>How many times it can be made. 0 if something is missing.</summary>
        public int Times;
        /// <summary>The versions that can be made, such as a door of oak and one of birch.</summary>
        public int Kinds = 1;
        public CraftPart Missing;
        /// <summary>How many of that are missing.</summary>
        public int Lacks;
        /// <summary>The right container is there, but not what should be in it.</summary>
        public bool LacksLiquid;
        /// <summary>How much of what it takes is there, from 0 to 1.</summary>
        public float Share = 1;

        public ItemStack Output => Way.Output;
        /// <summary>How many come out at once. A barrel tells it apart from the thing.</summary>
        public int Size => Math.Max(1, (Way.Recipe as BarrelRecipe)?.Output?.StackSize ?? Output.StackSize);
        public bool AtBench => (Way.Recipe as RecipeBase)?.Attributes?["craftingbench"].AsBool() == true;
        public string Title => Family != null && Kinds > 1 ? Family.Title : Output.GetName();
    }

    /// <summary>Works out what a player can make right now. Only tells; every recipe works without it.</summary>
    public class CraftNow
    {
        readonly ICoreAPI api;
        readonly KnownRecipes recipes;
        readonly WikiFamilies families;
        /// <summary>Whether the player's class may use a recipe.</summary>
        readonly System.Func<IRecipeBase, bool> allowed;

        /// <summary>For each ingredient the recipes that take it.</summary>
        int[][] waysOf;
        /// <summary>For each recipe how many different ingredients it takes, and how many of them are there.</summary>
        int[] wanted, covered;

        public List<CraftOption> Ready { get; private set; } = new();
        public List<CraftOption> Almost { get; private set; } = new();

        public CraftNow(ICoreAPI api, KnownRecipes recipes, WikiFamilies families, System.Func<IRecipeBase, bool> allowed = null)
        {
            this.api = api;
            this.recipes = recipes;
            this.families = families;
            this.allowed = allowed ?? (_ => true);
        }

        /// <summary>Everything of one kind that is carried.</summary>
        class Supply
        {
            public ItemStack Stack;
            public int Count;
            /// <summary>Liquid in a container. Only a barrel takes that as it is.</summary>
            public bool Liquid;
            public int[] Places;
        }

        void Index()
        {
            if (waysOf != null) return;
            var all = recipes.All;
            wanted = new int[all.Count];
            covered = new int[all.Count];
            var lists = new List<int>[recipes.PlaceCount];
            for (int i = 0; i < all.Count; i++)
            {
                foreach (int place in all[i].Parts.Select(part => part.Place).Distinct())
                {
                    wanted[i]++;
                    (lists[place] ??= new()).Add(i);
                }
            }
            waysOf = lists.Select(list => list?.ToArray() ?? Array.Empty<int>()).ToArray();
        }

        List<Supply> Gather(IEnumerable<ItemStack> carried)
        {
            var supplies = new List<Supply>();
            var byThing = new Dictionary<(CollectibleObject, bool), List<Supply>>();
            void Add(ItemStack stack, int count, bool liquid)
            {
                if (stack?.Collectible?.Code == null || count <= 0) return;
                if (!byThing.TryGetValue((stack.Collectible, liquid), out var same)) same = byThing[(stack.Collectible, liquid)] = new();
                Supply supply = same.Find(one => one.Stack.Equals(api.World, stack, GlobalConstants.IgnoredStackAttributes));
                if (supply == null)
                {
                    supply = new Supply { Stack = stack, Liquid = liquid, Places = recipes.PlacesOf(stack.Collectible) };
                    same.Add(supply);
                    supplies.Add(supply);
                }
                supply.Count += count;
            }
            foreach (ItemStack stack in carried)
            {
                if (stack?.Collectible?.Code == null) continue;
                Add(stack, stack.StackSize, false);
                if (stack.Collectible is BlockLiquidContainerBase container && container.GetContent(stack) is ItemStack content) Add(content, content.StackSize * stack.StackSize, true);
            }
            return supplies;
        }

        /// <summary>Looks at everything the player has with them.</summary>
        public void Update(IEnumerable<ItemStack> carried)
        {
            Index();
            var supplies = Gather(carried);
            var byPlace = new Dictionary<int, List<Supply>>();
            foreach (Supply supply in supplies)
                foreach (int place in supply.Places)
                {
                    if (!byPlace.TryGetValue(place, out var list)) list = byPlace[place] = new();
                    list.Add(supply);
                }

            var touched = new List<int>();
            foreach (int place in byPlace.Keys)
                foreach (int way in waysOf[place])
                {
                    if (covered[way]++ == 0) touched.Add(way);
                }

            var ready = new Dictionary<object, CraftOption>();
            var almost = new Dictionary<object, CraftOption>();
            var kinds = new Dictionary<object, HashSet<(CollectibleObject, bool)>>();
            foreach (int index in touched)
            {
                int there = covered[index];
                covered[index] = 0;
                KnownWay way = recipes.All[index];
                // Looked at closely only if it could be anything but hopeless
                if (there < wanted[index] - 1 || there < wanted[index] && !recipes.IsDiscovered(way, byPlace.ContainsKey)) continue;
                if (Try(way, byPlace) is not CraftOption option || option.Times == 0 && there == wanted[index] && !recipes.IsDiscovered(way, byPlace.ContainsKey) || !allowed(way.Recipe)) continue;
                option.Family = families.Of(way.Output);
                object key = (object)option.Family ?? way.Output.Collectible;
                if (!kinds.TryGetValue(key, out var made)) made = kinds[key] = new();
                made.Add((way.Output.Collectible, option.Times > 0));
                var list = option.Times > 0 ? ready : almost;
                if (!list.TryGetValue(key, out CraftOption best) || Better(option, best)) list[key] = option;
            }
            foreach (var (list, isReady) in new[] { (ready, true), (almost, false) })
                foreach (var (key, option) in list) option.Kinds = kinds[key].Count(one => one.Item2 == isReady);
            Ready = ready.Values.ToList();
            Almost = almost.Where(entry => !ready.ContainsKey(entry.Key)).Select(entry => entry.Value).ToList();
        }

        /// <summary>Of several ways to the same thing, the one that gives the most, or that lacks the least.</summary>
        static bool Better(CraftOption option, CraftOption than)
        {
            if (option.Times > 0) return (long)option.Times * option.Size > (long)than.Times * than.Size;
            // To look for a tool is less of a search than for a material, since a tool is needed only once
            if (option.Missing.Used != than.Missing.Used) return than.Missing.Used;
            return option.Share != than.Share ? option.Share > than.Share : option.Lacks < than.Lacks;
        }

        /// <summary>How often something can go into a recipe, or 0 if it doesn't fit after all.</summary>
        int UnitsOf(Supply supply, KnownWay way, CraftPart part)
        {
            if (supply.Liquid != (way.Recipe is BarrelRecipe && BlockLiquidContainerBase.GetContainableProps(part.Ingredient.ResolvedItemStack ?? supply.Stack) != null)) return 0;
            if (!part.Ingredient.SatisfiesAsIngredient(supply.Stack, false)) return 0;
            if (way.Recipe is not GridRecipe) return supply.Count;

            CollectibleObject thing = supply.Stack.Collectible;
            ItemStack one = supply.Stack;
            if (one.StackSize != 1) (one = one.Clone()).StackSize = 1;
            if (!thing.MatchesForCrafting(one, way.Recipe, part.Ingredient)) return 0;
            if (part.Used && thing is BlockLiquidContainerBase container && KnownRecipes.LiquidFor(way.Recipe, part.Ingredient) is { } props && !props["consumeContainer"].AsBool() && container.GetContent(one) is ItemStack content)
            {
                // A bucket of oil is good for several lamps
                float each = props["requiresLitres"].AsFloat() * (BlockLiquidContainerBase.GetContainableProps(content)?.ItemsPerLitre ?? 1);
                return each <= 0 ? supply.Count : (int)(content.StackSize / Math.Max(1, (int)each)) * supply.Count;
            }
            return supply.Count;
        }

        /// <summary>Whether and how often a recipe can be made. Null if more than one of its ingredients is short, or if nothing of its material is there.</summary>
        CraftOption Try(KnownWay way, Dictionary<int, List<Supply>> byPlace)
        {
            CraftPart[] parts = way.Parts;
            var supplies = new List<Supply>();
            var fits = new List<(int Supply, int Units)>[parts.Length];
            bool material = false;
            int most = int.MaxValue, bare = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                fits[i] = new();
                long units = 0, uses = 0;
                foreach (Supply supply in byPlace.GetValueOrDefault(parts[i].Place) ?? new())
                {
                    int count = UnitsOf(supply, way, parts[i]);
                    if (count == 0) continue;
                    // Repairing something, or painting it over, doesn't make anything new
                    if (parts[i].Used && supply.Stack.Collectible == way.Output.Collectible) return null;
                    int at = supplies.IndexOf(supply);
                    if (at < 0)
                    {
                        at = supplies.Count;
                        supplies.Add(supply);
                    }
                    fits[i].Add((at, count));
                    units += count;
                    if (!parts[i].Used && way.Recipe is GridRecipe && parts[i].Ingredient.ConsumeProperties.DurabilityCost is > 0 and int cost && supply.Stack.Collectible.GetMaxDurability(supply.Stack) > 0) uses += supply.Count * (supply.Stack.Collectible.GetRemainingDurability(supply.Stack) / cost);
                    else if (!parts[i].Used) uses = int.MaxValue;
                }
                material |= parts[i].Used && units > 0;
                if (units == 0 && ++bare > 1) return null;
                most = (int)Math.Min(most, parts[i].Used ? units / parts[i].Amount : units < parts[i].Amount ? 0 : uses);
            }
            if (!material) return null;

            // One stick can't be the handle and the arrow both, so this shares out what there is
            int[] short0 = null;
            bool Enough(int times)
            {
                int[] missing = ShareOut(parts, supplies, fits, times);
                if (times == 1) short0 = missing;
                return missing.All(one => one == 0);
            }
            if (most > 0 && Enough(1))
            {
                int low = 1, high = most;
                while (low < high)
                {
                    int middle = low + (high - low + 1) / 2;
                    if (Enough(middle)) low = middle; else high = middle - 1;
                }
                return new CraftOption { Way = way, Times = low };
            }
            short0 ??= ShareOut(parts, supplies, fits, 1);
            if (short0.Count(one => one > 0) != 1) return null;
            int lacking = Array.FindIndex(short0, one => one > 0);
            // One of thirty bricks for a wall isn't almost a wall
            if (parts.Count(part => part.Used) == 1 && parts[lacking].Used && short0[lacking] * 2 > parts[lacking].Amount) return null;
            bool holds = byPlace.GetValueOrDefault(parts[lacking].Place)?.Any(supply => supply.Stack.Collectible is BlockLiquidContainerBase) == true;
            return new CraftOption
            {
                Way = way, Missing = parts[lacking], Lacks = short0[lacking], LacksLiquid = way.Liquid != null && holds,
                Share = 1 - short0[lacking] / (float)parts.Sum(part => part.Amount)
            };
        }

        /// <summary>Gives every part of a recipe as much as it needs for so many goes, moving things around where they fit several parts. Returns what is still missing of each.</summary>
        static int[] ShareOut(CraftPart[] parts, List<Supply> supplies, List<(int Supply, int Units)>[] fits, int times)
        {
            int[] missing = parts.Select(part => part.Used ? (int)Math.Min(int.MaxValue, (long)part.Amount * times) : part.Amount).ToArray();
            var left = supplies.Select(_ => 0).ToArray();
            // A supply counts by what the part that gets the most out of it makes of it
            foreach (var list in fits) foreach (var (supply, units) in list) left[supply] = Math.Max(left[supply], units);
            var given = new int[parts.Length, supplies.Count];
            foreach (int part in Enumerable.Range(0, parts.Length).OrderBy(part => fits[part].Count))
            {
                while (missing[part] > 0)
                {
                    int got = Take(part, missing[part], new bool[parts.Length]);
                    if (got == 0) break;
                    missing[part] -= got;
                }
            }
            return missing;

            int Take(int part, int amount, bool[] asked)
            {
                asked[part] = true;
                foreach (var (supply, _) in fits[part])
                {
                    if (left[supply] <= 0) continue;
                    int free = Math.Min(amount, left[supply]);
                    left[supply] -= free;
                    given[part, supply] += free;
                    return free;
                }
                // Another part may do with something else
                foreach (var (supply, _) in fits[part])
                {
                    for (int other = 0; other < parts.Length; other++)
                    {
                        if (asked[other] || given[other, supply] == 0) continue;
                        int moved = Take(other, Math.Min(amount, given[other, supply]), asked);
                        if (moved == 0) continue;
                        given[other, supply] -= moved;
                        given[part, supply] += moved;
                        return moved;
                    }
                }
                return 0;
            }
        }

        // ---- In words ----

        readonly Dictionary<int, string> names = new();

        string NameOf(CraftPart part)
        {
            if (names.TryGetValue(part.Place, out string name)) return name;
            if (part.Ingredient.ResolvedItemStack is ItemStack exact && part.Ingredient.MatchingType == EnumRecipeMatchType.Exact) name = exact.GetName();
            else
            {
                // Any of these will do: called by the name of the page they share, else by the first two of them
                var titles = recipes.HeldFor(part.Ingredient).Select(recipes.TitleOf).Distinct().OrderBy(title => title, StringComparer.CurrentCulture).ToList();
                name = titles.Count == 0 ? recipes.PictureOf(part.Ingredient) is ItemStack picture ? recipes.TitleOf(picture) : "?" : string.Join(" / ", titles.Take(2)) + (titles.Count > 2 ? " ..." : "");
            }
            return names[part.Place] = name;
        }

        /// <summary>Names can change when more was found.</summary>
        public void Forget() => names.Clear();

        static float LitresOf(ItemStack stack, int count) => BlockLiquidContainerBase.GetContainableProps(stack) is { ItemsPerLitre: > 0 } props ? count / props.ItemsPerLitre : 0;

        /// <summary>What is missing, or how many can be made.</summary>
        public string Describe(CraftOption option)
        {
            if (option.Times > 0)
            {
                int count = (int)Math.Min(int.MaxValue, (long)option.Times * option.Size);
                float made = LitresOf(option.Output, count);
                return made > 0 ? Lang.Get("research:craft-litres", Math.Round(made, 2)) : Lang.Get("research:craft-count", count);
            }
            if (option.LacksLiquid) return Lang.Get("research:craft-missing", new ItemStack(option.Way.Liquid).GetName());
            string name = NameOf(option.Missing);
            float litres = option.Missing.Ingredient.ResolvedItemStack is ItemStack stack ? LitresOf(stack, option.Lacks) : 0;
            if (litres > 0) return Lang.Get("research:craft-missing-litres", name, Math.Round(litres, 2));
            return option.Lacks > 1 ? Lang.Get("research:craft-missing-more", name, option.Lacks) : Lang.Get("research:craft-missing", name);
        }

        /// <summary>Where it is made.</summary>
        public static string PlaceOf(CraftOption option) => Lang.Get("research:craft-at-" + (option.AtBench ? "bench" : option.Way.Kind));
    }
}

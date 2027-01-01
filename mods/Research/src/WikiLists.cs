using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    public static partial class WikiTables
    {
        const int SeaLevelStep = 5;

        static string List(IEnumerable<string> lines) => string.Join("\n", lines.Select(line => "- " + line));

        static string Percent(double share) => Number(share * 100);

        static string Range(double low, double high) => Number(low) == Number(high) ? Number(low) : Text("range", Number(low), Number(high));

        // ---- Where things are ----

        /// <summary>The thing with a page that stands for a block of the world, or the block itself.</summary>
        static ItemStack ThingFor(ICoreClientAPI capi, string code)
        {
            Block block = capi.World.GetBlock(new AssetLocation(code));
            if (block == null) return null;
            Block felled = block.Code.Path.Contains("-grown-") ? capi.World.GetBlock(block.Code.CopyWithPath(block.Code.Path.Replace("-grown-", "-placed-"))) : null;
            return new ItemStack(felled ?? block);
        }

        static string PlaceName(ICoreClientAPI capi, WikiPlace place)
        {
            if (place.Kind == WikiPlace.Ore && place.Code != null && Lang.GetIfExists("ore-" + place.Code) is string ore) return ore;
            if (place.Kind == WikiPlace.Tree) return TreeName(capi, place);
            // Wild crops go by "growing" and "mature"
            Block block = capi.World.GetBlock(new AssetLocation(place.Block));
            if (block?.CropProps != null) return Lang.GetIfExists("research:crop-" + block.Variant["type"]) ?? Title(block.Variant["type"]);
            string name = ThingFor(capi, place.Block)?.GetName() ?? place.Block;
            // It takes the name of the rock it lies in
            if (block?.FirstCodePart() == "crackedrock") return Text("cracked");
            // "Peat (Sparse grass)" and "Lupine (Blue)": how much grass grows on it and the colour don't matter here
            return place.Group == "soil" || place.Kind == WikiPlace.Plant ? Regex.Replace(name, @"\s*\([^)]*\)$", "") : name;
        }

        /// <summary>"Oak log" and "Green bamboo segment" without the piece.</summary>
        static string TreeName(ICoreClientAPI capi, WikiPlace place)
        {
            Block block = capi.World.GetBlock(new AssetLocation(place.Block));
            return (block?.Variant["wood"] is string wood ? Lang.GetIfExists("material-" + wood) : null) ?? ThingFor(capi, place.Block)?.GetName() ?? place.Block;
        }

        static string Title(string code) => string.IsNullOrEmpty(code) ? code : char.ToUpper(code[0]) + code.Substring(1);

        static string RockNames(IEnumerable<string> rocks) => string.Join(", ", rocks.Select(rock => Lang.Get("rock-" + rock)).OrderBy(name => name, StringComparer.CurrentCulture)).ToLowerInvariant();

        /// <summary>Heat, rain and woods, for places that share a name.</summary>
        static List<string> Climate(List<WikiPlace> places)
        {
            var parts = new List<string>();
            float cold = places.Min(place => place.MinTemp), warm = places.Max(place => place.MaxTemp), dry = places.Min(place => place.MinRain), wet = places.Max(place => place.MaxRain);
            if (cold > WikiPlace.Coldest && warm < WikiPlace.Warmest) parts.Add(Lang.Get("research:creature-between", Number(cold), Number(warm)));
            else if (cold > WikiPlace.Coldest) parts.Add(Lang.Get("research:creature-above", Number(cold)));
            else if (warm < WikiPlace.Warmest) parts.Add(Lang.Get("research:creature-below", Number(warm)));
            if (dry > 0.01 && wet < 0.99) parts.Add(Text("rain-between", Percent(dry), Percent(wet)));
            else if (dry > 0.01) parts.Add(Text("rain-above", Percent(dry)));
            else if (wet < 0.99) parts.Add(Text("rain-below", Percent(wet)));
            if (places.Min(place => place.MinForest) >= 0.2) parts.Add(Text("forest"));
            else if (places.Max(place => place.MaxForest) <= 0.5) parts.Add(Text("open"));
            var spots = places.Select(place => place.Where).Distinct().ToList();
            if (!spots.Contains(null)) parts.AddRange(spots.Select(spot => Text("where-" + spot)));
            return parts;
        }

        static string DepthOf(ICoreClientAPI capi, WikiPlace place)
        {
            int sea = capi.World.SeaLevel;
            string Down(double least, double most)
            {
                least = Math.Max(0, Math.Round(least / SeaLevelStep) * SeaLevelStep);
                most = Math.Round(Math.Min(sea, most) / SeaLevelStep) * SeaLevelStep;
                return least < SeaLevelStep ? Text("depth-upto", Number(Math.Max(SeaLevelStep, most))) : Text("depth", Number(least), Number(most));
            }
            return place.Depth switch
            {
                WikiDepth.Surface or WikiDepth.SeaLevel => Down((1 - place.To) * sea, (1 - place.From) * sea),
                WikiDepth.BlocksDown => place.To < 1 ? Text("depth-top") : Math.Round(place.From) == Math.Round(place.To) ? Text("depth-under") : Text("depth-below", Number(place.From), Number(place.To)),
                WikiDepth.WorldHeight => Text("depth-any"),
                _ => null
            };
        }

        static string OreLine(ICoreClientAPI capi, WikiPlace place)
        {
            var parts = new List<string>();
            if (place.Inside != null) parts.Add(Text("ores-inside", Lang.GetIfExists("ore-" + place.Inside) ?? place.Inside));
            if (place.Rocks.Count > 0) parts.Add(place.Rocks.Count > 10 ? Text("ores-most") : Text("ores-in", RockNames(place.Rocks)));
            if (place.BestRocks.Count > 0) parts.Add(Text("ores-best", RockNames(place.BestRocks)));
            if (DepthOf(capi, place) is string depth) parts.Add(depth);
            if (place.Width >= 30) parts.Add(Text("ores-wide", Number(Math.Round(place.Width / 10) * 10)));
            parts.AddRange(Climate(new List<WikiPlace> { place }));
            return string.Join("; ", parts);
        }

        /// <summary>The bits of an ore near the surface are a deposit of their own, "surfacecopper", with a name that says less.</summary>
        static bool IsSurface(WikiPlace place) => place.Code?.StartsWith("surface") == true;

        static string OreName(ICoreClientAPI capi, WikiPlace place)
        {
            string name = PlaceName(capi, place);
            if (place.Page != null && place.Page.StartsWith("item-") && capi.World.GetItem(new AssetLocation(place.Page.Substring("item-".Length))) is { } drop && WikiTopics.HasPage(capi, new ItemStack(drop))) return WikiTopics.Link(capi, new ItemStack(drop), name);
            return WikiTopics.Link(capi, ThingFor(capi, place.Block), name);
        }

        static string Ores(ICoreClientAPI capi, WikiTopics topics)
        {
            var places = topics.Places.Where(place => place.Kind == WikiPlace.Ore).ToList();
            if (places.Count == 0) return Text("unknown");
            var order = new[] { "metalore", "coal", "gem", "mineralore", "rock", "soil" };
            return Text("ores-intro", capi.World.SeaLevel) + string.Concat(places.GroupBy(place => order.Contains(place.Group) ? place.Group : "other").OrderBy(group => (Array.IndexOf(order, group.Key) + 10) % 10).Select(group =>
                "\n\n# " + Text("ores-" + group.Key) + "\n" + List(group.GroupBy(place => capi.World.GetBlock(new AssetLocation(place.Block))?.Variant["type"] is { } ore && place.Group == "metalore" ? ore : PlaceName(capi, place)).Select(same => same.OrderBy(place => IsSurface(place)).ToList()).OrderBy(same => PlaceName(capi, same[0]), StringComparer.CurrentCulture)
                    .Select(same => "**" + OreName(capi, same[0]) + ":** " + (group.Key == "soil" ? Text("depth-top") + "; " + string.Join("; ", Climate(same)) : string.Join(". " + Text("ores-also") + " ", same.Select(place => OreLine(capi, place)).Distinct()))))));
        }

        static readonly string[] NotPlants = { "loosestones", "looseboulders", "loosestick", "loosegears", "tallgrass", "stalagsection", "locustnest", "bonyremains", "glowworms", "flotsam", "meteorite", "fruittree" };

        static string PlantKind(string first) => first switch
        {
            "fruitingbush" or "crop" or "mushroom" or "flower" => first,
            "aquatic" or "aquaticplant" or "seaweed" or "waterlily" or "tallplant" or "reefblock" or "seashell" => "water",
            _ => "other"
        };

        static string Plants(ICoreClientAPI capi, WikiTopics topics)
        {
            var places = topics.Places.Where(place => place.Kind == WikiPlace.Plant).Select(place => (place, first: capi.World.GetBlock(new AssetLocation(place.Block))?.FirstCodePart())).Where(one => one.first != null && !NotPlants.Contains(one.first)).ToList();
            if (places.Count == 0) return Text("unknown");
            var order = new[] { "fruitingbush", "crop", "mushroom", "flower", "water", "other" };
            return Text("plants-intro") + string.Concat(places.GroupBy(one => PlantKind(one.first)).OrderBy(group => Array.IndexOf(order, group.Key)).Select(group =>
                "\n\n# " + Text("plants-" + group.Key) + "\n" + List(group.Select(one => one.place).GroupBy(place => PlaceName(capi, place)).OrderBy(same => same.Key, StringComparer.CurrentCulture)
                    .Select(same => "**" + WikiTopics.Link(capi, ThingFor(capi, same.First().Block), same.Key) + ":** " + (Climate(same.ToList()) is { Count: > 0 } climate ? string.Join("; ", climate) : Text("anywhere"))))));
        }

        static string Trees(ICoreClientAPI capi, WikiTopics topics)
        {
            var places = topics.Places.Where(place => place.Kind == WikiPlace.Tree).ToList();
            if (places.Count == 0) return Text("unknown");
            return Text("trees-intro") + "\n\n" + List(places.GroupBy(place => PlaceName(capi, place)).OrderBy(same => same.Key, StringComparer.CurrentCulture)
                .Select(same => "**" + WikiTopics.Link(capi, ThingFor(capi, same.First().Block), same.Key) + ":** " + (Climate(same.ToList()) is { Count: > 0 } climate ? string.Join("; ", climate) : Text("anywhere"))));
        }

        /// <summary>Where a thing is found, for its own page, or null.</summary>
        public static string PlaceOf(ICoreClientAPI capi, WikiTopics topics, ItemStack stack)
        {
            string page = GuiHandbookItemStackPage.PageCodeForStack(stack), code = stack.Collectible.Code.ToString();
            var here = topics.Places.Where(place => place.Page == page || stack.Class == EnumItemClass.Block && place.Block != null && (place.Block == code || ThingFor(capi, place.Block)?.Collectible.Code.ToString() == code)).ToList();
            if (here.Count == 0) return null;
            var ores = here.Where(place => place.Kind == WikiPlace.Ore).ToList();
            if (ores.Count > 0) return List(ores.Select(place => OreLine(capi, place)).Distinct()) + "\n" + Text("ores-short") + " " + WikiTopics.Link(WikiTopicPage.Prefix + "table-ores", Text("ores"));
            var climate = Climate(here);
            string table = here[0].Kind == WikiPlace.Tree ? "trees" : "plants";
            return climate.Count == 0 ? null : List(climate) + "\n" + WikiTopics.Link(WikiTopicPage.Prefix + "table-" + table, Text(table));
        }

        // ---- Creatures ----

        static string Creatures(ICoreClientAPI capi, WikiTopics topics)
        {
            var known = topics.Creatures.ToDictionary(creature => creature.Code);
            if (known.Count == 0) return Text("unknown");
            var groups = WikiCreature.Groups(capi).Select(group => (group.Key, its: group.Select(type => known.GetValueOrDefault(type.Code.ToString())).Where(creature => creature != null).ToList())).Where(group => group.its.Count > 0).ToList();
            string Line((string Key, List<WikiCreature> its) group)
            {
                var parts = new List<string> { Text("creatures-health", Range(group.its.Min(one => one.Health), group.its.Max(one => one.Health))) };
                float strongest = group.its.Max(one => one.Damage);
                if (strongest > 0) parts.Add(Text("creatures-damage", Range(group.its.Where(one => one.Damage > 0).Min(one => one.Damage), strongest)));
                parts.AddRange(WikiCreature.Where(group.its.Where(one => one.Appears).ToList()));
                return "**" + WikiTopics.Link(WikiTopicPage.Prefix + "creature-" + group.Key, WikiCreature.GroupName(group.Key)) + ":** " + string.Join("; ", parts);
            }
            return Text("creatures-intro") + string.Concat(groups.GroupBy(group => group.its.Any(one => one.Hostile)).OrderByDescending(group => group.Key).Select(group =>
                "\n\n# " + Text(group.Key ? "creatures-hostile" : "creatures-others") + "\n" + List(group.Select(Line))));
        }

        static string Fish(ICoreClientAPI capi, WikiTopics topics)
        {
            string Bait(string tag) => Lang.GetIfExists("research:table-fish-" + tag);
            var known = topics.Creatures.ToDictionary(creature => creature.Code);
            var fish = capi.World.EntityTypes.Where(type => type.Class == "EntityFish" && type.Attributes?["baitTags"].Exists == true && WikiCreature.ItemOf(capi, type) != null)
                .GroupBy(type => (Group: WikiCreature.GroupOf(type), Baits: string.Join(", ", type.Attributes["baitTags"].AsArray<string>().Select(Bait).Where(name => name != null).Distinct())));
            return Text("fish-intro") + string.Concat(fish.GroupBy(group => group.Key.Group).Select(group => "\n\n# " + WikiCreature.GroupName(group.Key) + string.Concat(group.Select(same =>
                "\n" + Text("fish-baits", same.Key.Baits) + "\n" + List(same.GroupBy(WikiCreature.NameOf).OrderBy(one => one.Key, StringComparer.CurrentCulture).Select(one =>
                {
                    var its = one.Select(type => known.GetValueOrDefault(type.Code.ToString())).Where(creature => creature?.Appears == true).ToList();
                    string climate = WikiCreature.Where(its).FirstOrDefault();
                    string name = WikiTopics.Link(WikiTopicPage.Prefix + "creature-" + group.Key, one.Key);
                    return climate == null ? name : "**" + name + ":** " + climate;
                }))))));
        }

        // ---- Things ----

        static string Food(ICoreClientAPI capi)
        {
            FoodNutritionProperties Liquid(ItemStack stack) => BlockLiquidContainerBase.GetContainableProps(stack)?.NutritionPropsPerLitre;
            var plain = Things(capi).Where(stack => stack.Collectible is not BlockMeal).Select(stack => (stack, props: stack.Collectible.GetNutritionProperties(capi.World, stack, null))).Where(food => food.props?.Satiety > 0).ToList();
            var drinks = Things(capi).Select(stack => (stack, props: Liquid(stack))).Where(food => food.props != null && food.props.Satiety != 0).ToList();
            var meals = Things(capi).Select(stack => (stack, props: stack.ItemAttributes?["nutritionPropsWhenInMeal"].AsObject<FoodNutritionProperties>())).Where(food => food.props?.Satiety > 0).ToList();
            string Lines(IEnumerable<(ItemStack stack, FoodNutritionProperties props)> foods) => List(foods.GroupBy(food => (food.props.Satiety, food.props.Health)).OrderByDescending(same => same.Key.Satiety).Select(same =>
                "**" + Number(same.Key.Satiety) + "**" + (same.Key.Health == 0 ? "" : " (" + Text("food-health", (same.Key.Health > 0 ? "+" : "") + Number(same.Key.Health)) + ")") + ": " + Names(capi, same.Select(food => food.stack), 10, spelled: 6)));
            string Kinds(string title, List<(ItemStack stack, FoodNutritionProperties props)> foods) => foods.Count == 0 ? "" : "\n\n# " + Text("food-" + title) + string.Concat(foods.GroupBy(food => food.props.FoodCategory).OrderBy(kind => (int)kind.Key)
                .Select(kind => "\n**" + Lang.Get("foodcategory-" + kind.Key.ToString().ToLowerInvariant()) + "**\n" + Lines(kind)));
            return Text("food-intro") + Kinds("plain", plain) + Kinds("meal", meals) + Kinds("drink", drinks);
        }

        static string Light(ICoreClientAPI capi)
        {
            var lights = Things(capi).Select(stack => (stack, light: stack.Block?.GetLightHsv(capi.World.BlockAccessor, null, stack)[2] ?? stack.Collectible.LightHsv[2])).Where(one => one.light > 0);
            return Text("light-intro") + "\n\n" + List(lights.GroupBy(one => one.light).OrderByDescending(same => same.Key).Select(same => "**" + same.Key + ":** " + Names(capi, same.Select(one => one.stack), 10)));
        }

        static string Weapons(ICoreClientAPI capi)
        {
            var weapons = Things(capi).Where(stack => stack.Collectible.GetTool(new DummySlot(stack)) is EnumTool tool && (WikiFamilies.Weapons.Contains(tool) || tool == EnumTool.Knife)).ToList();
            string ByNumbers(IEnumerable<(ItemStack stack, string numbers, double order)> some) => List(some.GroupBy(one => one.numbers).OrderByDescending(same => same.First().order).Select(same =>
                "**" + same.Key + ":** " + string.Join(", ", same.DistinctBy(one => one.stack.GetName()).Take(8).Select(one => WikiTopics.Link(capi, one.stack)))));
            double Shot(ItemStack stack) => stack.ItemAttributes?["damage"].AsDouble() ?? 0;

            var melee = weapons.Where(stack => stack.Collectible.GetAttackPower(stack) > 0.5).Select(stack => (stack, Text("weapons-melee", Number(stack.Collectible.GetAttackPower(stack)), stack.Collectible.GetToolTier(new DummySlot(stack)), Math.Round(stack.Collectible.GetAttackRange(stack), 1).ToString(GlobalConstants.DefaultCultureInfo), stack.Collectible.GetMaxDurability(stack)), (double)stack.Collectible.GetAttackPower(stack)));
            var thrown = Things(capi).Where(stack => Shot(stack) != 0 && stack.Collectible is ItemSpear or ItemStone).Select(stack => (stack, Text("weapons-damage", Number(Shot(stack))), Shot(stack)));
            var shooters = weapons.Where(stack => stack.Collectible is ItemBow or ItemSling).Select(stack => (stack, Text("weapons-damage", Number(Shot(stack))), Shot(stack)));
            var arrows = Things(capi).Where(stack => stack.Collectible is ItemArrow || stack.Collectible.FirstCodePart() == "bullets").Select(stack => (stack, Text("weapons-adds", (Shot(stack) >= 0 ? "+" : "") + Number(Shot(stack))), Shot(stack)));
            return Text("weapons-intro") + "\n\n# " + Text("weapons-hand") + "\n" + ByNumbers(melee) + "\n\n# " + Text("weapons-thrown") + "\n" + ByNumbers(thrown)
                + "\n\n# " + Text("weapons-shooters") + "\n" + ByNumbers(shooters) + "\n\n# " + Text("weapons-arrows") + "\n" + ByNumbers(arrows);
        }

        // ---- Players and the world ----

        static string Classes(ICoreClientAPI capi)
        {
            var characters = capi.ModLoader.GetModSystem<CharacterSystem>();
            var made = capi.World.GridRecipes.Where(recipe => recipe.RequiresTrait != null && recipe.Output?.ResolvedItemStack != null).ToLookup(recipe => recipe.RequiresTrait, recipe => recipe.Output.ResolvedItemStack);
            string Describe(string code)
            {
                Trait trait = characters.traits.Find(one => one.Code == code);
                if (trait == null) return code;
                string does = string.Join(", ", (trait.Attributes ?? new()).Select(effect => Lang.Get(string.Format(GlobalConstants.DefaultCultureInfo, "charattribute-{0}-{1}", effect.Key, effect.Value))));
                if (does.Length == 0) does = Lang.GetIfExists("traitdesc-" + code) ?? "";
                var things = made[code].ToList();
                if (things.Count > 0) does += (does.Length > 0 ? ". " : "") + Text("classes-makes", Names(capi, things, 12));
                return "**" + Regex.Replace(Lang.Get("trait-" + code), "<[^>]*>|•", "").Trim() + "**" + (does.Length > 0 ? ": " + does : "");
            }
            return Text("classes-intro") + string.Concat(characters.characterClasses.Where(one => one.Enabled).Select(one =>
                "\n\n# " + Lang.Get("characterclass-" + one.Code) + "\n" + (one.Traits.Length == 0 ? Text("classes-none") : List(one.Traits.Select(Describe)))));
        }

        static string Settings(ICoreClientAPI capi)
        {
            var settings = capi.ModLoader.Mods.SelectMany(mod => mod.WorldConfig?.WorldConfigAttributes ?? Array.Empty<WorldConfigurationAttribute>()).DistinctBy(setting => setting.Code).ToList();
            string Name(string code) => Lang.GetIfExists("worldattribute-" + code) ?? code;
            string Line(WorldConfigurationAttribute setting)
            {
                string now = capi.World.Config[setting.Code]?.ToString() ?? setting.Default ?? "";
                string line = "**" + Name(setting.Code) + ":** " + (setting.valueToHumanReadable(now) ?? now);
                // Some end in a note on how the text is laid out on the screen where the world is made
                string about = Lang.GetIfExists("worldattribute-" + setting.Code + "-desc");
                return about == null ? line : line + ". " + Regex.Replace(about, @"\s+", " ").Trim();
            }
            return Text("settings-intro") + string.Concat(settings.GroupBy(setting => setting.Category ?? "").Select(group =>
                "\n\n# " + (Lang.GetIfExists("worldconfig-category-" + group.Key) ?? Title(group.Key)) + "\n" + List(group.Select(Line))));
        }

        static string Controls(ICoreClientAPI capi)
        {
            var keys = capi.Input.HotKeys?.Values.Where(key => key.CurrentMapping != null && !string.IsNullOrEmpty(key.Name)) ?? Enumerable.Empty<HotKey>();
            return Text("controls-intro") + string.Concat(keys.GroupBy(key => key.KeyCombinationType).OrderBy(group => (int)group.Key).Select(group =>
                Lang.GetIfExists("research:table-controls-" + group.Key.ToString().ToLowerInvariant()) is not string title ? "" : "\n\n# " + title + "\n" + List(group.Select(key => key.Name + ": **" + key.CurrentMapping + "**").Distinct())));
        }

        // ---- Pages with a list of their own ----

        /// <summary>A page for each kind of trader, with everything they may have on offer.</summary>
        public static IEnumerable<WikiTraderPage> Traders(ICoreClientAPI capi)
        {
            var kinds = capi.World.EntityTypes.Where(type => type?.Attributes?["tradePropsFile"].AsString() != null).GroupBy(type => AssetLocation.Create(type.Attributes["tradePropsFile"].AsString(), type.Code.Domain).WithPathAppendixOnce(".json"));
            foreach (var kind in kinds)
            {
                TradeProperties goods;
                try { goods = capi.Assets.TryGet(kind.Key)?.ToObject<TradeProperties>(); }
                catch (Exception) { goods = null; }
                if (goods == null) continue;
                string name = WikiNames.Shared(kind.Select(WikiCreature.NameOf).Distinct().ToList());
                bool story = kind.All(type => type.Class != "EntityTrader");
                yield return new WikiTraderPage(kind.Select(type => type.Code.ToString()).ToHashSet(), "goods-" + kind.Key.Path.Split('/')[^1].Split('.')[0], Text("goods", name), "", () => (story ? Lang.Get("research:wiki-spoilers") + "\n\n" : "") + Goods(capi, goods), story ? WikiTopicPage.StoryTab : "wikitopic");
            }
        }

        /// <summary>A page for each tale that books, tapestries and the like tell bit by bit.</summary>
        public static IEnumerable<GuiHandbookPage> Lore(ICoreClientAPI capi)
        {
            // Which tales the player has a piece of, by the game's own journal of them
            var told = AccessTools.FieldRefAccess<ModJournal, Journal>("ownJournal");
            foreach (var (_, tale) in capi.Assets.GetMany<JournalAsset>(capi.Logger, "config/lore/"))
            {
                if (tale.Code == null || tale.Title == null || tale.Pieces == null) continue;
                yield return new WikiTopicPage("lore-" + tale.Code, Text("lore", Lang.Get(tale.Title)), "", () => Lang.Get("research:wiki-spoilers") + "\n\n" + Text("lore-intro", tale.Pieces.Length) + "\n\n"
                    + string.Join("\n\n", tale.Pieces.Select(piece => Lang.Get(piece).Replace("___NEWPAGE___", "").Trim())), WikiTopicPage.StoryTab)
                    { OpensWhen = _ => capi.ModLoader.GetModSystem<ModJournal>() is ModJournal lore && told(lore)?.Entries?.Any(entry => entry?.LoreCode == tale.Code) == true };
            }
        }

        static string Goods(ICoreClientAPI capi, TradeProperties goods)
        {
            string Offers(TradeList offers) => List((offers?.List ?? Array.Empty<TradeItem>()).Where(offer => offer.Resolve(capi.World, "research wiki", false)).Select(offer => (offer, stack: offer.ResolvedItemstack)).GroupBy(one => (one.stack.StackSize, one.offer.Price?.avg, one.offer.Price?.var, one.stack.Collectible.FirstCodePart(), one.stack.Class))
                .Select(same => (same.First().offer.Price, text: (same.Key.StackSize > 1 ? same.Key.StackSize + " × " : "") + string.Join(", ", same.DistinctBy(one => one.stack.GetName()).Take(12).Select(one => WikiTopics.Link(capi, one.stack))) + (same.DistinctBy(one => one.stack.GetName()).Count() is > 12 and var all ? ", " + Text("goods-more", all - 12) : ""), Name: same.First().stack.GetName()))
                .OrderBy(line => line.Name, StringComparer.CurrentCulture).Select(line => line.text + ": " + Price(line.Price)));
            return Text("goods-intro", goods.Selling?.MaxItems ?? 0, goods.Buying?.MaxItems ?? 0, Range(goods.Money.avg - goods.Money.var, goods.Money.avg + goods.Money.var))
                + "\n\n# " + Text("goods-sells") + "\n" + Offers(goods.Selling) + "\n\n# " + Text("goods-buys") + "\n" + Offers(goods.Buying);
        }

        static string Price(NatFloat price)
        {
            if (price == null) return "?";
            // What the trader asks is a whole number of at least one
            double low = Math.Max(1, Math.Round(price.avg - price.var)), high = Math.Max(1, Math.Round(price.avg + price.var));
            return high == 1 ? Text("gear") : Text("gears", low == high ? Number(low) : Text("range", Number(low), Number(high)));
        }
    }

    /// <summary>What a kind of trader deals in.</summary>
    public class WikiTraderPage : WikiTopicPage
    {
        /// <summary>The codes of the people who trade so.</summary>
        public HashSet<string> Kinds { get; }

        public WikiTraderPage(HashSet<string> kinds, string code, string title, string searchText, System.Func<string> body, string category) : base(code, title, searchText, body, category)
        {
            Kinds = kinds;
            OpensWhen = seen => kinds.Any(seen.Met);
        }
    }

    /// <summary>Clothes that belong together, from hat to shoes.</summary>
    public class WikiClothesPage : WikiTopicPage
    {
        /// <summary>What only says what clothes are made of doesn't make them a set.</summary>
        static readonly HashSet<string> Materials = new() { "fur", "silver", "leather", "heavy", "embroidered", "gold", "bronze", "copper", "linen", "gear" };
        const int Least = 3;

        readonly List<ItemStack> clothes;

        WikiClothesPage(string code, string title, List<ItemStack> clothes) : base("clothes-" + code, title, string.Join(" ", clothes.Select(stack => stack.GetName())), null, WikiFamilies.CategoryPrefix + "clothing")
        {
            this.clothes = clothes;
            OpensWhen = seen => clothes.Any(seen.Found);
        }

        /// <summary>The body part and the set in the code of a garment: "clothes-foot-hunter-boots", or "clothes-nadiya-foot-hunter" for the people of one place.</summary>
        static (string Part, string Set) Split(CollectibleObject thing)
        {
            string[] parts = thing.Code.Path.Split('-');
            string part = thing.Attributes?["clothescategory"].AsString() ?? "";
            if (parts[0] != "clothes" || parts.Length < 3 || part.Length == 0) return default;
            return parts[1] == part ? (part, parts[2]) : parts.Length > 3 && parts[2] == part ? (part, parts[1] + "-" + parts[3]) : default;
        }

        public static List<WikiClothesPage> All(ICoreClientAPI capi)
        {
            var clothes = (ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks") ?? Array.Empty<ItemStack>()).Where(stack => stack.Item != null).Select(stack => (stack, its: Split(stack.Collectible))).Where(one => one.its.Set != null && !Materials.Contains(one.its.Set)).ToList();
            var sets = clothes.Select(one => one.its.Set).ToHashSet();
            // "merchants-hat" goes with "merchant-shoes"
            string Set(string set) => set.EndsWith('s') && sets.Contains(set.Substring(0, set.Length - 1)) ? set.Substring(0, set.Length - 1) : set;
            var found = clothes.GroupBy(one => one.stack.Collectible.Code.Domain + "-" + Set(one.its.Set)).Where(set => set.Select(one => one.its.Part).Distinct().Count() >= Least)
                .Select(set => (set.Key, Name: Name(set.Select(one => one.stack.GetName()).ToList(), set.Key), Clothes: set.Select(one => one.stack).ToList())).ToList();
            // Sets with the same name are numbered
            return found.GroupBy(set => set.Name).SelectMany(same => same.Select((set, i) => new WikiClothesPage(set.Key, Lang.Get("research:clothes-title", same.Count() > 1 ? set.Name + " " + (i + 1) : set.Name), set.Clothes))).ToList();
        }

        /// <summary>What most of the names have in common, or else the code.</summary>
        static string Name(List<string> names, string code)
        {
            string shared = WikiNames.Shared(names);
            if (!names.Contains(shared)) return shared;
            string word = code.Split('-')[^1];
            return char.ToUpper(word[0]) + word.Substring(1);
        }

        public bool Holds(ItemStack stack) => clothes.Any(one => one.Collectible == stack.Collectible);

        public override RichTextComponentBase[] Parts(ICoreClientAPI capi, ActionConsumable<string> openPage, Uncovered seen = null)
        {
            var clothes = seen == null ? this.clothes : this.clothes.Where(seen.Found).ToList();
            var parts = VtmlUtil.Richtextify(capi, "<strong>" + Title + "</strong>\n", CairoFont.WhiteSmallishText()).ToList();
            parts.Add(new ClearFloatTextComponent(capi, 7));
            parts.Add(new WikiListTile(capi, clothes, stack => openPage(Wiki.PageOf(capi, stack))));
            parts.Add(new ClearFloatTextComponent(capi, 7));

            string Number(double value) => Math.Round(value, 1).ToString(GlobalConstants.DefaultCultureInfo);
            double Warmth(ItemStack stack) => stack.ItemAttributes?["warmth"].AsDouble() ?? 0;
            var lines = clothes.Select(stack => "- " + WikiTopics.Link(capi, stack) + (Warmth(stack) > 0 ? ": " + Lang.Get("research:clothes-warmth", Number(Warmth(stack))) : ""));
            string text = Lang.Get("research:clothes-total", Number(clothes.GroupBy(stack => Split(stack.Collectible).Part).Sum(part => part.Max(Warmth)))) + "\n\n" + string.Join("\n", lines);
            if (clothes.Count < this.clothes.Count) text += "\n\n" + Uncovered.Grey(Lang.Get("research:part-kinds", this.clothes.Count - clothes.Count));
            var wearers = capi.ModLoader.GetModSystem<CharacterSystem>().characterClasses.Where(one => one.Enabled && one.Gear?.Count(gear => this.clothes.Any(stack => stack.Collectible.Code.Equals(gear.Code))) >= Least).Select(one => Lang.Get("characterclass-" + one.Code)).ToList();
            if (wearers.Count > 0) text += "\n\n" + Lang.Get("research:clothes-class", string.Join(", ", wearers));
            text += "\n\n" + Lang.Get("research:clothes-where");
            parts.AddRange(VtmlUtil.Richtextify(capi, WikiTopics.Format(text), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2)));
            return parts.ToArray();
        }
    }
}

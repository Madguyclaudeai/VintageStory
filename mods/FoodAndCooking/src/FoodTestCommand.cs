using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>
    /// /foodtest load, wait a few seconds, then /foodtest run. Works from the server console with nobody
    /// online: it cooks, prepares, dries and smokes high above spawn and writes PASS or FAIL lines, tagged
    /// [foodtest], to the server log. It moves the world's clock on, so use a throwaway world.
    /// </summary>
    public class FoodTestCommand
    {
        private const int Height = 30;

        private readonly ICoreServerAPI sapi;
        private readonly FoodSystem food;
        private int passed, failed, testY;

        public FoodTestCommand(ICoreServerAPI sapi, FoodSystem food)
        {
            this.sapi = sapi;
            this.food = food;
        }

        private IBlockAccessor Blocks => sapi.World.BlockAccessor;

        public void Register()
        {
            sapi.ChatCommands.Create("foodtest")
                .WithDescription("Tests the Food and cooking mod above spawn: load, wait, then run")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("load").HandleWith(_ => Load()).EndSubCommand()
                .BeginSubCommand("run").HandleWith(_ => Run()).EndSubCommand()
                .BeginSubCommand("harshsmoke").HandleWith(_ => HarshSmoke()).EndSubCommand()
                .BeginSubCommand("harshcheck").HandleWith(_ => HarshCheck()).EndSubCommand();
        }

        /// <summary>With nobody online the chunks around spawn would unload within seconds.</summary>
        private TextCommandResult Load()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize, cz = spawn.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions { KeepLoaded = true });
            return TextCommandResult.Success("Loading the chunks around spawn");
        }

        private TextCommandResult Run()
        {
            passed = failed = 0;
            foreach (Action part in new Action[] { TestSetup, TestPot, TestRating, TestSauces, TestPerks, TestPrepTable, TestFire, TestPlainFood, TestRoastingStick, TestFirepit, TestRack })
            {
                try
                {
                    part();
                }
                catch (Exception e)
                {
                    Check(part.Method.Name + " ran to the end", false, e.ToString());
                }
            }
            string result = passed + " passed, " + failed + " failed";
            Log("RESULT " + result);
            return TextCommandResult.Success(result);
        }

        private void Check(string what, bool ok, object got = null)
        {
            if (ok) passed++; else failed++;
            Log((ok ? "PASS " : "FAIL ") + what + (got == null ? "" : " (" + got + ")"));
        }

        private void Log(string text) => food.Mod.Logger.Notification("{0}", "[foodtest] " + text);

        private ItemStack Stack(string code, int size = 1)
        {
            var location = new AssetLocation(code);
            CollectibleObject collectible = (CollectibleObject)sapi.World.GetItem(location) ?? sapi.World.GetBlock(location);
            if (collectible == null) throw new ArgumentException("There is no " + code);
            return new ItemStack(collectible, size);
        }

        private ItemStack Food(string path, int size = 1) => Stack("foodandcooking:" + path, size);

        private void TestSetup()
        {
            Check("prep table recipes load", food.Prep.All.Count == 25, food.Prep.All.Count);
            Check("pan and spit recipes load", food.FireCooking.All.Count == 17, food.FireCooking.All.Count);
            int pans = sapi.GetSmithingRecipes().Count(r => r.Output.ResolvedItemstack?.Collectible is BlockFireCooker);
            Check("pans can be smithed from seven metals", pans == 7, pans);
            Check("raw meat dries and smokes", food.Rack.Dry(Stack("redmeat-raw")) != null && food.Rack.Smoke(Stack("redmeat-raw")) != null);
            Check("fruit dries", food.Rack.Dry(Stack("fruit-blueberry"))?.Output.Code.Path == "driedfruit");
            Check("edible mushrooms dry, poisonous ones don't",
                food.Rack.Dry(Stack("mushroom-fieldmushroom-normal")) != null && food.Rack.Dry(Stack("mushroom-flyagaric-normal")) == null);

            int patched = HarmonyLib.Harmony.GetAllPatchedMethods().Count(m => HarmonyLib.Harmony.GetPatchInfo(m).Owners.Contains("foodandcooking"));
            Check("eating and tooltips are patched", patched == 8, patched);

            int crafted = sapi.World.GridRecipes.Count(r => r.Output.ResolvedItemStack?.Collectible.Code.Domain == "foodandcooking");
            Check("prep table, rack and spit can be crafted", crafted >= 9, crafted);

            int animals = sapi.World.EntityTypes.Count(t => t.Server?.BehaviorsAsJsonObj?.Any(b =>
                b["code"].AsString() == "harvestable" && b["drops"].Token?.ToString().Contains("foodandcooking:intestines") == true) == true);
            Check("animals give intestines", animals > 0, animals + " kinds");

            string[] unnamed = sapi.World.Collectibles.Where(c => c.Code?.Domain == "foodandcooking")
                .Where(c => new ItemStack(c).GetName().Contains("foodandcooking:")).Select(c => c.Code.ToString()).ToArray();
            Check("everything has a name", unnamed.Length == 0, string.Join(", ", unnamed));
        }

        private CookingRecipe Cook(params ItemStack[] pot) => sapi.GetCookingRecipes().FirstOrDefault(r => r.CooksInto == null && r.Matches(pot));

        private ItemStack Water(float litres)
        {
            ItemStack water = Stack("waterportion");
            water.StackSize = (int)(litres * BlockLiquidContainerBase.GetContainableProps(water).ItemsPerLitre);
            return water;
        }

        private void TestPot()
        {
            void Expect(string code, params ItemStack[] pot)
            {
                CookingRecipe recipe = Cook(pot);
                string name = recipe?.GetOutputName(sapi.World, pot);
                Check("pot makes " + code + " from " + string.Join(" + ", pot.Select(s => s.Collectible.Code.Path)),
                    recipe?.Code == code && !name.Contains("ingredient-"), recipe?.Code + ": " + name);
            }

            Expect("soup", Water(1), Food("choppedveg"), Stack("redmeat-raw"), Food("seasoning-herb"));
            Expect("soup", Water(1), Stack("vegetable-carrot"), Food("sausage-raw"), Stack("salt"));
            Expect("soup", Water(1), Food("driedmushroom"), Food("smokedmeat-poultry"));
            Expect("soup", Water(1), Stack("vegetable-carrot"), Stack("vegetable-onion"));
            Expect("meatystew", Food("sausage-raw"), Food("sausage-raw"), Food("choppedveg"), Food("seasoning-wild"));
            Expect("meatystew", Stack("redmeat-raw"), Stack("redmeat-raw"), Stack("vegetable-turnip"));
            Expect("vegetablestew", Food("choppedveg"), Stack("vegetable-carrot"), Food("driedmushroom"), Stack("salt"));
            Expect("porridge", Stack("grain-spelt"), Stack("grain-spelt"), Food("driedfruit"), Food("seasoning-herb"));
            Expect("scrambledeggs", Stack("egg-chicken-raw"), Stack("egg-chicken-raw"), Food("choppedveg"), Stack("salt"));
            Expect("dumplings", Water(1), Food("dumpling-meat-raw"), Food("dumpling-vegetable-raw"), Food("seasoning-herb"));
            Expect("dumplings", Water(2), Food("dumpling-meat-raw", 2), Food("choppedveg", 2));
        }

        private MealRating RateBowl(string recipe, params ItemStack[] contents)
        {
            ItemStack bowl = Stack("bowl-blue-meal");
            ((BlockMeal)bowl.Block).SetContents(recipe, bowl, contents, 1);
            return food.Rater.RateMeal(sapi.World, bowl, ((BlockMeal)bowl.Block).GetNonEmptyContents(sapi.World, bowl));
        }

        private void TestRating()
        {
            void Expect(string what, MealRating rating, string dish, int level, params string[] perks)
            {
                string got = rating == null ? "nothing" : rating.Dish + " level " + rating.Level + " " + string.Join("+", rating.Perks.Select(p => p.Code));
                Check(what, rating != null && rating.Dish == dish && rating.Level == level && rating.Perks.Select(p => p.Code).SequenceEqual(perks), got);
            }

            Expect("plain carrot soup is level 1", RateBowl("soup", Water(1), Stack("vegetable-carrot")), "soup/vegetable-carrot", 1, "warming");
            Expect("three ingredients make level 2", RateBowl("soup", Water(1), Stack("vegetable-carrot"), Stack("vegetable-onion"), Stack("redmeat-raw")),
                "soup/redmeat", 2, "warming");
            Expect("the order in the pot makes no new dish", RateBowl("soup", Water(1), Stack("redmeat-raw"), Stack("vegetable-onion"), Stack("vegetable-carrot")),
                "soup/redmeat", 2, "warming");
            Expect("five ingredients and salt make level 4", RateBowl("soup", Water(1), Food("choppedveg"), Food("sausage-raw"), Stack("salt")),
                "soup/choppedveg", 4, "spiced", "warming");
            Expect("fish stew", RateBowl("meatystew", Stack("fish-raw"), Stack("fish-raw"), Stack("vegetable-onion")), "meatystew/fish", 1, "deepbreath", "hearty");
            Expect("fried sausage", food.Rater.RateFood(Food("sausage-cooked")), "sausage", 2, "spiced");
            Expect("marinated fish", food.Rater.RateFood(Food("preparedmeat-marinated-fish-cooked")), "marinatedmeat/preparedmeat-marinated-fish", 3, "deepbreath", "spiced");
            Expect("pemmican", food.Rater.RateFood(Food("pemmican")), "pemmican", 2, "hearty", "quick");
            Expect("bread counts as a dish", food.Rater.RateFood(Stack("bread-spelt-perfect")), "bread-spelt-perfect", 1);
            Check("a stick is not a dish", food.Rater.RateFood(Stack("stick")) == null);
        }

        private void TestSauces()
        {
            SaucePairings pairings = food.Pairings;
            Check("six sauces have pairings, with kinds that exist", pairings.Sauces.Count() == 6
                && pairings.Sauces.All(s => sapi.World.GetItem(new AssetLocation(s)) is ItemSauce && pairings.LikedBy(s).Any() && pairings.LikedBy(s).All(pairings.Kinds.Contains)), string.Join(", ", pairings.Sauces));
            string[] lonely = pairings.Kinds.Where(k => !pairings.Sauces.Any(s => pairings.Fits(s, k))).ToArray();
            Check("every kind of food has a sauce that suits it", lonely.Length == 0, string.Join(", ", lonely));
            var texts = pairings.Kinds.Select(FoodText.KindKey).Concat(pairings.Sauces.Select(FoodText.SauceKey)).Where(k => Lang.Get(k) == k).ToArray();
            Check("sauces and kinds have names", texts.Length == 0, string.Join(", ", texts));

            void Kind(string expected, ItemStack stack) => Check(stack.Collectible.Code.Path + " is " + expected, string.Join("+", pairings.KindsOf(new[] { stack })) == expected, string.Join("+", pairings.KindsOf(new[] { stack })));
            Kind("redmeat", Stack("redmeat-cooked"));
            Kind("game", Food("preparedmeat-marinated-bushmeat-cooked"));
            Kind("poultry", Food("smokedmeat-poultry"));
            Kind("fish", Food("preparedmeat-seasoned-fish-cooked"));
            Kind("vegetable", Food("roastroots-cooked"));
            Kind("sweet", Food("dish-berrypancakes"));
            ItemStack skewer = Food("dish-meatskewer");
            food.Rater.MarkDish(skewer, new[] { Stack("poultry-raw"), Stack("vegetable-carrot") });
            Kind("poultry", skewer);

            // The way a click in the inventory does it: the sauce is on the mouse, the food in the slot.
            ItemStack Pour(ItemStack onto, string sauce, int portions, out int left)
            {
                var slot = new DummySlot(onto);
                var hand = new DummySlot(Food("sauce-" + sauce, portions));
                int fits = onto.Collectible.GetMergableQuantity(onto, hand.Itemstack, EnumMergePriority.DirectMerge);
                if (fits > 0)
                {
                    var op = new ItemStackMoveOperation(sapi.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, portions);
                    slot.ActivateSlot(hand, ref op);
                }
                left = hand.StackSize;
                return slot.Itemstack;
            }

            ItemStack meat = Pour(Stack("redmeat-cooked", 6), "gravy", 3, out int rest);
            Check("two portions cover six pieces", SaucePairings.On(meat) == "foodandcooking:sauce-gravy" && rest == 1 && meat.StackSize == 6, rest + " left");
            Pour(meat, "onion", 3, out rest);
            Check("one sauce is enough", SaucePairings.On(meat) == "foodandcooking:sauce-gravy" && rest == 3);
            Check("too little sauce is not used up", SaucePairings.On(Pour(Stack("redmeat-cooked", 9), "gravy", 2, out rest)) == null && rest == 2);
            Check("raw food takes no sauce", SaucePairings.On(Pour(Stack("redmeat-raw"), "gravy", 1, out rest)) == null && rest == 1);
            Check("nor does a stick", SaucePairings.On(Pour(Stack("stick"), "gravy", 1, out rest)) == null && rest == 1);
            ItemStack more = Food("sauce-gravy", 3);
            Check("sauce still stacks with sauce", more.Collectible.GetMergableQuantity(more, Food("sauce-gravy", 2), EnumMergePriority.DirectMerge) == 2);
            ItemStack plain = Stack("redmeat-cooked");
            Check("sauced and plain meat stay apart", plain.Collectible.GetMergableQuantity(plain, meat, EnumMergePriority.DirectMerge) == 0);

            void Rates(string what, MealRating rating, string dish, int level, int plainLevel, bool perks)
            {
                Check(what, rating.Dish == dish && rating.Level == level && rating.PlainLevel == plainLevel && rating.Perks.Count > 0 == perks,
                    rating.Dish + " level " + rating.Level + ", " + rating.PlainLevel + " without the match, " + string.Join("+", rating.Perks.Select(p => p.Code)));
            }
            Rates("plain meat gives no perks", food.Rater.RateFood(plain), "redmeat", 1, 1, false);
            Rates("with a good sauce it does", food.Rater.RateFood(meat), "redmeat+foodandcooking:sauce-gravy", 3, 2, true);
            Rates("another sauce still counts as seasoning", food.Rater.RateFood(Pour(Stack("redmeat-cooked"), "herb", 1, out _)), "redmeat", 2, 2, true);

            ItemStack Bowl(params ItemStack[] contents)
            {
                ItemStack bowl = Stack("bowl-blue-meal");
                ((BlockMeal)bowl.Block).SetContents("meatystew", bowl, contents, 1);
                return bowl;
            }
            MealRating RateBowlOf(ItemStack bowl) => food.Rater.RateMeal(sapi.World, bowl, ((BlockMeal)bowl.Block).GetNonEmptyContents(sapi.World, bowl));
            ItemStack Stew() => Bowl(Stack("bushmeat-raw"), Stack("bushmeat-raw"), Stack("vegetable-carrot"));
            MealRating without = RateBowlOf(Stew());
            ItemStack sauced = Pour(Stew(), "berry", 1, out rest);
            Rates("a bowl of stew takes a sauce", RateBowlOf(sauced), without.Dish + "+foodandcooking:sauce-berry", without.Level + 3, without.Level + 2, true);
            foreach (string sauce in pairings.Sauces.Select(s => new AssetLocation(s).Path.Substring(6)))
            {
                MealRating any = RateBowlOf(Pour(Stew(), sauce, 1, out _));
                Check(sauce + " never makes a stew worse", any.Level > without.Level && any.Perks.Count >= without.Perks.Count, "level " + any.Level);
            }
            ItemStack best = Pour(Bowl(Food("choppedveg"), Food("sausage-raw"), Stack("salt"), Stack("redmeat-raw")), "gravy", 1, out _);
            Check("no meal gets past level five", RateBowlOf(best).Level == 5, RateBowlOf(best).Level);

            var eater = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(sapi.World.EntityTypes.First(t => t.Code.Path.Contains("chicken") || t.Code.Path.Contains("hare")));
            eater.Pos.SetPos(sapi.World.DefaultSpawnPosition.XYZ.AddCopy(0, Height, 0));
            sapi.World.SpawnEntity(eater);
            var state = new PlayerFoodState(eater, food.Config);
            string Tooltip(MealRating rating)
            {
                var text = new System.Text.StringBuilder();
                FoodText.AppendRating(text, rating, state, pairings);
                return text.ToString().Trim().Replace("\n", " | ");
            }
            string before = Tooltip(food.Rater.RateFood(meat));
            Check("the tooltip does not give an unknown match away", before.Contains("With Mushroom gravy") && !before.Contains("good match") && before.Contains(" II ("), before);
            var learned = food.Learn(state, food.Rater.RateFood(meat));
            Check("eating it teaches the match", learned.Count == 1 && learned[0] == ("redmeat", true));
            string after = Tooltip(food.Rater.RateFood(meat));
            Check("then the tooltip shows it", after.Contains("good match") && after.Contains(" III ("), after);
            Check("the second time is no news", food.Learn(state, food.Rater.RateFood(meat)).Count == 0);
            var stewed = food.Learn(state, RateBowlOf(sauced));
            Check("a stew teaches only what fits", stewed.Count == 1 && stewed[0] == ("game", true), string.Join(", ", stewed));
            learned = food.Learn(state, food.Rater.RateFood(Pour(Stack("fish-cooked"), "gravy", 1, out _)));
            Check("a poor match is remembered too", learned.Count == 1 && learned[0] == ("fish", false));
            string summary = food.Summary(eater);
            Check("the summary lists what was tried", summary.Contains("Mushroom gravy: Goes well with red meat. Nothing special with fish.") && !summary.Contains("foodandcooking:"), FoodText.Sauces(state, pairings).Replace("\n", " | "));
            eater.Die(EnumDespawnReason.Removed);
        }

        private void TestPerks()
        {
            // Nobody is online, so a hen stands in for the player: the state only needs an entity.
            EntityProperties type = sapi.World.EntityTypes.First(t => t.Code.Path.Contains("chicken") || t.Code.Path.Contains("hare"));
            var eater = (EntityAgent)sapi.World.ClassRegistry.CreateEntity(type);
            eater.Pos.SetPos(sapi.World.DefaultSpawnPosition.XYZ.AddCopy(0, Height, 0));
            sapi.World.SpawnEntity(eater);

            var state = new PlayerFoodState(eater, food.Config);
            var applied = new Dictionary<string, float>();
            float before = eater.Stats.GetBlended("miningSpeedMul");
            Check("a first meal is a new dish", state.Eat(RateBowl("soup", Water(1), Food("choppedveg"), Stack("redmeat-raw"), Stack("salt"))));
            state.ApplyStats(state.Effects(), applied);
            float gain = eater.Stats.GetBlended("miningSpeedMul") - before;
            Check("a spiced soup speeds up mining by 15%", Math.Abs(gain - 0.15f) < 0.001f, gain);
            Check("the same meal again is not new", !state.Eat(RateBowl("soup", Water(1), Food("choppedveg"), Stack("redmeat-raw"), Stack("salt"))));

            state.Eat(food.Rater.RateFood(Food("sausage-cooked")));
            int level = state.Active.First(a => a.Code == "spiced").Level;
            Check("a plainer meal does not weaken a perk", level == 3, level);

            state.Eat(food.Rater.RateFood(Food("pemmican")));
            Check("no more than three perks at once", state.Active.Count == 3, state.Active.Count);

            for (int i = 0; i < 8; i++) state.Eat(new MealRating { Dish = "test" + i, Level = 1 });
            Check("dishes are counted", state.Dishes.Length == 11, state.Dishes.Length);
            Check("two milestones are reached", state.Reached.Count() == 2 && Math.Abs(state.Effects()["maxhealthExtraPoints"] - 1) < 0.001f);

            sapi.World.Calendar.Add(food.Config.PerkHours + 0.5f);
            state.ApplyStats(state.Effects(), applied);
            Check("perks run out", state.Active.Count == 0 && Math.Abs(eater.Stats.GetBlended("miningSpeedMul") - before) < 0.001f);
            Check("dishes stay", state.Dishes.Length == 11);
            Check("the summary has all its words", !food.Summary(eater).Contains("foodandcooking:"));
            eater.Die(EnumDespawnReason.Removed);
        }

        /// <summary>The height is looked up once: blocks placed there would raise it each time.</summary>
        private BlockPos Spot(int dx)
        {
            BlockPos pos = sapi.World.DefaultSpawnPosition.AsBlockPos;
            if (testY == 0) testY = Blocks.GetRainMapHeightAt(pos.X, pos.Z) + Height;
            pos.Y = testY;
            return pos.Add(dx, 0, 0);
        }

        private T Place<T>(string code, BlockPos pos) where T : BlockEntity
        {
            Blocks.SetBlock(0, pos);
            Blocks.SetBlock(Stack(code).Block.Id, pos);
            return Blocks.GetBlockEntity(pos) as T ?? throw new Exception(code + " has no block entity");
        }

        private void TestPrepTable()
        {
            BlockPos pos = Spot(0);
            var table = Place<BlockEntityPrepTable>("foodandcooking:preptable-north", pos);
            InventoryBase inv = table.Inventory;

            void Clear()
            {
                foreach (ItemSlot slot in inv) slot.Itemstack = null;
                inv[BlockEntityPrepTable.KnifeSlotId].Itemstack = Stack("knife-generic-copper");
            }

            foreach (PrepRecipe recipe in food.Prep.All)
            {
                Clear();
                table.SetJob(recipe.Job);
                // Two batches, slots filled back to front, different items where the recipe wants that.
                var used = new HashSet<AssetLocation>();
                for (int i = 0; i < recipe.Ingredients.Length; i++)
                {
                    PrepIngredient ingredient = recipe.Ingredients[i];
                    CollectibleObject pick = sapi.World.Collectibles.First(c => c.Code != null && ingredient.Accepts(c) && (!recipe.Distinct || used.Add(c.Code)));
                    ItemStack stack = new ItemStack(pick, ingredient.Quantity * 2);
                    if (ingredient.Litres > 0)
                    {
                        ItemStack content = new ItemStack(pick);
                        stack = Stack("woodbucket");
                        var bucket = (BlockLiquidContainerBase)stack.Block;
                        content.StackSize = (int)(ingredient.Litres * 2 * BlockLiquidContainerBase.GetContainableProps(content).ItemsPerLitre);
                        bucket.SetContent(stack, content);
                    }
                    inv[recipe.Ingredients.Length - 1 - i].Itemstack = stack;
                }

                int made = table.Prepare(null);
                ItemStack output = inv[BlockEntityPrepTable.OutputSlotId].Itemstack;
                bool usedUp = inv.Take(BlockEntityPrepTable.IngredientSlots).All(s => s.Empty
                    || s.Itemstack.Collectible is BlockLiquidContainerBase container && container.GetContent(s.Itemstack) == null);
                Check(recipe.Job + ": " + recipe.Code, made == 2 && usedUp && output?.Collectible == recipe.ResolvedOutput.Collectible && output.StackSize == recipe.Quantity * 2,
                    made + " batches, " + output?.StackSize + " " + output?.Collectible.Code.Path);
            }

            Clear();
            table.SetJob("chop");
            inv[BlockEntityPrepTable.KnifeSlotId].Itemstack = null;
            inv[0].Itemstack = Stack("redmeat-raw", 4);
            Check("no knife, no chopping", table.Prepare(null) == 0 && inv[0].StackSize == 4);

            Clear();
            for (int i = 0; i < 3; i++) inv[i].Itemstack = Stack("vegetable-carrot", 4);
            Check("three carrots are not three vegetables", table.Prepare(null) == 0);

            Clear();
            inv[0].Itemstack = Stack("mushroom-flyagaric-normal", 4);
            inv[1].Itemstack = Stack("vegetable-carrot", 4);
            inv[2].Itemstack = Stack("vegetable-onion", 4);
            Check("poisonous mushrooms are refused", table.Prepare(null) == 0);

            Clear();
            int room = Food("mincedmeat").Collectible.MaxStackSize;
            inv[0].Itemstack = Stack("redmeat-raw", 5);
            inv[BlockEntityPrepTable.OutputSlotId].Itemstack = Food("mincedmeat", room - 4);
            int fitted = table.Prepare(null);
            Check("adds to the output and stops when it is full", fitted == 2 && inv[0].StackSize == 3 && inv[BlockEntityPrepTable.OutputSlotId].StackSize == room,
                fitted + " batches, " + inv[0].StackSize + " left, " + inv[BlockEntityPrepTable.OutputSlotId].StackSize + " made");

            Clear();
            inv[0].Itemstack = Stack("redmeat-raw", 2);
            float old = Age(inv[0]);
            table.Prepare(null);
            float fresh = Freshness(inv[BlockEntityPrepTable.OutputSlotId]);
            Check("old meat makes old mince", old > 0.3f && fresh > 0.2f, "meat " + old + ", mince " + fresh);

            Clear();
            Blocks.SetBlock(0, pos);
        }

        /// <summary>A lit firepit with the pan or spit in it, and the ingredients in its cooking slots.</summary>
        private BlockEntityFirepit PlaceFire(string cooker, params ItemStack[] ingredients)
        {
            var fire = Place<BlockEntityFirepit>("firepit-lit", Spot(0));
            fire.inputStack = Food(cooker);
            for (int i = 0; i < ingredients.Length; i++) fire.otherCookingSlots[i].Itemstack = ingredients[i];
            return fire;
        }

        private ItemStack Milk(float litres)
        {
            ItemStack milk = Stack("milkportion");
            milk.StackSize = (int)(litres * BlockLiquidContainerBase.GetContainableProps(milk).ItemsPerLitre);
            return milk;
        }

        private static string Shown(ItemStack stack) => stack == null ? "nothing" : stack.StackSize + " " + stack.Collectible.Code.Path;

        private void TestFire()
        {
            foreach (PrepRecipe recipe in food.FireCooking.All)
            foreach (bool withOptional in new[] { true, false })
            {
                if (withOptional && !recipe.Ingredients.Any(i => i.Optional)) continue;

                // Two batches, slots filled back to front.
                var stacks = new List<ItemStack>();
                foreach (PrepIngredient ingredient in recipe.Ingredients.Where(i => withOptional || !i.Optional).Reverse())
                {
                    ItemStack stack = new ItemStack(sapi.World.Collectibles.First(c => c.Code != null && ingredient.Accepts(c)), ingredient.Quantity * 2);
                    if (ingredient.Litres > 0) stack.StackSize = (int)Math.Round(ingredient.Litres * 2 * BlockLiquidContainerBase.GetContainableProps(stack).ItemsPerLitre);
                    stacks.Add(stack);
                }
                BlockEntityFirepit fire = PlaceFire(recipe.Job == "fry" ? "fryingpan-copper" : "spit", stacks.ToArray());
                bool can = fire.canSmeltInput();
                string text = ((InventorySmelting)fire.Inventory).GetOutputText();
                fire.smeltItems();

                MealRating rating = food.Rater.RateFood(fire.outputStack);
                Check(recipe.Job + ": " + recipe.Code + (withOptional ? " with everything" : ""), can && fire.outputStack?.StackSize == recipe.Quantity * 2
                    && fire.outputStack.Collectible == recipe.ResolvedOutput.Collectible && fire.otherCookingSlots.All(s => s.Empty) && fire.inputStack != null
                    && (recipe.Code.StartsWith("sauce-") || rating?.Dish == "dish-" + recipe.Code && rating.Perks.Count > 0 && rating.Seasoned == withOptional)
                    && text.Contains(fire.outputStack.GetName()),
                    Shown(fire.outputStack) + ", " + rating?.Dish + " level " + rating?.Level + " " + string.Join("+", rating?.Perks.Select(p => p.Code) ?? Array.Empty<string>()) + ", " + text);
            }

            BlockEntityFirepit pan = PlaceFire("fryingpan-iron", Stack("egg-chicken-raw", 7));
            pan.smeltItems();
            Check("the pan makes four at most and keeps the rest", pan.outputStack.StackSize == 4 && pan.otherCookingSlots[0].StackSize == 3, Shown(pan.outputStack));
            pan.smeltItems();
            Check("the next round joins the first", pan.outputStack.StackSize == 7 && pan.otherCookingSlots[0].Empty, Shown(pan.outputStack));

            pan.otherCookingSlots[0].Itemstack = Stack("egg-chicken-raw", 2);
            pan.otherCookingSlots[1].Itemstack = Food("seasoning-herb", 2);
            string wait = ((InventorySmelting)pan.Inventory).GetOutputText();
            pan.smeltItems();
            Check("seasoned eggs wait until the plain ones are taken out", !pan.canSmeltInput() && pan.outputStack.StackSize == 7 && pan.otherCookingSlots[0].StackSize == 2, wait);
            pan.outputStack = null;
            Check("and are fried then", pan.canSmeltInput());

            pan = PlaceFire("fryingpan-iron", Stack("mushroom-flyagaric-normal", 2), Stack("fat"));
            Check("poisonous mushrooms are not fried", !pan.canSmeltInput(), ((InventorySmelting)pan.Inventory).GetOutputText());
            pan = PlaceFire("spit", Stack("egg-chicken-raw"));
            Check("the spit does not fry eggs", !pan.canSmeltInput(), ((InventorySmelting)pan.Inventory).GetOutputText());
            pan = PlaceFire("fryingpan-iron", Stack("flour-spelt", 5), Stack("egg-chicken-raw", 5), Milk(0.8f));
            pan.smeltItems();
            Check("the milk decides how many pancakes", pan.outputStack.StackSize == 2 && pan.otherCookingSlots[0].StackSize == 3 && pan.otherCookingSlots[2].StackSize == 30,
                Shown(pan.outputStack) + ", " + pan.otherCookingSlots[2].StackSize + " milk left");

            pan = PlaceFire("spit", Stack("poultry-raw"), Stack("vegetable-onion"), Stack("salt"));
            float old = Age(pan.otherCookingSlots[0]);
            pan.smeltItems();
            Check("old meat makes an old skewer", old > 0.3f && Freshness(pan.outputSlot) > 0.1f, old + " to " + Freshness(pan.outputSlot));
            Blocks.SetBlock(0, pan.Pos);
        }

        private static string Text(BlockEntityFirepit fire) => ((InventorySmelting)fire.Inventory).GetOutputText();

        /// <summary>Raw food waits for a spit or pan, and different foods cook side by side on it.</summary>
        private void TestPlainFood()
        {
            BlockEntityFirepit Straight(ItemStack stack)
            {
                var pit = Place<BlockEntityFirepit>("firepit-lit", Spot(0));
                pit.inputStack = stack;
                return pit;
            }

            // Whatever this world has it set to
            bool setting = sapi.World.Config.GetAsBool(FireFood.DirectCookingSetting);
            sapi.World.Config.SetBool(FireFood.DirectCookingSetting, false);
            var foods = sapi.World.Collectibles.Where(c => c.Code != null && FireFood.Cooked(sapi.World, new ItemStack(c)) != null).ToList();
            var wrong = new List<string>();
            foreach (CollectibleObject raw in foods)
            {
                BlockEntityFirepit pit = Straight(new ItemStack(raw));
                if (pit.canSmeltInput() || Text(pit) != Lang.Get("foodandcooking:cook-needscooker")) wrong.Add(raw.Code + " cooks on the fire");
                foreach (string cooker in new[] { "spit", "fryingpan-copper" })
                {
                    int most = Math.Min(raw.MaxStackSize, Food(cooker).ItemAttributes["maxContainerSlotStackSize"].AsInt());
                    ItemStack become = FireFood.Cooked(sapi.World, new ItemStack(raw));
                    pit = PlaceFire(cooker, new ItemStack(raw, most));
                    bool can = pit.canSmeltInput();
                    pit.smeltItems();
                    ItemStack cooked = pit.otherCookingSlots[0].Itemstack;
                    if (!can || cooked?.Collectible != become.Collectible || cooked.StackSize != most * become.StackSize) wrong.Add(raw.Code + " on " + cooker + ": " + Shown(cooked));
                }
            }
            Check("every raw food needs a spit or pan, and cooks on both", foods.Count > 50 && wrong.Count == 0, foods.Count + " foods" + (wrong.Count > 0 ? ": " : "") + string.Join(", ", wrong));
            Log("From " + string.Join(", ", foods.GroupBy(f => f.Code.Domain + ":" + f.FirstCodePart()).Select(g => g.Count() + " " + g.Key)));

            foreach (string code in new[] { "game:dough-spelt", "foodandcooking:flatbread-raw", "game:lime", "game:torch-basic-extinct-up" })
            {
                BlockEntityFirepit pit = Straight(Stack(code, 2));
                Check(code + " still goes straight on the fire", pit.canSmeltInput(), Text(pit));
            }

            sapi.World.Config.SetBool(FireFood.DirectCookingSetting, true);
            BlockEntityFirepit fire = Straight(Stack("redmeat-raw"));
            bool allowed = fire.canSmeltInput();
            string text = Text(fire);
            fire.smeltItems();
            Check("the setting brings cooking on the fire back", allowed && fire.outputStack?.Collectible.Code.Path == "redmeat-cooked", text);
            sapi.World.Config.SetBool(FireFood.DirectCookingSetting, false);

            fire = PlaceFire("spit", Stack("redmeat-raw", 3), Stack("fish-raw", 2), Stack("cattailroot", 5), Food("sausage-raw"));
            text = Text(fire);
            float seconds = fire.inputStack.Collectible.GetMeltingDuration(sapi.World, (InventorySmelting)fire.Inventory, fire.inputSlot);
            Check("four foods cook side by side", fire.canSmeltInput(), text + " in " + seconds + " seconds");
            fire.smeltItems();
            string got = string.Join(", ", fire.otherCookingSlots.Select(s => Shown(s.Itemstack)));
            Check("each becomes its own cooked food, in its own slot", got == "3 redmeat-cooked, 2 fish-cooked, 5 vegetable-cookedcattailroot, 1 sausage-cooked" && fire.outputStack == null, got);
            Check("and the spit is done then", !fire.canSmeltInput() && Text(fire) == Lang.Get("foodandcooking:cook-done"), Text(fire));
            fire.otherCookingSlots[1].Itemstack = Stack("poultry-raw", 2);
            fire.smeltItems();
            Check("more food can join what is done", fire.otherCookingSlots[1].Itemstack.Collectible.Code.Path == "poultry-cooked" && fire.otherCookingSlots[0].StackSize == 3);

            fire = PlaceFire("spit", Stack("redmeat-raw", 3), Stack("vegetable-carrot"));
            fire.smeltItems();
            Check("a recipe comes first", fire.outputStack?.Collectible.Code.Path == "dish-meatskewer" && Shown(fire.otherCookingSlots[0].Itemstack) == "2 redmeat-raw", Shown(fire.outputStack));
            fire.smeltItems();
            Check("and what is left over cooks after it", Shown(fire.otherCookingSlots[0].Itemstack) == "2 redmeat-cooked" && fire.outputStack.StackSize == 2);

            fire = PlaceFire("spit", Stack("redmeat-raw"), Stack("fish-raw"), Stack("vegetable-carrot", 2));
            fire.smeltItems();
            Check("what can't be cooked is left alone", Shown(fire.otherCookingSlots[2].Itemstack) == "2 vegetable-carrot" && Shown(fire.otherCookingSlots[1].Itemstack) == "1 fish-cooked");

            fire = PlaceFire("spit", Stack("poultry-raw", 4));
            float old = Age(fire.otherCookingSlots[0]);
            fire.smeltItems();
            Check("old meat is not fresh again when cooked", old > 0.3f && Freshness(fire.otherCookingSlots[0]) > 0.1f, old + " to " + Freshness(fire.otherCookingSlots[0]));
            fire.inputStack = null;
            Blocks.SetBlock(0, fire.Pos);

            bool SpitFrom(string code) => sapi.World.GridRecipes.Any(r => r.Output.ResolvedItemStack?.Collectible is BlockFireCooker
                && r.ResolvedIngredients.Any(i => i?.SatisfiesAsIngredient(Stack(code, 4)) == true));
            string[] cords = sapi.World.Items.Where(i => i.Code?.Domain == "stoneage" && i.FirstCodePart() == "cord").Select(i => i.Code.ToString()).ToArray();
            string[] missing = new[] { "game:drygrass", "game:flaxtwine", "game:cattailtops", "game:papyrustops" }.Concat(cords).Where(c => !SpitFrom(c)).ToArray();
            Check("the spit can be tied with grass, twine, reeds and any cord", missing.Length == 0, cords.Length + " kinds of cord" + (missing.Length > 0 ? ", not " : "") + string.Join(", ", missing));

            int guides = GuideTexts.Apply();
            Check("the game's guides send raw food to the spit", guides == GuideTexts.Changes.Length, guides);

            // The rest needs the rule on as well, so the world's own value comes back later.
            sapi.Event.RegisterCallback(_ => sapi.World.Config.SetBool(FireFood.DirectCookingSetting, setting), 1000);
        }

        /// <summary>With the Skills mod: roasting by hand gives Cooking experience.</summary>
        private void TestSkills(ItemRoastingStick item, List<ItemStack> done)
        {
            int heard = 0;
            sapi.Event.RegisterEventBusListener((string name, ref EnumHandling handling, Vintagestory.API.Datastructures.IAttribute data) => heard++, 0.1, ItemRoastingStick.RoastedEvent);

            string Experience()
            {
                object system = sapi.ModLoader.Systems.FirstOrDefault(s => s.GetType().Name == "SkillsSystem");
                object server = system?.GetType().GetProperty("Server")?.GetValue(system);
                object book = server?.GetType().GetMethod("BookOf")?.Invoke(server, new object[] { "foodtest" });
                if (book == null) return null;
                return Newtonsoft.Json.JsonConvert.SerializeObject(book);
            }
            string before = Experience();
            item.Announce("foodtest", done);
            Check("other mods hear what was roasted", heard == done.Count, heard);
            if (before != null) Check("the Skills mod counts it", Experience() != before);
        }

        private void TestRoastingStick()
        {
            var item = (ItemRoastingStick)Food("roastingstick").Item;
            ItemSlot Loaded(params ItemStack[] food)
            {
                var slot = new DummySlot(Food("roastingstick"));
                foreach (ItemStack stack in food)
                {
                    // The way a click in the inventory does it
                    var hand = new DummySlot(stack);
                    int wanted = stack.StackSize;
                    for (int i = 0; i < wanted && item.Load(slot.Itemstack).Sum(s => s.StackSize) < ItemRoastingStick.MaxPieces; i++)
                    {
                        var op = new ItemStackMoveOperation(sapi.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, hand.StackSize);
                        slot.ActivateSlot(hand, ref op);
                    }
                }
                return slot;
            }
            string Left(ItemSlot stick) => string.Join(", ", item.Load(stick.Itemstack).Select(s => Shown(s.Itemstack)));
            string Names(IEnumerable<ItemStack> stacks) => string.Join(", ", stacks.Select(Shown));

            ItemStack six = Stack("redmeat-raw", 6);
            ItemSlot stick = Loaded(six);
            Check("four pieces fit on the stick, the rest stays in the hand", Left(stick) == "4 redmeat-raw" && six.StackSize == 2 && stick.StackSize == 1, Left(stick) + ", " + six.StackSize + " left");
            Check("clicking a stone swaps it, as always", item.GetMergableQuantity(Food("roastingstick"), Stack("stone-granite"), EnumMergePriority.DirectMerge) == 0);
            Check("food does not jump on it by itself", item.GetMergableQuantity(Food("roastingstick"), Stack("redmeat-raw"), EnumMergePriority.AutoMerge) == 0);

            stick = Loaded(Stack("redmeat-raw"), Stack("fish-raw"), Stack("cattailroot"));
            float seconds = item.Seconds(item.Load(stick.Itemstack));
            Check("the stick tells what it makes", item.Describe(stick.Itemstack).Contains("Cooked redmeat") && Left(stick).Split(',').Length == 3, item.Describe(stick.Itemstack).Replace("\n", " | "));
            Check("it is faster than the spit", seconds > 5 && seconds < 20, seconds);
            Check("letting go early keeps it raw", item.Held(stick, seconds / 2).Count == 0 && Left(stick).Contains("redmeat-raw") && item.Describe(stick.Itemstack).Contains("50%"));
            var done = item.Held(stick, seconds / 2);
            Check("the rest of the time finishes it", Names(done) == "1 redmeat-cooked, 1 fish-cooked, 1 vegetable-cookedcattailroot" && Left(stick) == "" && stick.StackSize == 1, Names(done));
            Check("it comes off warm", done[0].Collectible.GetTemperature(sapi.World, done[0]) > 100);
            TestSkills(item, done);
            Check("an empty stick cooks nothing", item.Held(stick, 60).Count == 0);

            stick = Loaded(Stack("redmeat-raw"), Stack("vegetable-carrot"), Stack("salt"));
            done = item.Held(stick, 60);
            MealRating rating = food.Rater.RateFood(done[0]);
            Check("meat, carrot and salt make a seasoned skewer", Names(done) == "2 dish-meatskewer" && rating.Seasoned, Names(done) + " level " + rating.Level);
            stick = Loaded(Stack("redmeat-raw", 3), Stack("fat"));
            done = item.Held(stick, 60);
            Check("basted meat fits on it", Names(done) == "3 dish-roastredmeat", Names(done));
            stick = Loaded(Stack("redmeat-raw", 3), Stack("vegetable-carrot"));
            done = item.Held(stick, 60);
            Check("what the skewer does not need stays on", Names(done) == "2 dish-meatskewer" && Left(stick) == "2 redmeat-raw", Left(stick));
            stick = Loaded(Stack("vegetable-carrot"));
            Check("a carrot alone does not roast", item.Held(stick, 60).Count == 0 && Left(stick) == "1 vegetable-carrot", item.Describe(stick.Itemstack).Replace("\n", " | "));

            stick = Loaded(Stack("redmeat-raw"));
            sapi.World.Calendar.Add(24);
            done = item.Held(stick, 60);
            Check("meat ages on the stick", Freshness(new DummySlot(done[0])) > 0.05f, Freshness(new DummySlot(done[0])));

            // Saved and loaded again, as in a player's bag
            stick = Loaded(Stack("poultry-raw", 2));
            var copy = new ItemStack(stick.Itemstack.ToBytes());
            copy.ResolveBlockOrItem(sapi.World);
            Check("the food survives saving", item.Load(copy).Single().StackSize == 2 && item.Load(copy)[0].Itemstack.Collectible.Code.Path == "poultry-raw");

            // Servers don't keep textures, so from the file
            var known = sapi.Assets.Get("foodandcooking:itemtypes/roastingstick.json").ToObject<Newtonsoft.Json.Linq.JObject>()["textures"].Select(x => ((Newtonsoft.Json.Linq.JProperty)x).Name).ToList();
            string[] textures = sapi.World.Collectibles.Where(c => c.Code != null && item.Accepts(new ItemStack(c)))
                .SelectMany(c => item.Pieces(Loaded(new ItemStack(c)).Itemstack)).Distinct().ToArray();
            Check("every food has a look on the stick", textures.Length > 0 && textures.All(known.Contains), string.Join(", ", textures));

            BlockPos pos = Spot(0);
            Place<BlockEntityFirepit>("firepit-extinct", pos);
            bool cold = ItemRoastingStick.IsFire(sapi.World, pos);
            var fire = Place<BlockEntityFirepit>("firepit-lit", pos);
            fire.fuelBurnTime = fire.maxFuelBurnTime = 100;
            Check("only a burning fire counts", !cold && ItemRoastingStick.IsFire(sapi.World, pos) && !ItemRoastingStick.IsFire(sapi.World, pos.UpCopy()));
            Blocks.SetBlock(0, pos);
        }

        /// <summary>Lets the firepit itself do the work, from kindling to finished food.</summary>
        private void TestFirepit()
        {
            BlockEntityFirepit fire = PlaceFire("fryingpan-copper", Stack("egg-chicken-raw", 4), Food("choppedveg", 2));
            fire.fuelStack = Stack("firewood", 8);
            fire.igniteFuel();
            var tick = typeof(BlockEntityFirepit).GetMethod("OnBurnTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            float seconds = 0, hot = 0;
            for (; seconds < 600 && fire.outputStack == null; seconds += 0.1f)
            {
                tick.Invoke(fire, new object[] { 0.1f });
                if (fire.outputStack == null) hot = Math.Max(hot, fire.InputStackTemp);
            }
            Check("a real fire makes two omelettes", fire.outputStack?.Collectible.Code.Path == "dish-omelette" && fire.outputStack.StackSize == 2, Shown(fire.outputStack) + " after " + (int)seconds + " seconds, up to " + (int)hot + " degrees");
            Check("they come off the fire hot", fire.outputStack?.Collectible.GetTemperature(sapi.World, fire.outputStack) > 100);
            float Burn(int max, Func<bool> until)
            {
                fire.fuelStack = Stack("firewood", 16);
                fire.igniteFuel();
                float time = 0;
                for (; time < max && !until(); time += 0.1f) tick.Invoke(fire, new object[] { 0.1f });
                return time;
            }

            fire = Place<BlockEntityFirepit>("firepit-lit", Spot(0));
            fire.inputStack = Stack("redmeat-raw");
            Burn(200, () => fire.outputStack != null);
            Check("raw meat straight in a real fire stays raw", fire.outputStack == null && fire.inputStack.Collectible.Code.Path == "redmeat-raw", Shown(fire.inputStack));

            fire = PlaceFire("spit", Stack("redmeat-raw", 6), Stack("fish-raw", 6), Stack("cattailroot", 6));
            seconds = Burn(900, () => fire.otherCookingSlots[0].Itemstack.Collectible.Code.Path == "redmeat-cooked");
            Check("a real fire cooks three foods at once on the spit", fire.otherCookingSlots[1].Itemstack.Collectible.Code.Path == "fish-cooked"
                && fire.otherCookingSlots[2].Itemstack.Collectible.Code.Path == "vegetable-cookedcattailroot" && fire.outputStack == null, "18 pieces after " + (int)seconds + " seconds");
            fire.inputStack = null;
            Blocks.SetBlock(0, fire.Pos);
        }

        /// <summary>With Harsh Seasons: builds two smokehouses. Check them some seconds later, its rooms need ticks of the real clock.</summary>
        private TextCommandResult HarshSmoke()
        {
            if (food.HarshSmoke == null) return TextCommandResult.Error("Harsh Seasons is not linked");
            for (int i = 0; i < 2; i++) BuildSmokehouse(Spot(8 - 16 * i), i == 1);
            // It has to notice the fire before time passes, and a longer jump would count as time away.
            sapi.Event.RegisterCallback(_ => sapi.World.Calendar.Add(0.5f), 5000);
            return TextCommandResult.Success("Built, wait ten seconds before the check");
        }

        private TextCommandResult HarshCheck()
        {
            passed = failed = 0;
            BlockPos smoky = Spot(8), vented = Spot(-8);
            Check("Harsh Seasons finds the smoke", food.HarshSmoke.IsSmoky(smoky));
            Check("and none under a chimney", !food.HarshSmoke.IsSmoky(vented));
            Check("it knows which fire is vented", !food.HarshSmoke.IsVented(smoky.AddCopy(1, -1, 1)) && food.HarshSmoke.IsVented(vented.AddCopy(1, -1, 1)));

            // Without the fire only the smoke that hangs in the room is left to go by.
            Blocks.SetBlock(0, smoky.AddCopy(1, -1, 1));
            BlockEntityHangingRack rack = PlaceRack(smoky, Stack("redmeat-raw", 8)), other = PlaceRack(vented, Stack("redmeat-raw", 8));
            foreach (BlockEntityHangingRack one in new[] { rack, other }) one.Update();
            sapi.World.Calendar.Add(0.01f);
            foreach (BlockEntityHangingRack one in new[] { rack, other }) one.Update();
            Check("the rack smokes in it", rack.State == RackState.Smoking, rack.State);
            Check("the other one dries", other.State == RackState.DryingIndoors, other.State);
            string result = passed + " passed, " + failed + " failed";
            Log("HARSH RESULT " + result);
            return TextCommandResult.Success(result);
        }

        /// <summary>Lets time pass until the food is well on its way to spoiling. In winter that takes days.</summary>
        private float Age(ItemSlot slot)
        {
            float old = Freshness(slot);
            for (int days = 0; days < 60 && old < 0.4f; days++)
            {
                sapi.World.Calendar.Add(24);
                old = Freshness(slot);
            }
            return old;
        }

        /// <summary>Share of its fresh time that has passed.</summary>
        private float Freshness(ItemSlot slot)
        {
            TransitionState state = slot.Itemstack.Collectible.UpdateAndGetTransitionState(sapi.World, slot, EnumTransitionType.Perish);
            return state.TransitionedHours / state.FreshHours;
        }

        private BlockEntityHangingRack PlaceRack(BlockPos pos, params ItemStack[] hang)
        {
            var rack = Place<BlockEntityHangingRack>("foodandcooking:hangingrack-north", pos);
            foreach (ItemStack stack in hang) rack.Hang(new DummySlot(stack));
            return rack;
        }

        /// <summary>A closed 3x3x3 room of planks around the middle, with a burning firepit on its floor.</summary>
        private void BuildSmokehouse(BlockPos middle, bool chimney)
        {
            int wall = Stack("planks-oak-ud").Block.Id;
            Blocks.WalkBlocks(middle.AddCopy(-2, -2, -2), middle.AddCopy(2, 2, 2), (_, x, y, z) =>
            {
                bool inside = Math.Abs(x - middle.X) < 2 && Math.Abs(y - middle.Y) < 2 && Math.Abs(z - middle.Z) < 2;
                Blocks.SetBlock(inside ? 0 : wall, new BlockPos(x, y, z));
            });
            BlockPos firePos = middle.AddCopy(1, -1, 1);
            var fire = Place<BlockEntityFirepit>("firepit-lit", firePos);
            fire.fuelBurnTime = fire.maxFuelBurnTime = 1000;
            if (chimney) Blocks.SetBlock(Stack("claybrickchimney-four-red-ns").Block.Id, firePos.UpCopy(3));
        }

        private void TestRack()
        {
            BlockPos open = Spot(0), smoky = Spot(8), vented = Spot(-8);
            foreach (BlockPos middle in new[] { smoky, vented }) BuildSmokehouse(middle, middle == vented);
            BlockEntityHangingRack drying = PlaceRack(open, Stack("redmeat-raw", 12), Stack("fruit-blueberry", 8));
            BlockEntityHangingRack smoking = PlaceRack(smoky, Stack("redmeat-raw", 8), Food("sausage-raw", 8), Stack("fish-raw", 8), Stack("fruit-blueberry", 8));
            BlockEntityHangingRack indoors = PlaceRack(vented, Stack("redmeat-raw", 8));

            string Shown(BlockEntityHangingRack rack) => rack.State + ": " + string.Join(", ", rack.Inventory.Select(s => s.Empty ? "-" : s.StackSize + " " + s.Itemstack.Collectible.Code.Path));
            void Pass(float hours)
            {
                sapi.World.Calendar.Add(hours);
                foreach (BlockEntityHangingRack rack in new[] { drying, smoking, indoors }) rack.Update();
            }

            Check("twelve pieces hang on two hooks", drying.Inventory[0].StackSize == 8 && drying.Inventory[1].StackSize == 4, Shown(drying));
            Check("sticks don't hang", !drying.Hang(new DummySlot(Stack("stick"))));

            foreach (BlockEntityHangingRack rack in new[] { drying, smoking, indoors }) rack.Update();
            Pass(0.01f);
            Check("open air dries", drying.State is RackState.Drying or RackState.Raining, Shown(drying));
            Check("a fire in a closed room smokes", smoking.State == RackState.Smoking, Shown(smoking));
            Check("a chimney lets the smoke out", indoors.State == RackState.DryingIndoors, Shown(indoors));

            Pass(20);
            Check("not smoked yet after 20 hours", smoking.Inventory[0].Itemstack.Collectible.Code.Path == "redmeat-raw", Shown(smoking));
            Check("meat on the rack has not spoiled", Freshness(smoking.Inventory[0]) < 0.05f && Freshness(drying.Inventory[0]) < 0.05f,
                Freshness(smoking.Inventory[0]) + ", " + Freshness(drying.Inventory[0]));
            Pass(5);
            Check("meat, sausage and fish are smoked after 25", smoking.Inventory.Take(3).Select(s => s.Itemstack.Collectible.Code.Path)
                .SequenceEqual(new[] { "smokedmeat-redmeat", "sausage-smoked", "fish-smoked" }), Shown(smoking));
            Check("fruit isn't smoked", smoking.Inventory[3].Itemstack.Collectible.Code.Path == "fruit-blueberry", Shown(smoking));

            Pass(15);
            Check("fruit is dry before the meat", drying.Inventory[2].Itemstack.Collectible.Code.Path is "driedfruit" or "fruit-blueberry"
                && drying.Inventory[0].Itemstack.Collectible.Code.Path == "redmeat-raw", Shown(drying));
            Pass(40);
            Check("meat is dry after 80 hours", drying.Inventory.Take(3).All(s => s.Itemstack.Collectible.Code.Path is "jerky-redmeat" or "driedfruit"), Shown(drying));
            Check("indoors it is not dry yet", indoors.Inventory[0].Itemstack.Collectible.Code.Path == "redmeat-raw", Shown(indoors));
            Pass(20);
            Check("indoors it is dry after 100", indoors.Inventory[0].Itemstack.Collectible.Code.Path == "jerky-redmeat", Shown(indoors));

            foreach (BlockPos middle in new[] { open, smoky, vented })
            {
                Blocks.WalkBlocks(middle.AddCopy(-2, -2, -2), middle.AddCopy(2, 2, 2), (_, x, y, z) => Blocks.SetBlock(0, new BlockPos(x, y, z)));
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace StoneAge
{
    /// <summary>
    /// <c>/stoneagetest</c>: builds a test site in the sky beside the world spawn, checks every part of the mod on it and logs
    /// PASS or FAIL lines ([stoneagetest] in server-main.log). Works from the server console, without a player. It moves the
    /// calendar on a few days, so don't run it in a world you care about.
    /// </summary>
    static class StoneAgeTest
    {
        const int SizeX = 60, SizeZ = 96;
        static ICoreServerAPI sapi;
        static IBlockAccessor ba;
        static BlockPos o;
        static int passed, failed;
        static bool running;
        static readonly List<Entity> canoes = new List<Entity>();

        public static void Register(ICoreServerAPI api)
        {
            sapi = api;
            ba = api.World.BlockAccessor;
            api.ChatCommands.Create("stoneagetest")
                .WithDescription("Build the Stone Age test site in the sky beside the world spawn and check every part of the mod. Moves the calendar on.")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(_ =>
                {
                    if (running) return TextCommandResult.Error("Already running");
                    running = true;
                    passed = failed = 0;
                    BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
                    o = new BlockPos(spawn.X - SizeX - 64, Math.Min(200, ba.MapSizeY - 20), spawn.Z, 0);
                    sapi.WorldManager.LoadChunkColumnPriority(o.X / 32 - 1, o.Z / 32 - 1, (o.X + SizeX) / 32 + 1, (o.Z + SizeZ) / 32 + 1,
                        new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Then(5000, Assets) });
                    return TextCommandResult.Success("Stone Age test started, about half a minute. Results go to the server log.");
                });
        }

        static void Then(int ms, Action step) => sapi.Event.RegisterCallback(_ =>
        {
            try { step(); }
            catch (Exception e) { Check("no exception in " + step.Method.Name, false, e.ToString()); Finish(); }
        }, ms);

        static void Log(string text) => sapi.Logger.Notification("[stoneagetest] " + text);

        static void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            Log((ok ? "PASS " : "FAIL ") + what + (detail == null ? "" : " (" + detail + ")"));
        }

        static void Finish()
        {
            Weather.OverridePrecipitation = null;
            foreach (Entity canoe in canoes) canoe.Die(EnumDespawnReason.Removed);
            canoes.Clear();
            running = false;
            Log(string.Format("DONE: {0} passed, {1} failed", passed, failed));
        }

        static WeatherSystemServer Weather => sapi.ModLoader.GetModSystem<WeatherSystemServer>();
        static BlockPos P(int x, int z, int y = 0) => new BlockPos(o.X + x, o.Y + y, o.Z + z, 0);
        static Block B(string code) => sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("No block " + code);
        static Item I(string code) => sapi.World.GetItem(new AssetLocation(code)) ?? throw new Exception("No item " + code);
        static string At(BlockPos pos) => ba.GetBlock(pos).Code.ToString();

        static void Assets()
        {
            string[] problems = sapi.World.GridRecipes.Where(r => r.Name?.Domain == "stoneage" && r.RecipeOutput.ResolvedItemStack == null).Select(r => r.Name.ToString()).ToArray();
            Check("every recipe has a real output", problems.Length == 0, string.Join(", ", problems));
            Recipes();
            Hafting("axe-flint");
            foreach (string tool in new[] { "knife-shell", "shovel-shell", "pick-antler" }) Hafting(tool);
            ShellAndAntler();
            Hooks();

            RackRecipes rack = sapi.ModLoader.GetModSystem<StoneAgeMod>().RackRecipes;
            Check("rack recipes loaded", rack.Count(RackMode.Dry) >= 4 && rack.Count(RackMode.Smoke) >= 10, rack.Count(RackMode.Dry) + " dry, " + rack.Count(RackMode.Smoke) + " smoke");
            Check("dried meat smokes into the same meat", rack.Find(RackMode.Smoke, I("stoneage:driedfood-poultry-dried"))?.Output.Code.Path == "driedfood-poultry-smoked");

            foreach ((string size, int amount) in new[] { ("small", 1), ("medium", 2), ("large", 3), ("huge", 5) })
            {
                var scrape = I("game:hide-raw-" + size).GetCollectibleBehavior(typeof(CollectibleBehaviorGroundStoredProcessable), true) as CollectibleBehaviorGroundStoredProcessable;
                ItemStack result = scrape?.ProcessedStacks?[0]?.ResolvedItemstack;
                Check("raw " + size + " hide scrapes to rawhide", result?.Collectible.Code.Path == "rawhide-wet" && scrape.ProcessedStacks[0].Quantity.avg == amount, scrape?.ProcessedStacks?[0]?.Quantity.avg);
            }
            Check("a raw hide can still be soaked as in vanilla", B("game:barrel") != null && I("game:hide-soaked-small") != null);

            EntityProperties[] sinew = sapi.World.EntityTypes.Where(t => t.Server?.BehaviorsAsJsonObj?.Any(b => b["code"].AsString() == "stoneage.sinew") == true).ToArray();
            Check("animals give sinew", sinew.Length > 20, sinew.Length + " kinds, e.g. " + string.Join(", ", sinew.Take(4).Select(t => t.Code.Path)));
            Entity animal = sapi.ClassRegistry.CreateEntity(sinew[0]);
            animal.Pos.SetPos(P(2, 2, 2));
            sapi.World.SpawnEntity(animal);
            ItemStack drop = animal.GetInterfaces<IHarvestableDrops>().SelectMany(h => h.GetHarvestableDrops(sapi.World, animal.Pos.AsBlockPos, null) ?? new ItemStack[0]).FirstOrDefault(s => s?.Collectible.Code.Path == "cord-sinew");
            Check("a spawned " + sinew[0].Code.Path + " hands out sinew", drop != null, drop?.StackSize);
            animal.Die(EnumDespawnReason.Removed);

            Item tar = I("stoneage:bark-birch");
            CombustibleProperties heat = tar.GetCombustibleProperties(sapi.World, new ItemStack(tar), null);
            Check("birch bark heats into tar", heat?.SmeltedStack?.ResolvedItemstack?.Collectible.Code.Path == "birchtar", heat?.SmeltedRatio);

            Check("bedroll sleeps between hay and wood", B("stoneage:bedroll-fur-head-north") is BlockBed bed && bed.EntityClass == "Bed");
            Check("bucket holds 6 litres", (B("stoneage:earlybucket-rawhide") as BlockLiquidContainerBase)?.CapacityLitres == 6);

            Site();
            Then(1000, Shelters);
        }

        // Recipes ---------------------------------------------------------------------------------------------------------

        static readonly MethodInfo MatchesAt = Method("MatchesAtPosition", 6);
        static readonly MethodInfo MatchesLoose = Method("MatchesShapeLess", 3);

        static MethodInfo Method(string name, int parameters) => typeof(GridRecipe).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            .First(m => m.Name == name && m.GetParameters().Length == parameters);

        // GridRecipe.Matches without the player it wants
        static bool Matches(GridRecipe recipe, ItemSlot[] grid)
        {
            if (recipe.ResolvedIngredients == null || recipe.Width > 3 || recipe.Height > 3) return false;
            IRecipeIngredient[] ingredients = recipe.ResolvedIngredients;
            if (recipe.Shapeless) return (bool)MatchesLoose.Invoke(recipe, new object[] { grid, sapi.World, ingredients });
            for (int col = 0; col <= 3 - recipe.Width; col++)
            {
                for (int row = 0; row <= 3 - recipe.Height; row++)
                {
                    if ((bool)MatchesAt.Invoke(recipe, new object[] { col, row, grid, 3, recipe.Width, ingredients })) return true;
                }
            }
            return false;
        }

        static ItemStack Example(IRecipeIngredient ingredient)
        {
            if (ingredient == null) return null;
            if (ingredient.ResolvedItemStack != null)
            {
                ItemStack stack = ingredient.ResolvedItemStack.Clone();
                stack.StackSize = ingredient.Quantity;
                return stack;
            }
            foreach (CollectibleObject c in sapi.World.Collectibles)
            {
                if (c.Code == null || c.Id == 0) continue;
                var stack = new ItemStack(c, ingredient.Quantity);
                if (ingredient.SatisfiesAsIngredient(stack)) return stack;
            }
            return null;
        }

        static ItemSlot[] Grid(GridRecipe recipe)
        {
            var grid = new ItemSlot[9];
            for (int i = 0; i < 9; i++) grid[i] = new DummySlot();
            for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
            {
                grid[i / recipe.Width * 3 + i % recipe.Width].Itemstack = Example(recipe.ResolvedIngredients[i]);
            }
            return grid;
        }

        static void Recipes()
        {
            GridRecipe[] all = sapi.World.GridRecipes.ToArray();
            GridRecipe[] mine = all.Where(r => r.Name?.Domain == "stoneage").ToArray();
            string[] outputs = mine.Where(r => r.ResolvedIngredients != null).Select(r => r.RecipeOutput.ResolvedItemStack?.Collectible.Code.ToString()).Distinct().ToArray();
            string[] wanted =
            {
                "stoneage:cord-grass", "stoneage:cord-bark", "stoneage:cord-rawhide", "game:rope", "stoneage:bark-birch", "stoneage:bark-inner",
                "stoneage:bonetool-awl", "stoneage:bonetool-needle", "stoneage:harpoon-bone", "game:sewingkit", "game:bow-simple", "game:fishingpole-simple-wood",
                "game:axe-flint", "game:axe-bone-flint", "game:knife-generic-flint", "game:knife-generic-boneflint", "game:shovel-flint", "game:hoe-flint", "game:spear-generic-flint",
                "stoneage:shelter-hidetent-north", "stoneage:shelter-tipi-north", "stoneage:shelter-leanto-north", "stoneage:bedroll-fur-head-north", "stoneage:dryingrack-north",
                "stoneage:earlybucket-birchbark", "stoneage:earlybucket-rawhide", "stoneage:barkbasket", "stoneage:canoe-dugout", "stoneage:canoe-birchbark", "stoneage:canoe-hide",
                "stoneage:cord-reed", "stoneage:shelter-brush-north", "stoneage:shelter-yurt-north", "stoneage:knife-shell", "stoneage:shovel-shell", "stoneage:pick-antler",
                "stoneage:harpoon-antler", "stoneage:fishhook-bone", "stoneage:fishhook-shell"
            };
            string[] missing = wanted.Except(outputs).ToArray();
            Check("everything can be crafted", missing.Length == 0, missing.Length == 0 ? mine.Length + " recipes" : "missing " + string.Join(", ", missing));

            var broken = new HashSet<string>();
            var clashes = new HashSet<string>();
            foreach (GridRecipe recipe in mine)
            {
                if (recipe.ResolvedIngredients == null) { broken.Add(recipe.Name + " unresolved"); continue; }
                ItemSlot[] grid = Grid(recipe);
                string output = recipe.RecipeOutput.ResolvedItemStack?.Collectible.Code.ToString();
                if (!Matches(recipe, grid)) broken.Add(output);
                foreach (GridRecipe other in all)
                {
                    string otherOutput = other.RecipeOutput.ResolvedItemStack?.Collectible.Code.ToString();
                    if (other != recipe && otherOutput != output && Matches(other, grid)) clashes.Add(output + " / " + otherOutput + " [" + other.IngredientPattern?.Replace("\t", ",").Replace("\n", ",") + (other.Shapeless ? " any order]" : "]"));
                }
            }
            Check("every recipe matches its own ingredients", broken.Count == 0, string.Join(", ", broken));
            Check("no recipe clashes with another", clashes.Count == 0, string.Join(", ", clashes));

            string[] peeled = mine.Where(r => r.RecipeOutput.ResolvedItemStack?.Collectible.Code.Path.StartsWith("bark-") == true)
                .Select(r => r.ResolvedIngredients.Select(i => i?.ReturnedStack?.ResolvedItemstack?.Collectible.Code.Path).FirstOrDefault(c => c != null)).ToArray();
            Check("peeling gives the log back", peeled.Length == 12 && peeled.All(c => c?.StartsWith("debarkedlog-") == true), string.Join(", ", peeled.Select(c => c ?? "nothing")));
        }

        static void Hafting(string tool)
        {
            GridRecipe recipe = sapi.World.GridRecipes.First(r => r.Name?.Domain == "stoneage" && r.RecipeOutput.ResolvedItemStack?.Collectible.Code.Path == tool && Example(r.ResolvedIngredients[0])?.Collectible.Code.Path == tool);
            ItemSlot[] grid = Grid(recipe);
            ItemSlot axe = grid.First(s => s.Itemstack?.Collectible.Code.Path == tool);
            int plain = axe.Itemstack.Collectible.GetMaxDurability(axe.Itemstack);
            axe.Itemstack.Collectible.SetDurability(axe.Itemstack, plain - 10);

            var output = new DummySlot();
            recipe.GenerateOutputStack(grid, output);
            int max = output.Itemstack.Collectible.GetMaxDurability(output.Itemstack), left = output.Itemstack.Collectible.GetRemainingDurability(output.Itemstack);
            Check("binding a worn " + tool, max == (int)(plain * 1.5f) && Math.Abs(left - (plain - 10 + plain / 2)) <= 1, plain - 10 + "/" + plain + " to " + left + "/" + max);

            axe.Itemstack = output.Itemstack.Clone();
            axe.Itemstack.Collectible.SetDurability(axe.Itemstack, 5);
            recipe.GenerateOutputStack(grid, output);
            left = output.Itemstack.Collectible.GetRemainingDurability(output.Itemstack);
            Check("binding a " + tool + " again repairs it", Math.Abs(left - (5 + plain / 2)) <= 1 && output.Itemstack.Collectible.GetMaxDurability(output.Itemstack) == max, "5 to " + left + "/" + max);
        }

        static void ShellAndAntler()
        {
            Item knife = I("stoneage:knife-shell"), pick = I("stoneage:pick-antler");
            Check("shell knife butchers and cuts", knife is ItemKnife k && k.GetKnifeHarvestingSpeed(new DummySlot(new ItemStack(knife))) is > 0.5f and < 1.5f && knife.GetTool(new DummySlot(new ItemStack(knife))) == EnumTool.Knife);
            Block flint = sapi.World.Blocks.First(b => b.Code?.Path.StartsWith("ore-flint-") == true);
            Block copper = sapi.World.Blocks.First(b => b.Code?.Path.StartsWith("ore-") == true && b.Code.Path.Contains("nativecopper"));
            Check("antler pick digs flint but no rock or ore", pick.ToolTier >= flint.RequiredMiningTier && pick.ToolTier < B("game:rock-chalk").RequiredMiningTier && pick.ToolTier < copper.RequiredMiningTier,
                "tier " + pick.ToolTier + ", " + flint.Code.Path + " " + flint.RequiredMiningTier + ", rock " + B("game:rock-chalk").RequiredMiningTier + ", copper " + copper.RequiredMiningTier);

            string[] shapeless = sapi.World.Collectibles.Where(c => c.Code?.Domain == "stoneage" && c.Id != 0)
                .Select(c => c is Block b ? b.Shape : ((Item)c).Shape).Where(s => s?.Base != null)
                .Select(s => s.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json")).Distinct()
                .Where(path => sapi.Assets.TryGet(path) == null).Select(path => path.ToString()).ToArray();
            Check("every model is there", shapeless.Length == 0, string.Join(", ", shapeless));
            Check("antler harpoon has a flying form", sapi.World.GetEntityType(new AssetLocation(I("stoneage:harpoon-antler").Attributes["spearEntityCode"].AsString())) != null);
        }

        static void Hooks()
        {
            EntityProperties[] fish = sapi.World.EntityTypes.Where(t => t.Attributes?["baitTags"].Exists == true).ToArray();
            foreach (string type in new[] { "bone", "shell" })
            {
                Item hook = I("stoneage:fishhook-" + type);
                string tag = hook.Attributes["baitTag"].AsString();
                string[] biting = fish.Where(t => t.Attributes["baitTags"].AsArray<string>().Contains(tag)).Select(t => t.Code.Path).ToArray();
                Check(type + " hook has fish that take it", hook.Attributes.IsTrue("isFishBait") && biting.Length > 0 && biting.Length < fish.Length,
                    biting.Length + " of " + fish.Length + " kinds, e.g. " + string.Join(", ", biting.Take(3)));

                GridRecipe recipe = sapi.World.GridRecipes.First(r => r.Name?.Domain == "stoneage" && r.RecipeOutput.ResolvedItemStack?.Collectible.Code.Path == "fishingpole-simple-wood"
                    && r.ResolvedIngredients.Any(i => i?.Code?.Path == "fishhook-" + type));
                var output = new DummySlot();
                recipe.GenerateOutputStack(Grid(recipe), output);
                Check(type + " hook goes on the pole in the grid", output.Itemstack?.Attributes.GetItemstack("fishingBait")?.Collectible == hook);

                var pole = new DummySlot(new ItemStack(I("game:fishingpole-simple-wood")));
                var hooks = new DummySlot(new ItemStack(hook, 4));
                pole.Itemstack.Collectible.TryMergeStacks(new ItemStackMergeOperation(sapi.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, 1) { SinkSlot = pole, SourceSlot = hooks });
                Check(type + " hook goes on the pole by hand", pole.Itemstack.Attributes.GetItemstack("fishingBait")?.Collectible == hook && hooks.StackSize == 3, hooks.StackSize + " left");
            }
        }

        // The site ----------------------------------------------------------------------------------------------------------

        static void Site()
        {
            int stone = B("game:rock-granite").Id;
            for (int x = 0; x < SizeX; x++)
            {
                for (int z = 0; z < SizeZ; z++)
                {
                    ba.SetBlock(stone, P(x, z, -1));
                    for (int y = 0; y < 8; y++)
                    {
                        ba.SetBlock(0, P(x, z, y));
                        ba.SetBlock(0, P(x, z, y), BlockLayersAccess.Fluid);
                    }
                }
            }
        }

        static bool Pitch(string type, BlockPos front, BlockFacing look, out string failure)
        {
            failure = "";
            var shelter = (BlockShelter)B("stoneage:shelter-" + type + "-north");
            return shelter.Pitch(sapi.World, null, new ItemStack(shelter), front, look, ref failure);
        }

        static BlockPos MainBlock(string type, BlockPos front, BlockFacing look)
            => front.AddCopy(((BlockShelter)B("stoneage:shelter-" + type + "-" + look.Opposite.Code)).Layout.Controller);

        static int PartsIn(BlockPos middle)
        {
            int count = 0;
            ba.WalkBlocks(middle.AddCopy(-7, 0, -7), middle.AddCopy(7, 6, 7), (block, _, _, _) => { if (block is BlockShelterPart || block is BlockShelter) count++; });
            return count;
        }

        static void Shelters()
        {
            RoomRegistry rooms = sapi.ModLoader.GetModSystem<RoomRegistry>();
            int row = 0;
            int[] rows = { 8, 22, 36, 66, 82 };
            foreach (string type in new[] { "hidetent", "tipi", "leanto", "brush", "yurt" })
            {
                int column = 0;
                foreach (BlockFacing look in BlockFacing.HORIZONTALS)
                {
                    BlockPos front = P(8 + 14 * column++, rows[row]);
                    string label = type + " looking " + look.Code;
                    ba.SetBlock(B("game:tallgrass-tall-free").Id, front.AddCopy(look));
                    if (type == "brush")
                    {
                        Check(label + " needs a tree", !Pitch(type, front, look, out string alone) && alone == "stoneage-nosupport" && PartsIn(front) == 0, alone);
                        for (int y = 0; y < 5; y++) ba.SetBlock(B("game:log-grown-oak-ud").Id, front.AddCopy(look, 2).Up(y));
                        var brush = (BlockShelter)B("stoneage:shelter-brush-north");
                        BlockPos trunk = front.AddCopy(look, 1);
                        Check(label + " finds its place from the ground or the trunk", new[] { front, trunk, trunk.UpCopy(), trunk.UpCopy(2) }.All(at => brush.FrontAgainstSupport(sapi.World, at, look).Equals(front)));
                    }
                    bool ok = Pitch(type, front, look, out string failure);
                    ShelterLayout layout = ((BlockShelter)B("stoneage:shelter-" + type + "-" + look.Opposite.Code)).Layout;
                    int expected = layout.Cells.Count(c => !c.IsInside);
                    int found = PartsIn(front);
                    bool cells = layout.Cells.All(c => c.IsInside ? ba.GetBlock(front.AddCopy(c.X, c.Y, c.Z)).Id == 0 : ba.GetBlock(front.AddCopy(c.X, c.Y, c.Z)) is BlockShelterPart or BlockShelter);
                    Check(label + " pitches", ok && found == expected && cells, failure + " " + found + "/" + expected + " blocks");

                    BlockPos inside = front.AddCopy(look);
                    Room room = rooms.GetRoomForPosition(inside);
                    if (layout.Enclosed) Check(label + " is a closed room", room.ExitCount == 0, room.ExitCount + " exits, " + room.NonCoolingWallCount + "/" + room.CoolingWallCount + " walls, inside is " + At(inside));
                    else Check(label + " is open", room.ExitCount > 0, room.ExitCount + " exits");
                    Check(label + " keeps rain off", ba.GetRainMapHeightAt(inside) > inside.Y);

                    Cuboidf[] entrance = ba.GetBlock(front).GetCollisionBoxes(ba, front);
                    Check(label + " can be walked into", entrance == null || entrance.All(b => b.Y1 >= 1.5f || b.X2 - b.X1 < 0.35f || b.Z2 - b.Z1 < 0.35f) , entrance?.Length ?? 0);
                }
                row++;
            }

            int free = ((BlockShelter)B("stoneage:shelter-yurt-north")).Layout.Cells.Count(c => c.IsInside && c.Y == 0);
            Check("a yurt has 5 x 5 blocks of floor", free == 25, free);

            leaning = P(8, rows[3]);
            ba.BreakBlock(leaning.AddCopy(BlockFacing.NORTH, 2).Up(2), null);

            // Taking down from any cell
            BlockPos tentFront = P(8, 8);
            BlockPos wall = P(8, 8).AddCopy(((BlockShelter)B("stoneage:shelter-hidetent-south")).Layout.Cells.Where(c => c.IsWall && c.Y == 0).Select(c => new Vec3i(c.X, c.Y, c.Z)).First());
            Check("a wall cell passes on the drops", ba.GetBlock(MainBlock("hidetent", tentFront, BlockFacing.NORTH)).GetDrops(sapi.World, MainBlock("hidetent", tentFront, BlockFacing.NORTH), null).Single().Collectible.Code.Path == "shelter-hidetent-north");
            ba.GetBlock(wall).OnBlockBroken(sapi.World, wall, null);
            Check("breaking a wall takes the tent down", PartsIn(tentFront) == 0, PartsIn(tentFront) + " left");

            ba.SetBlock(B("game:rock-granite").Id, tentFront.AddCopy(0, 1, -1));
            Check("no pitching into a rock", !Pitch("hidetent", tentFront, BlockFacing.NORTH, out string why) && PartsIn(tentFront) == 0, why);
            ba.SetBlock(0, tentFront.AddCopy(0, 1, -1));
            ba.SetBlock(0, tentFront.AddCopy(0, -1, -1));
            Check("no pitching over a hole", !Pitch("hidetent", tentFront, BlockFacing.NORTH, out why) && PartsIn(tentFront) == 0, why);
            ba.SetBlock(B("game:rock-granite").Id, tentFront.AddCopy(0, -1, -1));

            Then(1000, Racks);
        }

        // Racks and canoes ----------------------------------------------------------------------------------------------------

        static BlockEntityDryingRack Rack(BlockPos pos)
        {
            ba.SetBlock(B("stoneage:dryingrack-north").Id, pos);
            return (BlockEntityDryingRack)ba.GetBlockEntity(pos);
        }

        static BlockEntityDryingRack sheltered, exposed, smoking;
        static BlockEntityFirepit fire;

        static BlockPos leaning;

        static void Racks()
        {
            // The server tells neighbours a moment after a block breaks
            Check("felling the tree drops the brush shelter", PartsIn(leaning) == 0, PartsIn(leaning) + " left");
            sheltered = Rack(P(4, 52));
            ba.SetBlock(B("game:rock-granite").Id, P(4, 52, 3));
            exposed = Rack(P(12, 52));
            smoking = Rack(P(20, 52, 1));
            ba.SetBlock(B("game:rock-granite").Id, P(20, 52, 4));
            ba.SetBlock(B("game:firepit-lit").Id, P(20, 52));
            fire = (BlockEntityFirepit)ba.GetBlockEntity(P(20, 52));

            foreach (BlockEntityDryingRack rack in new[] { sheltered, exposed, smoking })
            {
                rack.Hang(0, new DummySlot(new ItemStack(I("stoneage:rawhide-wet"))));
                rack.Hang(1, new DummySlot(new ItemStack(I("game:redmeat-raw"), 5)));
            }
            Check("one piece hangs in each place", sheltered.Inventory[1].StackSize == 1);
            Check("stones can't be hung", !sheltered.CanHang(new ItemStack(I("game:flint"))));

            Weather.OverridePrecipitation = 1f;
            AdvanceDay(25);
            Check("a hide dries under a roof", In(sheltered, 0) == "rawhide-dry", In(sheltered, 0));
            Check("a hide in the rain waits", In(exposed, 0) == "rawhide-wet", In(exposed, 0));
            for (int i = 0; i < 10; i++) AdvanceDay(2.5f, true);
            Check("a fire smokes the hide", In(smoking, 0) == "rawhide-smoked", In(smoking, 0));
            Check("a fire smokes the meat", In(smoking, 1) == Expected(RackMode.Smoke), In(smoking, 1));

            Weather.OverridePrecipitation = 0f;
            AdvanceDay(25);
            Check("the wet hide dries once the rain stops", In(exposed, 0) == "rawhide-dry", In(exposed, 0));
            Check("meat dries under a roof", In(sheltered, 1) == Expected(RackMode.Dry), In(sheltered, 1));
            Weather.OverridePrecipitation = null;

            Water();
        }

        // Food and Cooking has its own dried and smoked meat, which goes first when it is installed
        static string Expected(RackMode mode) => sapi.ModLoader.GetModSystem<StoneAgeMod>().RackRecipes.Find(mode, I("game:redmeat-raw")).Output.Code.Path;

        static string In(BlockEntityDryingRack rack, int slot) => rack.Inventory[slot].Itemstack?.Collectible.Code.Path ?? "empty";

        static void AdvanceDay(float hours, bool burning = false)
        {
            fire.fuelBurnTime = burning ? 100 : 0;
            sapi.World.Calendar.Add(hours);
            foreach (BlockEntityDryingRack rack in new[] { sheltered, exposed, smoking }) rack.Advance();
            fire.fuelBurnTime = 0;
        }

        static void Water()
        {
            int water = B("game:water-still-7").Id;
            for (int x = 34; x < 54; x++)
            {
                for (int z = 48; z < 58; z++)
                {
                    ba.SetBlock(0, P(x, z, -1));
                    ba.SetBlock(water, P(x, z, -1), BlockLayersAccess.Fluid);
                    ba.SetBlock(B("game:rock-granite").Id, P(x, z, -2));
                }
            }
            int at = 37;
            foreach (string type in new[] { "dugout", "birchbark", "hide" })
            {
                Entity canoe = sapi.ClassRegistry.CreateEntity(sapi.World.GetEntityType(new AssetLocation("stoneage", "canoe-" + type)));
                canoe.Pos.SetPos(P(at, 53).ToVec3d().Add(0.5, 0.2, 0));
                at += 7;
                sapi.World.SpawnEntity(canoe);
                canoes.Add(canoe);
            }
            Check("harpoon has a flying form", sapi.World.GetEntityType(new AssetLocation(I("stoneage:harpoon-bone").Attributes["spearEntityCode"].AsString())) != null);
            Then(1000, Canoes);
        }

        static void Canoes()
        {
            // Hull bottom to the top of the floor boards, see canoe() in gen_shapes.py
            const double floor = 2.4 / 16;
            foreach (Entity canoe in canoes)
            {
                // The server leaves entities alone while no player is near, so run 10 seconds of physics here
                var physics = canoe.SidedProperties.Behaviors.OfType<EntityBehaviorPassivePhysics>().First();
                EnumEntityState state = canoe.State;
                canoe.State = EnumEntityState.Active;
                for (int i = 0; i < 300; i++) physics.OnPhysicsTick(1 / 30f);
                canoe.State = state;
                double draft = o.Y - 1 + 7 / 8.0 - canoe.Pos.Y;
                Check(canoe.Code.Path + " floats with a dry floor", canoe.Alive && draft > 0.05 && draft < floor - 0.02, Math.Round(draft, 3) + " deep, floor at " + floor);
                Check(canoe.Code.Path + " seats two", (canoe.GetBehavior<EntityBehaviorSeatable>()?.Seats.Length ?? 0) == 2, canoe.GetBehavior<EntityBehaviorSeatable>()?.Seats.Length);
            }
            Finish();
        }
    }
}

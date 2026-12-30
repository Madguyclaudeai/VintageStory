using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Vintagestory.Server;

namespace CraftingBench
{
    /// <summary>/craftingbench test: runs from the server console without a real player. PASS/FAIL lines are tagged [benchtest] in the server log.</summary>
    public class BenchTest
    {
        const int Height = 40;

        readonly ICoreServerAPI sapi;
        readonly BlockPos origin;
        readonly List<string> uids = [];
        int passed, failed;

        Dictionary<string, ServerPlayer> Players => ((ServerMain)sapi.World).PlayersByUid;

        public BenchTest(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            origin = sapi.World.DefaultSpawnPosition.AsBlockPos.AddCopy(0, Height, 0);
        }

        public TextCommandResult Start()
        {
            // With no player online, the chunks would unload within seconds
            int size = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(origin.X / size - 1, origin.Z / size - 1, origin.X / size + 1, origin.Z / size + 1, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => sapi.Event.RegisterCallback(_ => Run(), 1000)
            });
            return TextCommandResult.Success("Self test started; see [benchtest] lines in the log.");
        }

        void Run()
        {
            Section("rules", Rules);
            Section("gate", Gate);
            Section("every recipe", EveryRecipe);
            Section("wear", Wear);
            Section("storage", StorageRefill);
            Section("shift craft", ShiftCraft);
            Section("choice", Choice);
            Section("two players", TwoPlayers);
            Section("leaving", Leaving);
            Section("hanging tools", HangingTools);
            Section("placing and breaking", PlacingAndBreaking);
            Section("saving", Saving);
            Section("optional bench", OptionalBench);
            sapi.Logger.Notification("[benchtest] DONE {0} passed, {1} failed", passed, failed);
        }

        void Section(string name, Action run)
        {
            try { run(); }
            catch (Exception e) { Check(name + " ran", false, (e.InnerException ?? e).ToString()); }
            foreach (BenchSession session in BenchSession.OnSide(EnumAppSide.Server).Where(session => uids.Contains(session.Player.PlayerUID))) BenchSession.Forget(EnumAppSide.Server, session.Player.PlayerUID);
            foreach (string uid in uids) Players.Remove(uid);
            uids.Clear();
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            sapi.Logger.Notification("[benchtest] {0} {1}{2}", ok ? "PASS" : "FAIL", what, detail == null ? "" : " (" + detail + ")");
        }

        // ---- Helpers ----

        CollectibleObject Thing(string code) => (CollectibleObject)sapi.World.GetItem(new AssetLocation(code)) ?? sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("nothing called " + code);
        ItemStack Stack(string code, int size = 1) => new(Thing(code), size);

        /// <summary>A server player without a connection, just enough for inventories, crafting and claims.</summary>
        IPlayer NewPlayer(string name = "one")
        {
            string uid = "benchtest-" + name;
            var body = new EntityPlayer { Api = sapi, World = sapi.World, SelectionBox = new Cuboidf(-0.3f, 0, -0.3f, 0.3f, 1.85f, 0.3f) };
            body.WatchedAttributes.SetString("playerUID", uid);
            body.Pos.SetPos(origin.ToVec3d().Add(0.5, 0, 1.5));
            body.Pos.Dimension = origin.dimension;

            var data = new ServerWorldPlayerData { EntityPlayer = body, GameMode = EnumGameMode.Survival, PickingRange = 5 };
            AccessTools.Field(typeof(ServerWorldPlayerData), "PlayerUID").SetValue(data, uid);
            // The game treats disconnected players as spectators, who may not touch anything
            AccessTools.Field(typeof(ServerWorldPlayerData), "connected").SetValue(data, true);
            var inventories = (Vintagestory.API.Datastructures.OrderedDictionary<string, InventoryBase>)AccessTools.Field(typeof(ServerWorldPlayerData), "inventories").GetValue(data);

            // The real constructor would add this player to the server's saved player list
            var player = (ServerPlayer)RuntimeHelpers.GetUninitializedObject(typeof(ServerPlayer));
            AccessTools.Field(typeof(ServerPlayer), "server").SetValue(player, sapi.World);
            AccessTools.Field(typeof(ServerPlayer), "worlddata").SetValue(player, data);
            AccessTools.Field(typeof(ServerPlayer), "inventoryMgr").SetValue(player, new ServerPlayerInventoryManager(inventories, player, (ServerMain)sapi.World));
            player.serverdata = new ServerPlayerData { PlayerUID = uid, RoleCode = "admin", PlayerGroupMemberShips = [] };

            Players[uid] = player;
            uids.Add(uid);
            Type ground = typeof(InventoryPlayerHotbar).Assembly.GetType("Vintagestory.Common.InventoryPlayerGround", true);
            foreach (InventoryBase inventory in new InventoryBase[]
            {
                new InventoryPlayerHotbar(GlobalConstants.hotBarInvClassName, uid, sapi),
                new InventoryPlayerMouseCursor(GlobalConstants.mousecursorInvClassName, uid, sapi),
                (InventoryBase)Activator.CreateInstance(ground, GlobalConstants.groundInvClassName, uid, sapi),
                new InventoryCraftingGrid(GlobalConstants.craftingInvClassName, uid, sapi)
            })
            {
                inventories[inventory.InventoryID] = inventory;
                inventory.Open(player);
            }
            return player;
        }

        static InventoryCraftingGrid GridOf(IPlayer player) => (InventoryCraftingGrid)player.InventoryManager.GetOwnInventory(GlobalConstants.craftingInvClassName);
        static InventoryBase Hotbar(IPlayer player) => (InventoryBase)player.InventoryManager.GetHotbarInventory();
        static ItemStack Output(IPlayer player) => GridOf(player)[9].Itemstack;
        static string OutputCode(IPlayer player) => Output(player)?.Collectible.Code.Path;

        BlockCraftingBench BenchBlock(string side = "north") => (BlockCraftingBench)Thing("craftingbench:bench-" + side);

        BlockEntityCraftingBench NewBench()
        {
            sapi.World.BlockAccessor.SetBlock(0, origin);
            sapi.World.BlockAccessor.SetBlock(BenchBlock().Id, origin);
            return (BlockEntityCraftingBench)sapi.World.BlockAccessor.GetBlockEntity(origin);
        }

        static void Clear(IPlayer player)
        {
            InventoryCraftingGrid grid = GridOf(player);
            for (int i = 0; i < 10; i++) grid[i].Itemstack = null;
        }

        void Put(IPlayer player, int slot, ItemStack stack)
        {
            GridOf(player)[slot].Itemstack = stack;
            GridOf(player)[slot].MarkDirty();
        }

        static void Hang(BlockEntityCraftingBench bench, int spot, ItemStack tool)
        {
            bench.Inventory.Tool(spot).Itemstack = tool;
            bench.Inventory.Tool(spot).MarkDirty();
        }

        /// <summary>The same call the server makes when a player clicks the output slot. Without shift the goods land on the cursor.</summary>
        void ClickOutput(IPlayer player, bool shift = false)
        {
            InventoryCraftingGrid grid = GridOf(player);
            var op = new ItemStackMoveOperation(sapi.World, EnumMouseButton.Left, shift ? EnumModifierKey.SHIFT : 0, EnumMergePriority.AutoMerge) { ActingPlayer = player };
            grid.ActivateSlot(9, player.InventoryManager.MouseItemSlot, ref op);
        }

        static int Count(IEnumerable<ItemSlot> slots, string path) => slots.Where(slot => slot.Itemstack?.Collectible.Code.Path == path).Sum(slot => slot.StackSize);

        int CountEverywhere(IPlayer player, BlockEntityCraftingBench bench, string path) => Count(GridOf(player).Take(9), path) + Count(Hotbar(player), path)
            + (player.InventoryManager.MouseItemSlot is ItemSlot mouse ? Count([mouse], path) : 0) + (bench == null ? 0 : Count(bench.Inventory, path));

        List<EntityItem> Dropped() => sapi.World.GetEntitiesAround(origin.ToVec3d(), 6, 6, entity => entity is EntityItem).Cast<EntityItem>().ToList();

        void ClearDropped()
        {
            foreach (EntityItem item in Dropped()) sapi.World.DespawnEntity(item, new EntityDespawnData { Reason = EnumDespawnReason.Removed });
        }

        ItemStack Example(CraftingRecipeIngredient ingredient)
        {
            ItemStack stack = ingredient.ResolvedItemStack?.Clone()
                ?? sapi.World.Collectibles.Where(thing => thing.Code != null && !thing.IsMissing).Select(thing => new ItemStack(thing, Math.Max(1, ingredient.Quantity))).FirstOrDefault(candidate => ingredient.SatisfiesAsIngredient(candidate));
            if (stack != null) stack.StackSize = Math.Max(1, ingredient.Quantity);
            return stack;
        }

        GridRecipe RecipeFor(string output, bool? withTool = null) => sapi.World.GridRecipes.First(recipe => recipe.Enabled && recipe.Output.ResolvedItemStack?.Collectible.Code.ToString() == output
            && (withTool == null || recipe.ResolvedIngredients.Any(IsTool) == withTool));

        static bool IsTool(CraftingRecipeIngredient ingredient) => ingredient?.ConsumeProperties.Consume == false;

        /// <summary>Lays a recipe on the grid. With a bench, tools go on its wall instead.</summary>
        bool LayOut(IPlayer player, GridRecipe recipe, BlockEntityCraftingBench wall = null)
        {
            Clear(player);
            var slots = GridOf(player);
            int spot = 0;
            if (wall != null) for (int i = 0; i < InventoryCraftingBench.ToolSlots; i++) wall.Inventory.Tool(i).Itemstack = null;
            for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
            {
                CraftingRecipeIngredient ingredient = recipe.ResolvedIngredients[i];
                if (ingredient == null) continue;
                ItemStack stack = Example(ingredient);
                if (stack == null) return false;
                if (wall != null && IsTool(ingredient)) wall.Inventory.Tool(spot++).Itemstack = stack;
                else slots[recipe.Shapeless ? i : i / recipe.Width * 3 + i % recipe.Width].Itemstack = stack;
            }
            GridPatches.FindMatchingRecipe(slots);
            return true;
        }

        /// <summary>Modular Gear keeps worn-out tools, blunt but in one piece.</summary>
        bool ToolsBreak()
        {
            var slot = new DummySlot(Stack("game:saw-copper"));
            slot.Itemstack.Collectible.SetDurability(slot.Itemstack, 1);
            slot.Itemstack.Collectible.DamageItem(sapi.World, NewPlayer("tools").Entity, slot);
            return slot.Empty;
        }

        // ---- Sections ----

        void Rules()
        {
            // Repairs make the same thing, but always by hand
            var bySide = sapi.World.GridRecipes.Where(recipe => recipe.Output.ResolvedItemStack != null && recipe.Name?.Path.EndsWith("repair") != true).ToLookup(BenchRules.NeedsBench, recipe => recipe.Output.ResolvedItemStack.Collectible.Code.ToString());
            HashSet<string> bench = [.. bySide[true]], hand = [.. bySide[false]];
            foreach (string code in new[] { "game:chest-east", "game:barrel", "game:table-normal", "game:shelf-normal-east", "game:lantern-large-up", "game:quern-granite", "game:door-solid-oak", "game:helvehammer-tinbronze", "game:bed-wood-head-north" })
                Check(code + " needs the bench", bench.Contains(code) && !hand.Contains(code));
            foreach (string code in new[] { "craftingbench:bench-north", "game:knife-generic-flint", "game:axe-felling-copper", "game:saw-copper", "game:hammer-copper", "game:basket-normal-reed", "game:plank-oak", "game:planks-oak-ud", "game:firewood", "game:forge", "game:metalbit-copper", "game:torch-basic-extinct-up" })
                Check(code + " is made by hand", hand.Contains(code) && !bench.Contains(code));

            // Modular Gear makes plate armour in pieces instead
            if (!sapi.ModLoader.IsModEnabled("modulargear")) Check("plate armour needs the bench", bench.Contains("game:armor-body-plate-iron") && !hand.Contains("game:armor-body-plate-iron"));
            Check("repairs are made by hand", sapi.World.GridRecipes.Where(recipe => recipe.Name?.Path.EndsWith("repair") == true).All(recipe => !BenchRules.NeedsBench(recipe)));

            // Everything the bench itself is made from has to be within reach without a bench
            GridRecipe own = RecipeFor("craftingbench:bench-north");
            Check("nothing the bench is made from needs a bench", own.ResolvedIngredients.Where(ingredient => ingredient != null).All(ingredient => Example(ingredient) is ItemStack stack && !bench.Contains(stack.Collectible.Code.ToString())));
        }

        void Gate()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            GridRecipe chest = RecipeFor("game:shelf-normal-east");

            LayOut(player, chest);
            Check("a bench recipe gives nothing in the inventory grid", Output(player) == null, OutputCode(player));
            ClickOutput(player);
            Check("and clicking the empty output takes nothing", player.InventoryManager.MouseItemSlot.Empty && chest.ResolvedIngredients.Where(ingredient => ingredient != null).All(ingredient => CountEverywhere(player, null, Example(ingredient).Collectible.Code.Path) > 0));

            BenchSession.Start(player, bench);
            Check("the same layout works at the bench", OutputCode(player) == "shelf-normal-east", OutputCode(player));
            LayOut(player, RecipeFor("game:knife-generic-flint", false));
            Check("hand recipes work at the bench too", OutputCode(player) == "knife-generic-flint", OutputCode(player));

            BenchSession.Of(EnumAppSide.Server, player.PlayerUID).End();
            LayOut(player, RecipeFor("game:knife-generic-flint", false));
            Check("hand recipes work without a bench", OutputCode(player) == "knife-generic-flint", OutputCode(player));
            LayOut(player, chest);
            Check("leaving the bench closes the gate again", Output(player) == null, OutputCode(player));
        }

        /// <summary>One of each vanilla and mod recipe that needs the bench, first with its tools on the grid and then with them on the wall.</summary>
        void EveryRecipe()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            BenchSession session = BenchSession.Start(player, bench);
            int tried = 0, withTools = 0;
            var wrong = new List<string>();
            var seen = new HashSet<string>();

            foreach (GridRecipe recipe in sapi.World.GridRecipes.Where(recipe => recipe.Enabled && BenchRules.NeedsBench(recipe) && recipe.RequiresTrait == null && recipe.Output.ResolvedItemStack != null))
            {
                bool tools = recipe.ResolvedIngredients.Any(IsTool);
                if (!seen.Add(recipe.Name + "|" + recipe.Output.ResolvedItemStack.Collectible.Code.FirstCodePart() + "|" + recipe.IngredientPattern)) continue;
                string wanted = recipe.Output.ResolvedItemStack.Collectible.Code.ToString();

                if (!LayOut(player, recipe)) { wrong.Add(wanted + " (no example)"); continue; }
                bool matchesItself = recipe.Matches(player, sapi.World, GridOf(player).Take(9).ToArray(), 3);
                // Some recipes check more than their ingredient list, such as what is inside a container
                if (!matchesItself) continue;
                tried++;
                if (!session.Matches.Any(match => match.Recipe.Output.ResolvedItemStack.Collectible.Code.ToString() == wanted)) wrong.Add(wanted);
                if (!tools) continue;
                withTools++;
                LayOut(player, recipe, bench);
                if (!session.Matches.Any(match => match.HangingTools.Count > 0 && match.Recipe.Output.ResolvedItemStack.Collectible.Code.ToString() == wanted)) wrong.Add(wanted + " (tools on the wall)");
            }
            Check("bench recipes can be made at the bench", tried > 80 && withTools > 15 && wrong.Count == 0, tried + " recipes, " + withTools + " of them with hanging tools" + (wrong.Count > 0 ? "; wrong: " + string.Join(", ", wrong.Take(15)) : ""));
        }

        void Wear()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            BenchSession session = BenchSession.Start(player, bench);
            GridRecipe planks = RecipeFor("game:plank-oak", true);
            LayOut(player, planks, bench);
            ItemSlot saw = bench.Inventory.Tools.First(slot => !slot.Empty);
            GridRecipe recipe = session.Current?.Recipe;
            Check("a hanging saw makes planks", OutputCode(player) == "plank-oak" && saw.Itemstack.Item.Tool == EnumTool.Saw, OutputCode(player));

            int before = saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack);
            int cost = recipe.ResolvedIngredients.First(IsTool).ConsumeProperties.DurabilityCost;
            ItemStack made = Output(player).Clone();
            ClickOutput(player);
            int after = saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack);
            Check("the hanging saw wears as it does on the grid", cost > 0 && before - after == cost, before + " to " + after + ", recipe says " + cost);
            Check("the planks are on the cursor", player.InventoryManager.MouseItemSlot.StackSize == made.StackSize && player.InventoryManager.MouseItemSlot.Itemstack.Collectible == made.Collectible);
            Check("the log is used up", GridOf(player).Take(9).All(slot => slot.Empty));

            player.InventoryManager.MouseItemSlot.Itemstack = null;
            LayOut(player, planks, bench);
            saw = bench.Inventory.Tools.First(slot => !slot.Empty);
            saw.Itemstack.Collectible.SetDurability(saw.Itemstack, 1);
            for (int i = 0; i < 9; i++) if (!GridOf(player)[i].Empty) GridOf(player)[i].Itemstack.StackSize = 5;
            ClickOutput(player);
            Check("the last craft of a worn-out saw still counts", player.InventoryManager.MouseItemSlot.StackSize == made.StackSize && GridOf(player).Take(9).Sum(slot => slot.StackSize) == 4);
            if (!ToolsBreak()) return;
            Check("a worn-out saw breaks and leaves its spot empty", saw.Empty);
            Check("without a saw there is nothing more to take", Output(player) == null && GridOf(player).Take(9).Sum(slot => slot.StackSize) == 4, OutputCode(player));
        }

        void StorageRefill()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            GridRecipe planks = RecipeFor("game:plank-oak", true);
            BenchSession.Start(player, bench);
            LayOut(player, planks, bench);
            ItemSlot logSlot = GridOf(player).Take(9).First(slot => !slot.Empty);
            string log = logSlot.Itemstack.Collectible.Code.Path;
            int perCraft = logSlot.StackSize, output = Output(player).StackSize;
            bench.Inventory.Storage[4].Itemstack = new ItemStack(logSlot.Itemstack.Collectible, 2 * perCraft);

            for (int i = 0; i < 3; i++)
            {
                Check("craft " + (i + 1) + " has its material", OutputCode(player) == "plank-oak", Count(bench.Inventory, log) + " logs in storage");
                ClickOutput(player);
            }
            Check("storage is used up, then crafting stops", Output(player) == null && CountEverywhere(player, bench, log) == 0 && player.InventoryManager.MouseItemSlot.StackSize == 3 * output,
                player.InventoryManager.MouseItemSlot.StackSize + " planks");

            bench.Inventory.Storage[0].Itemstack = Stack("game:log-placed-birch-ud", 8);
            LayOut(player, planks, bench);
            player.InventoryManager.MouseItemSlot.Itemstack = null;
            ClickOutput(player);
            Check("a different material is left alone", bench.Inventory.Storage[0].StackSize == 8 && GridOf(player).Take(9).All(slot => slot.Empty));
        }

        void ShiftCraft()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            player.InventoryManager.OpenInventory(bench.Inventory);
            BenchSession.Start(player, bench);
            GridRecipe planks = RecipeFor("game:plank-oak", true);
            LayOut(player, planks, bench);
            ItemSlot logSlot = GridOf(player).Take(9).First(slot => !slot.Empty);
            string log = logSlot.Itemstack.Collectible.Code.Path;
            int perCraft = logSlot.StackSize, output = Output(player).StackSize;
            logSlot.Itemstack.StackSize = 4 * perCraft;
            bench.Inventory.Storage[0].Itemstack = new ItemStack(logSlot.Itemstack.Collectible, 3 * perCraft);
            ItemSlot saw = bench.Inventory.Tools.First(slot => !slot.Empty);
            int before = saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack);

            ClickOutput(player, true);
            Check("shift-click crafts all that lies on the grid", Count(Hotbar(player), "plank-oak") == 4 * output, Count(Hotbar(player), "plank-oak"));
            Check("the planks go to the player, not into the bench", Count(bench.Inventory, "plank-oak") == 0);
            Check("the grid is filled again from storage", CountEverywhere(player, bench, log) == 3 * perCraft && Count(GridOf(player).Take(9), log) == 3 * perCraft, Count(GridOf(player).Take(9), log));
            int cost = planks.ResolvedIngredients.First(IsTool).ConsumeProperties.DurabilityCost;
            Check("the saw wore four times", before - saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack) == 4 * cost, before - saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack));
            player.InventoryManager.CloseInventory(bench.Inventory);
        }

        void Choice()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            BenchSession session = BenchSession.Start(player, bench);
            GridRecipe planks = RecipeFor("game:plank-oak", true);
            LayOut(player, planks, bench);
            for (int i = 0; i < 9; i++) if (!GridOf(player)[i].Empty) GridOf(player)[i].Itemstack.StackSize = 5;
            Hang(bench, 4, Stack("game:axe-felling-copper"));
            var outputs = session.Matches.Select(match => match.Recipe.Output.ResolvedItemStack.Collectible.Code.Path).ToList();
            Check("a saw and an axe on the wall give a choice", outputs.Contains("plank-oak") && outputs.Contains("firewood"), string.Join(", ", outputs));

            session.Choose(session.Matches.First(match => match.Recipe.Output.ResolvedItemStack.Collectible.Code.Path == "firewood").Key);
            Check("the choice is shown", OutputCode(player) == "firewood", OutputCode(player));
            ClickOutput(player);
            Check("the choice stays for the next craft", player.InventoryManager.MouseItemSlot.Itemstack?.Collectible.Code.Path == "firewood" && OutputCode(player) == "firewood", OutputCode(player));
            ItemSlot saw = bench.Inventory.Tools.First(slot => slot.Itemstack?.Item.Tool == EnumTool.Saw), axe = bench.Inventory.Tool(4);
            Check("only the axe wore", saw.Itemstack.Collectible.GetRemainingDurability(saw.Itemstack) == saw.Itemstack.Collectible.GetMaxDurability(saw.Itemstack)
                && axe.Itemstack.Collectible.GetRemainingDurability(axe.Itemstack) < axe.Itemstack.Collectible.GetMaxDurability(axe.Itemstack));

            session.Choose("nonsense");
            Check("an unknown choice falls back to the first result", session.Current == session.Matches[0] && Output(player) != null);
        }

        void TwoPlayers()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer one = NewPlayer(), two = NewPlayer("two");
            BenchSession.Start(one, bench);
            BenchSession.Start(two, bench);
            GridRecipe planks = RecipeFor("game:plank-oak", true);
            LayOut(one, planks, bench);
            LayOut(two, planks, bench);
            ItemSlot logSlot = GridOf(one).Take(9).First(slot => !slot.Empty);
            string log = logSlot.Itemstack.Collectible.Code.Path;
            int perCraft = logSlot.StackSize, output = Output(one).StackSize;
            bench.Inventory.Storage[0].Itemstack = new ItemStack(logSlot.Itemstack.Collectible, 3 * perCraft);

            for (int i = 0; i < 6; i++) ClickOutput(i % 2 == 0 ? one : two);
            int made = one.InventoryManager.MouseItemSlot.StackSize + two.InventoryManager.MouseItemSlot.StackSize;
            Check("two players share one storage without making extra", made == 5 * output && CountEverywhere(one, bench, log) == 0 && Count(GridOf(two).Take(9), log) == 0, made + " planks from 5 logs' worth");

            if (!ToolsBreak()) return;
            LayOut(one, planks, bench);
            LayOut(two, planks, bench);
            ItemSlot saw = bench.Inventory.Tools.First(slot => !slot.Empty);
            saw.Itemstack.Collectible.SetDurability(saw.Itemstack, 1);
            ClickOutput(one);
            Check("when one player breaks the saw, the other's result goes too", saw.Empty && Output(two) == null, OutputCode(two));
        }

        void Leaving()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            ClearDropped();
            BenchSession.Start(player, bench).End();
            BenchSession session = BenchSession.Start(player, bench);
            Put(player, 0, Stack("game:plank-oak", 7));
            Put(player, 5, Stack("game:stick", 3));
            session.End();
            Check("leftovers go into storage", Count(bench.Inventory, "plank-oak") == 7 && Count(bench.Inventory, "stick") == 3 && GridOf(player).Take(9).All(slot => slot.Empty));

            foreach (ItemSlot slot in bench.Inventory.Storage) slot.Itemstack = Stack("game:drygrass", 64);
            session = BenchSession.Start(player, bench);
            Put(player, 0, Stack("game:plank-oak", 7));
            session.End();
            Check("with a full bench they go to the player", Count(Hotbar(player), "plank-oak") == 7, Count(Hotbar(player), "plank-oak"));

            for (int i = 0; i < 10; i++) Hotbar(player)[i].Itemstack = Stack("game:drygrass", 64);
            session = BenchSession.Start(player, bench);
            Put(player, 0, Stack("game:plank-oak", 7));
            session.End();
            int dropped = Dropped().Where(item => item.Itemstack.Collectible.Code.Path == "plank-oak").Sum(item => item.Itemstack.StackSize);
            Check("with everything full they drop on the ground, once", dropped == 7 && Count(Hotbar(player), "plank-oak") == 0, dropped);
            ClearDropped();

            session = BenchSession.Start(player, bench);
            Check("a player at the bench is near enough", !session.TooFar);
            player.Entity.Pos.X += 20;
            Check("a player who walked off is not", session.TooFar);
        }

        void HangingTools()
        {
            BlockEntityCraftingBench bench = NewBench();
            IPlayer player = NewPlayer();
            ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;

            hand.Itemstack = Stack("game:saw-copper");
            Check("a tool in hand goes on the wall", bench.UseSpot(player, 2) && hand.Empty && bench.Inventory.Tool(2).Itemstack?.Item.Tool == EnumTool.Saw);
            Check("an empty hand takes it off", bench.UseSpot(player, 2) && bench.Inventory.Tool(2).Empty && Count(Hotbar(player), "saw-copper") == 1);

            foreach (ItemSlot slot in Hotbar(player)) slot.Itemstack = null;
            hand.Itemstack = Stack("game:plank-oak", 5);
            Check("a plank can't hang there", !bench.UseSpot(player, 2) && hand.StackSize == 5);

            Hang(bench, 0, Stack("game:hammer-copper"));
            var hopper = new DummySlot(Stack("game:plank-oak"));
            Check("a hopper can't pull a tool", bench.Inventory.GetAutoPullFromSlot(BlockFacing.DOWN) == null);
            ItemSlot into = bench.Inventory.GetAutoPushIntoSlot(BlockFacing.UP, hopper);
            Check("a chute fills storage", into != null && !InventoryCraftingBench.IsToolSlot(bench.Inventory.GetSlotId(into)));

            BenchSession.Start(player, bench);
            LayOut(player, RecipeFor("game:plank-oak", true), bench);
            bool before = OutputCode(player) == "plank-oak";
            foreach (ItemSlot slot in Hotbar(player)) slot.Itemstack = null;
            int spot = bench.Inventory.Tools.TakeWhile(slot => slot.Empty).Count();
            bench.UseSpot(player, spot);
            Check("taking the tool away while crafting takes the result away", before && Output(player) == null, OutputCode(player));
            bench.UseSpot(player, spot);
            Check("hanging it back brings the result back", OutputCode(player) == "plank-oak", OutputCode(player));
        }

        void PlacingAndBreaking()
        {
            IBlockAccessor blocks = sapi.World.BlockAccessor;
            IPlayer player = NewPlayer();
            sapi.World.BlockAccessor.SetBlock(0, origin);
            ClearDropped();

            foreach (string side in new[] { "north", "east", "south", "west" })
            {
                BlockCraftingBench block = BenchBlock(side);
                // Orientable blocks look at where the player stands, so stand in front
                BlockFacing front = block.Facing.Opposite;
                player.Entity.Pos.SetPos(origin.ToVec3d().Add(0.5 + 2 * front.Normali.X, 0, 0.5 + 2 * front.Normali.Z));
                string failure = null;
                bool placed = BenchBlock().TryPlaceBlock(sapi.World, player, new ItemStack(BenchBlock()), new BlockSelection { Position = origin.Copy(), Face = BlockFacing.UP, HitPosition = new Vec3d(0.5, 0, 0.5) }, ref failure);
                BlockPos right = origin.AddCopy(block.ToTheRight);
                BlockPos[] cells = [origin, right, origin.UpCopy(), right.UpCopy()];
                bool complete = blocks.GetBlock(origin) == block && cells.Skip(1).All(cell => blocks.GetBlock(cell) is BlockMultiblock);
                var bench = blocks.GetBlockEntity(origin) as BlockEntityCraftingBench;
                if (!placed || !complete || bench == null)
                {
                    Check(side + ": placed two wide and two high", false, failure ?? string.Join(", ", cells.Select(cell => blocks.GetBlock(cell).Code)));
                    foreach (BlockPos cell in cells) blocks.SetBlock(0, cell);
                    continue;
                }
                Check(side + ": placed two wide and two high", true);

                // Click the middle of every selection box, as the player would, and see that each reaches its own spot
                var reached = new List<int>();
                foreach (BlockPos cell in cells.Skip(2))
                {
                    foreach (Cuboidf box in blocks.GetBlock(cell).GetSelectionBoxes(blocks, cell))
                    {
                        player.InventoryManager.ActiveHotbarSlot.Itemstack = Stack("game:hammer-copper");
                        var click = new BlockSelection { Position = cell.Copy(), Face = front, HitPosition = new Vec3d((box.X1 + box.X2) / 2, (box.Y1 + box.Y2) / 2, (box.Z1 + box.Z2) / 2) };
                        blocks.GetBlock(cell).OnBlockInteractStart(sapi.World, player, click);
                        reached.AddRange(Enumerable.Range(0, InventoryCraftingBench.ToolSlots).Where(i => !bench.Inventory.Tool(i).Empty && !reached.Contains(i)));
                    }
                }
                Check(side + ": each spot on the wall takes a tool, left to right and top to bottom", reached.SequenceEqual(Enumerable.Range(0, InventoryCraftingBench.ToolSlots)), string.Join(" ", reached));

                bench.Inventory.Storage[3].Itemstack = Stack("game:plank-oak", 9);
                BenchSession session = BenchSession.Start(player, bench);
                Put(player, 4, Stack("game:stick", 6));
                blocks.BreakBlock(cells[3], player);
                List<EntityItem> drops = Dropped();
                int Lying(string path) => drops.Where(item => item.Itemstack.Collectible.Code.Path == path).Sum(item => item.Itemstack.StackSize);
                Check(side + ": breaking the far corner removes it all and drops everything once",
                    cells.All(cell => blocks.GetBlock(cell).Id == 0) && Lying("bench-north") == 1 && Lying("hammer-copper") == 8 && Lying("plank-oak") == 9 && Lying("stick") == 6
                        && GridOf(player).Take(9).All(slot => slot.Empty) && BenchSession.Of(EnumAppSide.Server, player.PlayerUID) == null,
                    Lying("bench-north") + " bench, " + Lying("hammer-copper") + " hammers, " + Lying("plank-oak") + " planks, " + Lying("stick") + " sticks");
                ClearDropped();
                foreach (ItemSlot slot in Hotbar(player)) slot.Itemstack = null;
            }

            blocks.SetBlock(Thing("game:rock-granite").Id, origin.AddCopy(1, 1, 0));
            string why = null;
            player.Entity.Pos.SetPos(origin.ToVec3d().Add(0.5, 0, 2.5));
            bool blocked = !BenchBlock().TryPlaceBlock(sapi.World, player, new ItemStack(BenchBlock()), new BlockSelection { Position = origin.Copy(), Face = BlockFacing.UP, HitPosition = new Vec3d(0.5, 0, 0.5) }, ref why);
            Check("it won't go where something is in the way", blocked && why == "notenoughspace", why);
            blocks.SetBlock(0, origin.AddCopy(1, 1, 0));
        }

        void Saving()
        {
            BlockEntityCraftingBench bench = NewBench();
            ItemStack saw = Stack("game:saw-copper");
            saw.Collectible.SetDurability(saw, 17);
            Hang(bench, 5, saw);
            bench.Inventory.Storage[26].Itemstack = Stack("game:plank-oak", 11);
            var tree = new TreeAttribute();
            bench.ToTreeAttributes(tree);
            tree = TreeAttribute.CreateFromBytes(tree.ToBytes());

            sapi.World.BlockAccessor.SetBlock(0, origin);
            BlockEntityCraftingBench again = NewBench();
            bool empty = again.Inventory.Empty;
            again.FromTreeAttributes(tree, sapi.World);
            ItemStack loaded = again.Inventory.Tool(5).Itemstack;
            Check("tools, wear and materials are saved", empty && loaded?.Item?.Tool == EnumTool.Saw && loaded.Collectible.GetRemainingDurability(loaded) == 17 && again.Inventory.Storage[26].StackSize == 11);
        }

        void OptionalBench()
        {
            IPlayer player = NewPlayer();
            bool before = CraftingBenchSystem.BenchRequired(sapi);
            sapi.World.Config.SetBool(CraftingBenchSystem.RequiredKey, false);
            try
            {
                LayOut(player, RecipeFor("game:shelf-normal-east"));
                Check("with RequireBench off, bench recipes work in the inventory", OutputCode(player) == "shelf-normal-east", OutputCode(player));
            }
            finally { sapi.World.Config.SetBool(CraftingBenchSystem.RequiredKey, before); }
            sapi.World.BlockAccessor.SetBlock(0, origin);
        }
    }
}

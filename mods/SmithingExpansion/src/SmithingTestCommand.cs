using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace SmithingExpansion
{
    /// <summary>
    /// /smithingtest build | report | clear: floats a row of small test rigs high above spawn and says whether
    /// each did what it should. "report" also runs the checks that need no waiting. Works from the server console.
    /// </summary>
    public class SmithingTestCommand
    {
        private const int Height = 40;
        private const int Spacing = 8;
        private const int PerRow = 4;
        private const string PickaxeRecipe = "pickaxe";

        private static readonly AccessTools.FieldRef<BEBehaviorMPCreativeRotor, int> rotorSpeed = AccessTools.FieldRefAccess<BEBehaviorMPCreativeRotor, int>("speedSetting");
        private static readonly AccessTools.FieldRef<BEBehaviorMPCreativeRotor, int> rotorPower = AccessTools.FieldRefAccess<BEBehaviorMPCreativeRotor, int>("powerSetting");

        private readonly ICoreServerAPI sapi;
        private readonly SmithingExpansionModSystem mod;
        private readonly List<(string name, Func<(bool ok, string detail)> check)> rigs = new();
        private BlockPos origin;

        private IBlockAccessor Blocks => sapi.World.BlockAccessor;

        public SmithingTestCommand(ICoreServerAPI sapi, SmithingExpansionModSystem mod)
        {
            this.sapi = sapi;
            this.mod = mod;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("smithingtest")
                .WithDescription("Smithing Expansion test rigs above spawn: build, wait about a minute, then report")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("build").HandleWith(_ => Build()).EndSubCommand()
                .BeginSubCommand("report").HandleWith(_ => Report()).EndSubCommand()
                .BeginSubCommand("clear").HandleWith(_ => { Clear(); return TextCommandResult.Success("Cleared"); }).EndSubCommand();
        }

        #region Rigs

        private TextCommandResult Build()
        {
            Clear();
            KeepLoaded();
            origin = sapi.World.DefaultSpawnPosition.AsBlockPos;
            origin.Y = Blocks.GetRainMapHeightAt(origin.X, origin.Z) + Height;

            foreach (BlockFacing side in BlockFacing.HORIZONTALS)
            {
                Machine("mill-plates-" + side.Code, "rollingmill", side, "plate", Hot("ingot-iron", 4, 1000), chest: true, "metalplate-iron", 2, 0);
            }
            Machine("mill-rods", "rollingmill", BlockFacing.NORTH, "rod", Hot("ingot-tinbronze", 2, 800), chest: true, "rod-tinbronze", 2, 0);
            Machine("mill-nails", "rollingmill", BlockFacing.NORTH, "nails", Hot("ingot-copper", 2, 900), chest: true, "metalnailsandstrips-copper", 8, 0);
            Machine("mill-refuses-cold", "rollingmill", BlockFacing.NORTH, "plate", Stack("ingot-iron", 2), chest: true, "metalplate-iron", 0, 2);
            Machine("mill-one-ingot-waits", "rollingmill", BlockFacing.NORTH, "plate", Hot("ingot-iron", 1, 1000), chest: true, "metalplate-iron", 0, 1);
            BlockPos coldChest = NextSpot().NorthCopy();
            Machine("mill-onto-cold-plates", "rollingmill", BlockFacing.NORTH, "plate", Hot("ingot-iron", 4, 1000), chest: true, "metalplate-iron", 3, 0);
            if (Blocks.GetBlockEntity(coldChest) is BlockEntityContainer cold) cold.Inventory[0].Itemstack = Stack("metalplate-iron", 1);
            Machine("bench-wire", "drawbench", BlockFacing.EAST, "wire", Stack("rod-iron", 3), chest: false, "smithingexpansion:wire-iron", 12, 0);
            Machine("bench-no-power", "drawbench", BlockFacing.EAST, "wire", Stack("rod-iron", 3), chest: false, "smithingexpansion:wire-iron", 0, 3, powered: false);
            Forge("forge-with-bellows", true);
            Forge("forge-without-bellows", false);
            Bloomery();
            Furnace("blast-furnace", "blastfurnace", 3, true, Stack("nugget-hematite", 40), 3, Stack("lime", 5), "smithingexpansion:castiron", 2, 8);
            Furnace("blast-furnace-other-ore", "blastfurnace", 3, true, Stack("nugget-limonite", 16), 3, Stack("stone-whitemarble", 5), "smithingexpansion:castiron", 1, 0);
            Furnace("blast-furnace-no-air", "blastfurnace", 3, false, Stack("nugget-magnetite", 40), 3, Stack("lime", 5), "smithingexpansion:castiron", 0, 40);
            Furnace("blast-furnace-no-shaft", "blastfurnace", 0, true, Stack("nugget-hematite", 40), 3, Stack("lime", 5), "smithingexpansion:castiron", 0, 40);
            Furnace("finery-forge", "fineryforge", 0, true, Stack("smithingexpansion:castiron", 3), 2, null, "game:ironbloom", 3, 0);

            return TextCommandResult.Success(rigs.Count + " rigs built at " + origin);
        }

        /// <summary>With no player online the chunks around spawn unload within seconds and the machines would stop.</summary>
        private void KeepLoaded()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize, cz = spawn.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 2, cz + 2, new ChunkLoadOptions { KeepLoaded = true });
        }

        private BlockPos NextSpot() => origin.AddCopy(rigs.Count % PerRow * Spacing, 0, rigs.Count / PerRow * Spacing);

        private void Machine(string name, string code, BlockFacing side, string profile, ItemStack stock, bool chest, string expected, int made, int left, bool powered = true)
        {
            BlockPos pos = NextSpot(), front = pos.AddCopy(side);
            Set("smithingexpansion:" + code + "-" + side.Code, pos);
            Set(chest ? "chest-south" : "rock-granite", front);
            if (powered) Rotor(pos, side.GetCW());

            var be = Blocks.GetBlockEntity(pos) as BlockEntityFormingMachine;
            be?.SetProfile(profile);
            if (be != null)
            {
                be.InputSlot.Itemstack = stock;
                be.InputSlot.MarkDirty();
            }

            rigs.Add((name, () =>
            {
                if (Blocks.GetBlockEntity(pos) is not BlockEntityFormingMachine machine) return (false, "no block entity");
                var inventory = chest ? (Blocks.GetBlockEntity(front) as BlockEntityContainer)?.Inventory : machine.Inventory;
                var code = new AssetLocation(expected);
                int gotMade = inventory?.Where(s => s.Itemstack?.Collectible.Code.Equals(code) == true).Sum(s => s.StackSize) ?? -1;
                int gotLeft = machine.InputSlot.StackSize;
                return (gotMade == made && gotLeft == left, $"made {gotMade}/{made}, stock left {gotLeft}/{left}, speed {machine.Speed:0.00}, progress {machine.Progress:0.00}");
            }));
        }

        /// <summary>An axle on that side and a creative rotor behind it. The rotor's power comes out opposite its "side".</summary>
        private void Rotor(BlockPos pos, BlockFacing side)
        {
            Set("woodenaxle-" + (side.Axis == EnumAxis.X ? "we" : "ns"), pos.AddCopy(side));
            BlockPos rotor = pos.AddCopy(side, 2);
            Set("creativerotor-" + side.Code, rotor);
            // Turns at 0.5, about what a windmill gives in good wind (0.6 is its most), with torque to spare.
            var power = Blocks.GetBlockEntity(rotor)?.GetBehavior<BEBehaviorMPCreativeRotor>();
            if (power == null) return;
            rotorSpeed(power) = 5;
            rotorPower(power) = 9;
        }

        /// <summary>Bellows facing the fire, with the axle arm that drives them two blocks below their back half.</summary>
        private void Bellows(BlockPos fire)
        {
            BlockPos bellows = fire.WestCopy();
            Set("rock-granite", bellows.DownCopy()); // bellows fall when nothing holds them up
            Set("bellows-large-east", bellows);
            BlockPos body = bellows.WestCopy(), arm = body.DownCopy(2);
            Set("mpbellowsbody", body);
            if (Blocks.GetBlockEntity(body) is BEMPMultiblock back) back.Principal = bellows.Copy();
            Set("axlearm-wood-south", arm);
            Rotor(arm, BlockFacing.SOUTH);
            Link(arm, bellows);
        }

        /// <summary>Hangs a linkage between an axle arm and bellows, the way a player's clicks do.</summary>
        private void Link(BlockPos arm, BlockPos bellows)
        {
            var linkages = sapi.ModLoader.GetModSystem<ModSystemLinkage>();
            var drive = Blocks.GetBlockEntity(arm)?.GetBehavior<BEBehaviorMPAxleArm>();
            ItemStack rod = Stack("linkage-light-wood", 1);
            rod.Attributes.SetString("wood", "oak");
            rod.Attributes.SetString("metal", "iron");
            if (drive == null || Blocks.GetBlockEntity(bellows) is not ILinkageEndpoint end) return;
            LinkageEndpointSelection from = new(drive, 0), to = new(end, BlockEntityMechPoweredBellows.LowerLinkagePoint);
            if (!linkages.TryValidateSpan(from, to, (ItemLinkage)rod.Item, out string problem)) sapi.Logger.Warning("[smithingexpansion] test linkage doesn't fit: {0}", problem);
            drive.SetLinkage(end.LinkagePosition, rod, from.Point, to.Point, linkages.GetRodLength(from, to));
            linkages.ReconnectEndpoint(drive);
        }

        private string BellowsDetail(BlockPos fire)
        {
            var bellows = Blocks.GetBlockEntity(fire.WestCopy())?.GetBehavior<BEBehaviorPoweredBellows>();
            return bellows == null ? ", no bellows" : $", bellows speed {bellows.Speed:0.00}";
        }

        private void Forge(string name, bool withBellows)
        {
            BlockPos pos = NextSpot();
            Set("forge", pos);
            if (withBellows) Bellows(pos);
            if (Blocks.GetBlockEntity(pos) is BlockEntityForge forge)
            {
                forge.FuelSlot.Itemstack = Stack("charcoal", 5);
                forge.WorkItemSlot.Itemstack = Stack("ingot-iron", 1);
                forge.TryIgnite();
            }
            rigs.Add((name, () =>
            {
                if (Blocks.GetBlockEntity(pos) is not BlockEntityForge be) return (false, "no block entity");
                float temp = be.WorkItemStack?.Collectible.GetTemperature(sapi.World, be.WorkItemStack) ?? 0;
                // Charcoal alone tops out at 750 degrees.
                return (be.IsBurning && (withBellows ? temp > 900 : temp > 600 && temp < 760),
                    $"burning {be.IsBurning}, ingot at {temp:0} C, extra air {be.extraOxygenRate:0.00} of {be.MaxExtraHeatRate:0.00}{BellowsDetail(pos)}");
            }));
        }

        private void Bloomery()
        {
            BlockPos pos = NextSpot();
            Set("bloomerybase-north", pos);
            Set("bloomerychimney", pos.UpCopy());
            Bellows(pos);

            double start = sapi.World.Calendar.TotalDays, until = start + 10 / 24.0;
            if (Blocks.GetBlockEntity(pos) is BlockEntityBloomery bloomery)
            {
                var tree = new TreeAttribute();
                bloomery.ToTreeAttributes(tree);
                tree.SetInt("burning", 1);
                tree.SetDouble("burningStartTotalDays", start);
                tree.SetDouble("burningUntilTotalDays", until);
                bloomery.FromTreeAttributes(tree, sapi.World);
            }
            rigs.Add(("bloomery-with-bellows", () =>
            {
                if (Blocks.GetBlockEntity(pos) is not BlockEntityBloomery be) return (false, "no block entity");
                var now = new TreeAttribute();
                be.ToTreeAttributes(now);
                double saved = (until - now.GetDouble("burningUntilTotalDays")) * 24;
                double passed = (sapi.World.Calendar.TotalDays - start) * 24;
                return (be.IsBurning && saved > 0.02, $"burning {be.IsBurning}, {saved:0.00} h saved in {passed:0.00} h{BellowsDetail(pos)}");
            }));
        }

        /// <summary>A furnace facing a chest in the north, blown from the west. Without its shaft it can't be lit.</summary>
        private void Furnace(string name, string code, int shafts, bool withBellows, ItemStack ore, int fuel, ItemStack flux, string expected, int made, int left)
        {
            BlockPos pos = NextSpot(), front = pos.NorthCopy();
            Set("smithingexpansion:" + code + "-cold-north", pos);
            for (int i = 1; i <= shafts; i++) Set("smithingexpansion:blastfurnaceshaft", pos.UpCopy(i));
            Set("chest-south", front);
            if (withBellows) Bellows(pos);

            // Put in the way a chute would, which also tests what the slots accept.
            string refused = "";
            if (Blocks.GetBlockEntity(pos) is BlockEntityFurnace be)
            {
                foreach (ItemStack stack in new[] { ore, Stack("charcoal", fuel), flux })
                {
                    if (stack == null) continue;
                    var source = new DummySlot(stack);
                    ItemSlot target = be.Inventory.GetAutoPushIntoSlot(BlockFacing.UP, source);
                    if (target == null || source.TryPutInto(sapi.World, target, stack.StackSize) == 0 || !source.Empty) refused += " refused " + stack.Collectible.Code;
                }
                be.Ignite();
            }

            rigs.Add((name, () =>
            {
                if (Blocks.GetBlockEntity(pos) is not BlockEntityFurnace furnace) return (false, "no block entity");
                var chest = (Blocks.GetBlockEntity(front) as BlockEntityContainer)?.Inventory;
                int Count(string item) => chest?.Where(s => s.Itemstack?.Collectible.Code.Equals(new AssetLocation(item)) == true).Sum(s => s.StackSize) ?? -1;
                int gotMade = Count(expected), gotLeft = furnace.Inventory[InventoryFurnace.Ore].StackSize;
                int slag = Count("smithingexpansion:slag"), wantedSlag = code == "blastfurnace" ? made : 0;
                bool lit = furnace.IsLit, wantedLit = furnace.MissingShafts == 0;
                return (gotMade == made && gotLeft == left && slag == wantedSlag && lit == wantedLit && refused == "",
                    $"made {gotMade}/{made}, slag {slag}/{wantedSlag}, ore left {gotLeft}/{left}, lit {lit}, air on this piece {furnace.AirUsed:0.0}{BellowsDetail(pos)}{refused}");
            }));
        }

        #endregion

        #region Checks without waiting

        private (bool, string) CheckHelveHammer()
        {
            SmithingRecipe recipe = Recipe(PickaxeRecipe, "iron");
            BlockEntityAnvil anvil = Anvil(recipe, "workitem-iron", () =>
            {
                byte[,,] voxels = null;
                ItemIngot.CreateVoxelsFromIngot(sapi, ref voxels);
                return voxels;
            });
            int hits = 0;
            while (anvil.WorkItemStack != null && hits < 1000)
            {
                anvil.OnHelveHammerHit();
                hits++;
            }
            ItemStack made = PickUp(anvil.Pos);
            int quality = SmithingQuality.Get(made);
            return (made?.Collectible.Code.Path == "pickaxehead-iron" && quality == mod.Config.MachineQuality && hits > 50,
                $"{made?.Collectible.Code} after {hits} hits, quality {quality}");
        }

        /// <summary>A finished shape with so many strikes behind it: what quality comes off the anvil, and what does it do on the tool?</summary>
        private (bool, string) CheckQuality(int expected)
        {
            SmithingRecipe recipe = Recipe(PickaxeRecipe, "copper");
            int voxelCount = AnvilCare.CountVoxels(recipe);
            BlockEntityAnvil anvil = Anvil(recipe, "workitem-copper", () =>
            {
                var voxels = new byte[16, 6, 16];
                for (int x = 0; x < 16; x++) for (int y = 0; y < recipe.QuantityLayers; y++) for (int z = 0; z < 16; z++)
                    voxels[x, y, z] = (byte)(recipe.Voxels[x, y, z] ? EnumVoxelMaterial.Metal : EnumVoxelMaterial.Empty);
                return voxels;
            });
            int strikes = expected == 0 ? voxelCount * 3 : SmithingQuality.StrikeLimit(mod.Config, expected, voxelCount);
            for (int i = 0; i < strikes; i++) AnvilCare.AddStrike(anvil.WorkItemStack);
            anvil.CheckIfFinished(null);

            ItemStack head = PickUp(anvil.Pos);
            if (head == null) return (false, "nothing came off the anvil");
            GridRecipe craft = sapi.World.GridRecipes.First(r => r.ResolvedIngredients?.Any(i => i?.ResolvedItemStack?.Collectible == head.Collectible) == true
                && r.Output?.ResolvedItemStack?.Collectible.Durability > 1);
            var output = new DummySlot(craft.Output.ResolvedItemStack.Clone());
            CollectibleObject tool = output.Itemstack.Collectible;
            tool.OnCreatedByCrafting(new ItemSlot[] { new DummySlot(head), new DummySlot(Stack("stick", 1)) }, output, craft);

            int durability = tool.GetMaxDurability(output.Itemstack);
            int wanted = (int)Math.Round(tool.Durability * (1 + SmithingQuality.Bonus(mod.Config.DurabilityBonus, expected)));
            float power = tool.GetAttackPower(output.Itemstack) / tool.AttackPower;
            float wantedPower = 1 + SmithingQuality.Bonus(mod.Config.PowerBonus, expected);
            bool ok = SmithingQuality.Get(head) == expected && SmithingQuality.Get(output.Itemstack) == expected
                && durability == wanted && Math.Abs(power - wantedPower) < 0.001f;
            return (ok, $"{strikes} strikes on {voxelCount} voxels: head {SmithingQuality.Get(head)}, {tool.Code} {SmithingQuality.Get(output.Itemstack)}, durability {durability} of {tool.Durability}, power x{power:0.00}");
        }

        private (bool, string) CheckShatter()
        {
            var slot = new DummySlot(Hot("axehead-steel", 1, 900));
            slot.Itemstack.Attributes.SetFloat("shatterchance", 1);
            Vec3d pos = origin.ToVec3d();
            for (int i = 0; i < 1000 && CollectibleBehaviorQuenchable.CoolToTemperature(sapi.World, slot, pos, 0.02f, 20, false); i++) { }

            string left = slot.Itemstack?.Collectible.Code.ToString() ?? "nothing";
            return (left == "smithingexpansion:shatteredhead-steel", "left " + left);
        }

        private (bool, string) CheckReforge()
        {
            BlockEntityAnvil anvil = Anvil(null, null, null);
            ItemStack broken = Hot("smithingexpansion:shatteredhead-iron", 1, 900);
            var workable = (IAnvilWorkable)broken.Collectible;
            int recipes = workable.GetMatchingRecipes(broken).Count;
            ItemStack workItem = workable.TryPlaceOn(broken, anvil);
            int voxels = anvil.Voxels.Cast<byte>().Count(v => v == (byte)EnumVoxelMaterial.Metal);
            return (workItem?.Collectible.Code.Path == "workitem-iron" && voxels == workable.VoxelCountForHandbook(broken) && recipes > 5,
                $"{workItem?.Collectible.Code}, {voxels} voxels, {recipes} recipes, anvil tier {workable.GetRequiredAnvilTier(broken)}");
        }

        private (bool, string) CheckRecipes()
        {
            string[] wanted =
            {
                "smithingexpansion:rollingmill-north", "smithingexpansion:drawbench-north", "smithingexpansion:mailrings-iron",
                "game:metalchain-iron", "game:metalbit-steel", "game:bellows-large-north",
                "smithingexpansion:blastfurnace-cold-north", "smithingexpansion:blastfurnaceshaft", "smithingexpansion:fineryforge-cold-north", "smithingexpansion:slagbricks"
            };
            var made = sapi.World.GridRecipes.Select(r => r.Output?.ResolvedItemStack?.Collectible.Code.ToString()).ToHashSet();
            var missing = wanted.Where(code => !made.Contains(code)).ToList();
            return (missing.Count == 0, missing.Count == 0 ? "all there" : "no recipe for " + string.Join(", ", missing));
        }

        private SmithingRecipe Recipe(string name, string metal)
        {
            return sapi.GetSmithingRecipes().First(r => r.Output.ResolvedItemstack.Collectible.Code.Path == name + "head-" + metal);
        }

        /// <summary>An anvil in the spot after the rigs, with a hot piece on it.</summary>
        private BlockEntityAnvil Anvil(SmithingRecipe recipe, string workItem, Func<byte[,,]> shape)
        {
            BlockPos pos = NextSpot();
            Blocks.SetBlock(0, pos);
            Set("anvil-singlehorn-iron", pos);
            var anvil = (BlockEntityAnvil)Blocks.GetBlockEntity(pos);
            if (workItem == null) return anvil;

            var tree = new TreeAttribute();
            anvil.ToTreeAttributes(tree);
            tree.SetBytes("voxels", BlockEntityAnvil.serializeVoxels(shape()));
            tree.SetItemstack("workItemStack", Hot(workItem, 1, 1000));
            tree.SetInt("selectedRecipeId", recipe.RecipeId);
            anvil.FromTreeAttributes(tree, sapi.World);
            return anvil;
        }

        private ItemStack PickUp(BlockPos pos)
        {
            Entity dropped = sapi.World.GetEntitiesAround(pos.ToVec3d().Add(0.5, 0.6, 0.5), 2, 2, e => e is EntityItem { Alive: true }).FirstOrDefault();
            ItemStack stack = (dropped as EntityItem)?.Itemstack.Clone();
            dropped?.Die(EnumDespawnReason.Removed);
            return stack;
        }

        #endregion

        private TextCommandResult Report()
        {
            if (rigs.Count == 0) return TextCommandResult.Error("Nothing built yet");

            var checks = new List<(string name, Func<(bool ok, string detail)> check)>(rigs)
            {
                ("helve-any-recipe", CheckHelveHammer),
                ("quality-plain", () => CheckQuality(0)),
                ("quality-good", () => CheckQuality(1)),
                ("quality-fine", () => CheckQuality(2)),
                ("quality-masterwork", () => CheckQuality(3)),
                ("shattered-head", CheckShatter),
                ("reforge", CheckReforge),
                ("recipes", CheckRecipes)
            };
            var sb = new StringBuilder();
            int passed = 0;
            foreach (var (name, check) in checks)
            {
                bool ok;
                string detail;
                try
                {
                    (ok, detail) = check();
                }
                catch (Exception e)
                {
                    (ok, detail) = (false, e.ToString());
                }
                if (ok) passed++;
                sb.AppendLine($"{(ok ? "PASS" : "FAIL")} {name}: {detail}");
            }
            sb.Append($"{passed}/{checks.Count} passed");
            return TextCommandResult.Success(sb.ToString());
        }

        private void Set(string code, BlockPos pos)
        {
            Block block = sapi.World.GetBlock(new AssetLocation(code));
            if (block == null)
            {
                mod.Mod.Logger.Error("Test rig block not found: " + code);
                return;
            }
            Blocks.SetBlock(block.Id, pos);
        }

        private ItemStack Stack(string code, int quantity) => new ItemStack(sapi.World.GetItem(new AssetLocation(code)), quantity);

        private ItemStack Hot(string code, int quantity, float temperature)
        {
            ItemStack stack = Stack(code, quantity);
            stack.Collectible.SetTemperature(sapi.World, stack, temperature);
            return stack;
        }

        private void Clear()
        {
            if (origin != null)
            {
                Blocks.WalkBlocks(origin.AddCopy(-6, -3, -4), origin.AddCopy(PerRow * Spacing, 4, (rigs.Count / PerRow + 1) * Spacing),
                    (block, x, y, z) => { if (block.Id != 0) Blocks.SetBlock(0, new BlockPos(x, y, z, 0)); });
            }
            rigs.Clear();
        }
    }
}

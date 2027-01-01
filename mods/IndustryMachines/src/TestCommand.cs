using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace IndustryMachines
{
    /// <summary>
    /// /machinetest build | report | clear: floats small test rigs high above spawn, works them with a
    /// pretend player and says whether each did what it should. Runs from the server console.
    /// </summary>
    public class TestCommand
    {
        private const int Height = 40;
        private const int Spacing = 5;
        private const int PerRow = 6;
        private const string TestWorker = "machinetest";

        private readonly ICoreServerAPI sapi;
        private readonly IndustryMachinesModSystem mod;
        private readonly List<Rig> rigs = new List<Rig>();
        private readonly List<Entity> animals = new List<Entity>();
        private BlockPos origin;
        private long listener;

        private class Rig
        {
            public string Name;
            public BlockPos Pos;
            public bool Worked = true;
            /// <summary>What each of the three slots should hold in the end, as "code quantity"; null for empty.</summary>
            public string[] Expected;
            public string ExpectedBelow;
        }

        public TestCommand(ICoreServerAPI sapi, IndustryMachinesModSystem mod)
        {
            this.sapi = sapi;
            this.mod = mod;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("machinetest")
                .WithDescription("Spinning wheel and loom test rigs above spawn: build, wait 40 seconds, then report")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("build").HandleWith(_ => Build()).EndSubCommand()
                .BeginSubCommand("report").HandleWith(_ => Report()).EndSubCommand()
                .BeginSubCommand("clear").HandleWith(_ => { Clear(); return TextCommandResult.Success("Cleared"); }).EndSubCommand();
        }

        private TextCommandResult Build()
        {
            Clear();
            origin = sapi.World.DefaultSpawnPosition.AsBlockPos;
            origin.Y = sapi.World.BlockAccessor.GetRainMapHeightAt(origin.X, origin.Z) + Height;
            // With no player online the chunks around spawn unload within seconds.
            int cx = origin.X / GlobalConstants.ChunkSize, cz = origin.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions { KeepLoaded = true });

            const string wheel = "spinningwheel", loom = "loom", our = "industrymachines:";
            Add("spin-twine", wheel, new[] { "game:flaxfibers 10" }, "game:flaxfibers 1", null, "game:flaxtwine 3");
            Add("spin-yarn", wheel, new[] { our + "wool 6" }, null, null, our + "yarn-plain 3");
            Add("twist-cattail-rope", wheel, new[] { "game:cattailtops 8" }, null, null, "game:rope 2");
            Add("twist-papyrus-rope", wheel, new[] { "game:papyrustops 8" }, null, null, "game:rope 2");
            Add("twist-twine-rope", wheel, new[] { "game:flaxtwine 4" }, null, null, "game:rope 2");
            Add("nobody-spinning", wheel, new[] { "game:flaxfibers 9" }, "game:flaxfibers 9", null, null).Worked = false;
            Add("wheel-refuses-stone", wheel, new[] { "game:stone-granite 4" }, null, null, null);

            Add("weave-linen", loom, new[] { "game:flaxtwine 7" }, "game:flaxtwine 1", null, "game:linen-normal-down 2");
            string[] twineCloths = { "game:linen-normal-down 1", our + "sailcloth 1", "game:linen-offset-down 1", "game:linen-diamond-down 1", "game:linen-square-down 1" };
            for (int i = 1; i < twineCloths.Length; i++)
            {
                int used = i == 1 ? 5 : 3;
                Rig rig = Add("choice-" + i, loom, new[] { "game:flaxtwine " + used }, null, null, twineCloths[i]);
                for (int n = 0; n < i; n++) At(rig).NextChoice();
            }
            Add("weave-white-wool", loom, new[] { our + "yarn-plain 6" }, null, null, our + "woolcloth-white-down 2");
            Add("weave-blue-wool", loom, new[] { our + "yarn-blue 3" }, null, null, our + "woolcloth-blue-down 1");
            Add("weave-striped", loom, new[] { "game:flaxtwine 4", our + "yarn-red 4" }, null, null, our + "patternedcloth-striped-red-down 2");
            Rig herringbone = Add("yarn-first-then-twine", loom, new[] { our + "yarn-green 2", "game:flaxtwine 3" }, "game:flaxtwine 1", null, our + "patternedcloth-herringbone-green-down 1");
            for (int n = 0; n < 3; n++) At(herringbone).NextChoice();

            Rig full = Add("full-loom-waits", loom, new[] { "game:flaxtwine 9" }, "game:flaxtwine 6", null, null);
            int max = Stack("game:linen-normal-down 1").Collectible.MaxStackSize;
            full.Expected[2] = "game:linen-normal-down " + max;
            At(full).OutputSlot.Itemstack = Stack("game:linen-normal-down " + (max - 1));

            Rig hopper = Add("hopper-in-chute-out", wheel, new string[0], null, null, null);
            Set("game:hopper", hopper.Pos.UpCopy());
            var above = (BlockEntityContainer)sapi.World.BlockAccessor.GetBlockEntity(hopper.Pos.UpCopy());
            above.Inventory[0].Itemstack = Stack("game:flaxfibers 9");
            above.Inventory[0].MarkDirty();
            Set("game:chute-straight-ud", hopper.Pos.DownCopy());
            Set("game:chest-south", hopper.Pos.DownCopy(2));
            hopper.ExpectedBelow = "game:flaxtwine 3";

            listener = sapi.Event.RegisterGameTickListener(_ =>
            {
                foreach (Rig rig in rigs.Where(r => r.Worked)) At(rig)?.SetWorker(TestWorker, true);
            }, 250);

            return TextCommandResult.Success(rigs.Count + " rigs built, first at " + rigs[0].Pos);
        }

        private Rig Add(string name, string machine, string[] load, string input, string weft, string output)
        {
            var rig = new Rig
            {
                Name = name,
                Pos = origin.AddCopy(rigs.Count % PerRow * Spacing, 0, rigs.Count / PerRow * Spacing),
                Expected = new[] { input, weft, output }
            };
            rigs.Add(rig);
            Set("industrymachines:" + machine + "-" + BlockFacing.HORIZONTALS[rigs.Count % 4].Code, rig.Pos);
            foreach (string stack in load) At(rig).TryAdd(new DummySlot(Stack(stack)));
            return rig;
        }

        private BlockEntityTextileMachine At(Rig rig) => sapi.World.BlockAccessor.GetBlockEntity(rig.Pos) as BlockEntityTextileMachine;

        private void Set(string code, BlockPos pos)
        {
            Block block = sapi.World.GetBlock(new AssetLocation(code)) ?? throw new Exception("Test block not found: " + code);
            sapi.World.BlockAccessor.SetBlock(block.Id, pos);
        }

        private ItemStack Stack(string text)
        {
            string[] parts = text.Split(' ');
            var code = new AssetLocation(parts[0]);
            CollectibleObject collectible = (CollectibleObject)sapi.World.GetItem(code) ?? sapi.World.GetBlock(code);
            if (collectible == null || collectible.Id == 0) throw new Exception("Test item not found: " + code);
            return new ItemStack(collectible, int.Parse(parts[1]));
        }

        private static string Describe(ItemStack stack) => stack == null ? null : stack.Collectible.Code + " " + stack.StackSize;

        private TextCommandResult Report()
        {
            if (rigs.Count == 0) return TextCommandResult.Error("Nothing built yet");

            var sb = new StringBuilder();
            int passed = 0, total = 0;
            void Check(string name, bool ok, string detail)
            {
                total++;
                if (ok) passed++;
                sb.AppendLine((ok ? "PASS " : "FAIL ") + name + ": " + detail);
            }

            foreach (Rig rig in rigs)
            {
                BlockEntityTextileMachine be = At(rig);
                if (be == null)
                {
                    Check(rig.Name, false, "no machine there");
                    continue;
                }
                string[] found = be.Inventory.Select(s => Describe(s.Itemstack)).ToArray();
                bool ok = found.SequenceEqual(rig.Expected);
                string detail = string.Join(" | ", found.Select(f => f ?? "empty"));
                if (rig.ExpectedBelow != null)
                {
                    var chest = sapi.World.BlockAccessor.GetBlockEntity(rig.Pos.DownCopy(2)) as BlockEntityContainer;
                    string below = string.Join(", ", chest?.GetNonEmptyContentStacks().Select(Describe) ?? new string[0]);
                    ok &= below == rig.ExpectedBelow;
                    detail += ", chest below: " + below;
                }
                Check(rig.Name, ok, detail);
            }

            CheckSaving(Check);
            CheckTakingOut(Check);
            CheckRecipes(Check);
            CheckAnimals(Check);
            sb.Append(passed + "/" + total + " passed");
            return TextCommandResult.Success(sb.ToString());
        }

        private void CheckSaving(Action<string, bool, string> check)
        {
            BlockEntityTextileMachine from = At(rigs.First(r => r.Name == "yarn-first-then-twine"));
            from.TryAdd(new DummySlot(Stack("industrymachines:yarn-green 2")));
            string before = Describe(from.Current?.Output);
            var tree = new TreeAttribute();
            from.ToTreeAttributes(tree);
            from.FromTreeAttributes(tree, sapi.World);
            string after = Describe(from.Current?.Output);
            check("save-and-load", before != null && before == after && from.Speed == 0, "chosen cloth " + before + " then " + after);
        }

        private void CheckTakingOut(Action<string, bool, string> check)
        {
            // Holds cloth, weft and warp after the saving check.
            BlockEntityTextileMachine be = At(rigs.First(r => r.Name == "yarn-first-then-twine"));
            string order = string.Join(", ", Enumerable.Range(0, 3).Select(_ => Describe(be.TakeOut())));
            check("take-out-order", be.Inventory.Empty
                && order == "industrymachines:patternedcloth-herringbone-green-down 1, industrymachines:yarn-green 2, game:flaxtwine 1", order);
        }

        private void CheckRecipes(Action<string, bool, string> check)
        {
            check("textile-recipes", mod.Recipes.All.Count == 61, mod.Recipes.All.Count + " of 61 loaded");

            string[] outputs =
            {
                "industrymachines:spinningwheel-north", "industrymachines:loom-north", "game:clothes-shoulder-woolen-scarf",
                "game:clothes-upperbody-woolen-shirt", "game:clothes-lowerbody-warm-woolen-pants", "game:clothes-lowerbody-woolen-leggings",
                "game:clothes-foot-wool-lined-knee-high-boots", "game:hoovedwearables-blanket-wool"
            };
            var missing = outputs.Where(o => !sapi.World.GridRecipes.Any(r => r.Output?.ResolvedItemStack?.Collectible.Code.ToString() == o)).ToList();
            check("grid-recipes", missing.Count == 0, missing.Count == 0 ? outputs.Length + " loaded" : "missing " + string.Join(", ", missing));

            foreach (string sail in new[] { "game:sail-small", "game:sail-large" })
            {
                int count = sapi.World.GridRecipes.Count(r => r.Output?.ResolvedItemStack?.Collectible.Code.ToString() == sail
                    && r.ResolvedIngredients?.Any(i => i?.Code?.Path == "sailcloth") == true);
                check("sailcloth-" + sail, count > 0, count + " loaded");
            }

            var dyed = sapi.GetBarrelRecipes().Where(r => r.Output?.ResolvedItemStack?.Collectible.Code.Domain == "industrymachines")
                .Select(r => r.Output.ResolvedItemStack.Collectible.Code.Path).Distinct().ToList();
            check("dyed-yarn", dyed.Count == 10, dyed.Count + " of 10 colours");
        }

        private void CheckAnimals(Action<string, bool, string> check)
        {
            foreach (string code in new[] { "sheep-bighorn-adult-female", "sheep-mouflon-adult-male", "goat-angora-adult-female", "goat-muskox-adult-male" })
            {
                EntityBehaviorShearable fleece = Spawn(code)?.GetBehavior<EntityBehaviorShearable>();
                if (fleece == null)
                {
                    check("shear-" + code, false, "no fleece");
                    continue;
                }

                // Shorn by itself: any living thing will do as the one holding the shears.
                var shears = new DummySlot(Stack("game:shears-copper 1"));
                int durability = shears.Itemstack.Collectible.GetRemainingDurability(shears.Itemstack);
                int full = fleece.WoolNow;
                var handled = EnumHandling.PassThrough;
                fleece.OnInteract((EntityAgent)fleece.entity, shears, new Vec3d(), EnumInteractMode.Interact, ref handled);
                int wear = durability - shears.Itemstack.Collectible.GetRemainingDurability(shears.Itemstack);
                int shorn = fleece.WoolNow;

                fleece.entity.WatchedAttributes.SetDouble("industrymachines:lastShornTotalDays", sapi.World.Calendar.TotalDays - 9);
                int half = fleece.WoolNow;
                check("shear-" + code, full == 6 && shorn == 0 && half == 3 && wear == 5 && handled == EnumHandling.PreventSubsequent,
                    $"wool full {full}, just shorn {shorn}, after 9 days {half}, shears wear {wear}");
            }

            Entity plain = Spawn("goat-sirohi-adult-female");
            check("other-goats-have-none", plain != null && !plain.HasBehavior<EntityBehaviorShearable>(), plain == null ? "goat not found" : "no fleece");
        }

        private Entity Spawn(string code)
        {
            EntityProperties type = sapi.World.GetEntityType(new AssetLocation("game", code));
            if (type == null) return null;
            Entity entity = sapi.World.ClassRegistry.CreateEntity(type);
            entity.Pos.SetPos(origin.X - 3.5, origin.Y, origin.Z - 3.5);
            sapi.World.SpawnEntity(entity);
            animals.Add(entity);
            return entity;
        }

        private void Clear()
        {
            sapi.Event.UnregisterGameTickListener(listener);
            foreach (Rig rig in rigs)
            {
                for (int dy = 1; dy >= -2; dy--) sapi.World.BlockAccessor.SetBlock(0, rig.Pos.AddCopy(0, dy, 0));
            }
            rigs.Clear();
            foreach (Entity animal in animals) animal.Die(EnumDespawnReason.Removed);
            animals.Clear();
        }
    }
}

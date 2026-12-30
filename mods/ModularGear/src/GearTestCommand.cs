using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace ModularGear
{
    /// <summary>/modgeartest: runs the wear, mending and recipe rules on item stacks in memory. Touches nothing in the world.</summary>
    public class GearTestCommand
    {
        private readonly ICoreServerAPI api;
        private readonly ModularGearSystem system;
        private readonly List<string> failures = new List<string>();
        private int checks;

        private GearTestCommand(ICoreServerAPI api, ModularGearSystem system)
        {
            this.api = api;
            this.system = system;
        }

        public static void Register(ICoreServerAPI api, ModularGearSystem system)
        {
            api.ChatCommands.Create("modgeartest")
                .WithDescription("Check the Modular Gear rules on test items")
                .RequiresPrivilege(Privilege.controlserver)
                .HandleWith(_ => new GearTestCommand(api, system).Run());
        }

        private TextCommandResult Run()
        {
            Check(system.FailedRecipes == 0, "all recipes load");

            ArmorTests armor = new ArmorTests(api, Check);
            foreach (Action test in new Action[] { OldTool, DullAndCracked, Sharpening, Handles, Bindings, TakeApart, Bow, Shield, SwordGuard, Arrows, Crafting, VanillaRecipe, Quenched, EveryTool, ArmorCrafting }.Concat(armor.All))
            {
                try
                {
                    test();
                }
                catch (Exception e)
                {
                    failures.Add(test.Method.Name + " threw " + e.GetType().Name + ": " + e.Message);
                    api.Logger.Error(e);
                }
            }

            StringBuilder report = new StringBuilder();
            report.AppendLine($"Modular Gear: {system.ToolCount} tools, {system.HeadCount} heads, {system.PartCount} parts, {system.ArrowCount} arrows, {system.RecipeCount} recipes");
            report.AppendLine(armor.Summary);
            report.AppendLine($"{checks} checks, {failures.Count} failed");
            foreach (string failure in failures) report.AppendLine("FAILED: " + failure);
            return failures.Count == 0 ? TextCommandResult.Success(report.ToString()) : TextCommandResult.Error(report.ToString());
        }

        // --- Tests ---

        private void ArmorCrafting()
        {
            ItemStack plate = Stack("game:metalplate-iron"), hammer = Stack("game:hammer-copper"), strap = Stack("modulargear:strap-leather");
            ItemStack made = CraftAny("piece-breastplate-plate-iron", plate, hammer, null, plate, null, null, strap);
            Check(made?.StackSize == 1, "a breastplate can be made");
            Check(CraftAny("piece-pauldron-plate-iron", plate, strap, strap, hammer)?.StackSize == 2, "pauldrons come in pairs");
            if (made == null) return;

            ItemStack nails = Stack("game:metalnailsandstrips-iron");
            Check(Craft(GearOp.MendArmor, made, nails, hammer) == null, "a whole piece can't be mended");
            made.Collectible.SetDurability(made, 0);
            ItemStack mended = Craft(GearOp.MendArmor, made, nails, hammer);
            Check(mended != null && Math.Abs(Left(mended) * 2 - Max(mended)) <= 1, "mending restores half");
        }

        /// <summary>A stack as an old save holds it: a durability and nothing else.</summary>
        private void OldTool()
        {
            ItemStack pick = Stack("game:pickaxe-iron");
            pick.Attributes.SetInt("durability", 400);

            Check(Max(pick) == 1000 && Left(pick) == 400, "old tool keeps its durability");
            Check(Modular(pick).GetFaults(pick) == EnumGearFault.None, "old tool is in working order");
            Check(Speed(pick, EnumBlockMaterial.Stone) == pick.Collectible.MiningSpeed[EnumBlockMaterial.Stone], "old tool mines at vanilla speed");

            Use(pick, 100);
            Check(Left(pick) == 300, "use takes the same durability as vanilla");
        }

        private void DullAndCracked()
        {
            ItemStack pick = Stack("game:pickaxe-copper");
            int max = Max(pick);
            float speed = Speed(pick, EnumBlockMaterial.Stone);

            // The parts it comes with must not give out before a vanilla tool would have
            Use(pick, max - 2);
            Check(Modular(pick).GetFaults(pick) == EnumGearFault.None, "plain parts last one vanilla life");

            Use(pick, 5);
            EnumGearFault faults = Modular(pick).GetFaults(pick);
            Check(faults == EnumGearFault.Dull && pick.StackSize == 1, "worn tool is dull, not gone: " + faults);
            Check(Left(pick) == 1, "durability stops at 1");
            Check(Speed(pick, EnumBlockMaterial.Stone) < speed && Speed(pick, EnumBlockMaterial.Stone) >= 1f, "dull tool is slower");

            new GearState(pick).HeadLife = 0.2f;
            Check(!Modular(pick).IsUsable(pick), "ground-down head is spent");
            DummySlot slot = new DummySlot(pick);
            Check(pick.Collectible.GetTool(slot) == null && pick.Collectible.GetToolTier(slot) == 0, "broken tool counts as no tool");
            Check(Speed(pick, EnumBlockMaterial.Stone) <= 1f, "broken tool mines like a bare hand");
            float before = new GearState(pick).HeadLife;
            Use(pick, 50);
            Check(new GearState(pick).HeadLife == before, "broken tool stops wearing");
        }

        private void Sharpening()
        {
            ItemStack pick = Stack("game:pickaxe-iron");
            Check(Craft(GearOp.Sharpen, pick, Stack("modulargear:whetstone-coarse")) == null, "sharp tool can't be sharpened");

            pick.Attributes.SetInt("durability", 1);
            ItemStack sharp = Craft(GearOp.Sharpen, pick, Stack("modulargear:whetstone-coarse"));
            Check(sharp != null && Math.Abs(Max(sharp) - 750) <= 2 && Left(sharp) == Max(sharp), "coarse whetstone costs a quarter of the head: " + Describe(sharp));

            int rounds = 0;
            while (sharp != null && rounds < 20)
            {
                pick = sharp;
                pick.Attributes.SetInt("durability", 1);
                sharp = Craft(GearOp.Sharpen, pick, Stack("modulargear:whetstone-fine"));
                rounds++;
                if (sharp != null && !Modular(sharp).IsUsable(sharp)) break;
            }
            Check(rounds is > 2 and < 8 && Modular(pick).IsUsable(pick), "sharpening ends before the head cracks: " + rounds);
        }

        private void Handles()
        {
            ItemStack pick = Stack("game:pickaxe-iron");
            new GearState(pick).SetWear(PartKind.Handle, 1f);
            Check((Modular(pick).GetFaults(pick) & EnumGearFault.HandleBroken) != 0, "worn-out handle breaks");
            pick.Attributes.SetInt("durability", 321);

            ItemStack mended = Craft(GearOp.Handle, pick, Stack("modulargear:haft-pine"));
            Check(mended != null && Modular(mended).IsUsable(mended) && Left(mended) == 321, "new handle mends it and leaves the edge alone");
            if (mended == null) return;
            Check(Speed(mended, EnumBlockMaterial.Stone) > Speed(Stack("game:pickaxe-iron"), EnumBlockMaterial.Stone), "good handle is faster");

            Use(mended, 100);
            ItemSlot[] grid = Grid(mended, Stack("modulargear:haft-oak"));
            GridRecipe recipe = Find(GearOp.Handle, grid);
            DummySlot output = new DummySlot();
            recipe.GenerateOutputStack(grid, output);
            bool handled = output.Itemstack.Collectible.ConsumeCraftingIngredients(grid, output, recipe);
            ItemStack old = grid[0].Itemstack;
            Check(handled && old?.Collectible.Code.Path == "haft-pine" && new GearState(old).LooseWear > 0f && grid[1].StackSize == 3, "old handle is handed back with its wear");
        }

        private void Bindings()
        {
            ItemStack axe = Stack("game:axe-flint");
            new GearState(axe).SetWear(PartKind.Binding, 1f);
            Check(Modular(axe).GetFaults(axe) == EnumGearFault.Loose, "worn binding makes it loose");

            for (int i = 0; i < 1000 && !new GearState(axe).HeadOff; i++)
            {
                axe.Attributes.SetInt("durability", 60);
                new GearState(axe).SetWear(PartKind.Handle, 0f);
                Use(axe, 1);
            }
            Check(new GearState(axe).HeadOff && !Modular(axe).IsUsable(axe), "loose head comes off in the end");

            ItemStack mended = Craft(GearOp.Binding, axe, Stack("modulargear:strap-leather"));
            Check(mended != null && Modular(mended).GetFaults(mended) == EnumGearFault.None, "new binding puts it back on");
            Check(Craft(GearOp.Binding, Stack("game:axe-flint"), Stack("game:flaxtwine")) != null, "twine works as a binding");
            Check(Craft(GearOp.Binding, Stack("game:axe-felling-iron"), Stack("modulargear:strap-leather")) == null, "iron axe has no binding");
        }

        private void TakeApart()
        {
            ItemStack fresh = Craft(GearOp.Disassemble, Stack("game:pickaxe-tinbronze"));
            Check(fresh != null && fresh.Collectible.Code.Path == "pickaxehead-tinbronze" && fresh.Attributes.Count == 0, "unused head stacks with new ones");

            ItemStack pick = Craft(GearOp.Assemble, Stack("game:pickaxehead-tinbronze"), Stack("modulargear:haft-oak"), Stack("modulargear:strap-rawhide"));
            Check(pick != null && new GearState(pick).GetPart(PartKind.Handle) == "modulargear:haft-oak" && new GearState(pick).GetPart(PartKind.Binding) == "modulargear:strap-rawhide", "assembled with the parts used: " + Describe(pick));
            if (pick == null) return;

            new GearState(pick).HeadLife = 0.6f;
            pick.Attributes.SetInt("durability", Max(pick) / 2);
            int left = Left(pick);

            ItemSlot[] grid = Grid(pick);
            GridRecipe recipe = Find(GearOp.Disassemble, grid);
            DummySlot output = new DummySlot();
            recipe.GenerateOutputStack(grid, output);
            output.Itemstack.Collectible.ConsumeCraftingIngredients(grid, output, recipe);
            Check(grid.Count(s => s.Itemstack?.Collectible.Code.Path == "haft-oak") == 1, "handle comes back");

            ItemStack again = Craft(GearOp.Assemble, output.Itemstack, Stack("modulargear:haft-birch"));
            Check(again != null && Math.Abs(Left(again) - left) <= 2 && Math.Abs(new GearState(again).HeadLife - 0.6f) < 0.01f, "head keeps its wear through it: " + Describe(again));
        }

        private void Bow()
        {
            ItemStack bow = Stack("game:bow-long");
            Use(bow, 800);
            Check(!Modular(bow).IsUsable(bow) && Craft(GearOp.Sharpen, bow, Stack("modulargear:whetstone-fine")) == null, "worn-out bow is unusable and can't be sharpened");
            ItemStack mended = Craft(GearOp.NewHead, bow, Stack("game:bowstave-long-dry"));
            Check(mended != null && Left(mended) == 750, "new stave restores it");

            new GearState(mended).SetWear(PartKind.String, 1f);
            Check(!Modular(mended).IsUsable(mended), "snapped string stops it");
            mended = Craft(GearOp.String, mended, Stack("game:flaxtwine"));
            Check(mended != null && Modular(mended).IsUsable(mended), "new string mends it");
        }

        private void Shield()
        {
            ItemStack shield = Stack("game:shield-crude");
            Use(shield, 200);
            EnumGearFault faults = Modular(shield).GetFaults(shield);
            Check(faults == EnumGearFault.Split && Modular(shield).IsUsable(shield), "worn shield is split but still works: " + faults);
            ItemStack mended = Craft(GearOp.NewHead, shield, Stack("game:stick"));
            Check(mended != null && Left(mended) == 80, "sticks mend a crude shield");

            ItemStack round = Stack("game:shield-woodmetal");
            round.Attributes.SetString("wood", "oak");
            Use(round, 2000);
            mended = Craft(GearOp.NewHead, round, Stack("game:plank-pine"));
            Check(mended != null && Left(mended) == Max(mended) && mended.Attributes.GetString("wood") == "oak", "planks mend a round shield and leave its look alone: " + Describe(mended));
        }

        private void SwordGuard()
        {
            ItemStack falx = Stack("game:blade-falx-iron");
            ItemStack fitted = Craft(GearOp.Guard, falx, Stack("modulargear:guard-steel"));
            Check(fitted != null && fitted.Collectible.GetAttackPower(fitted) > falx.Collectible.GetAttackPower(falx), "guard adds damage: " + Describe(fitted));
            if (fitted == null) return;

            Use(fitted, 500);
            Check(new GearState(fitted).GetWear(PartKind.Guard) == 0f, "guard doesn't wear");

            ItemSlot[] grid = Grid(fitted);
            GridRecipe recipe = Find(GearOp.Disassemble, grid);
            DummySlot output = new DummySlot();
            recipe.GenerateOutputStack(grid, output);
            output.Itemstack.Collectible.ConsumeCraftingIngredients(grid, output, recipe);
            Check(grid.Any(s => s.Itemstack?.Collectible.Code.Path == "guard-steel"), "guard comes back");
            Check(CraftAny("guard-iron", Stack("game:hammer-copper"), Stack("game:chisel-copper"), Stack("game:metalnailsandstrips-iron")) != null, "guard can be made");
        }

        private void Arrows()
        {
            string head = api.World.GetItem(new AssetLocation("game:arrow-iron")).Attributes[ModularGearSystem.BrokenArrowAttribute].AsString();
            string crude = api.World.GetItem(new AssetLocation("game:arrow-crude")).Attributes[ModularGearSystem.BrokenArrowAttribute].AsString();
            Check(head == "game:arrowhead-iron" && crude == "game:arrowhead-flint", "broken arrows leave their heads: " + head + ", " + crude);
        }

        /// <summary>Broken tools can't be used in recipes, dull ones can.</summary>
        private void Crafting()
        {
            ItemStack axe = Stack("game:axe-felling-copper");
            ItemStack log = new ItemStack(api.World.GetBlock(new AssetLocation("game:log-placed-oak-ud")));
            Check(FindAny("firewood", axe, null, null, log) != null, "axe makes firewood");
            axe.Attributes.SetInt("durability", 1);
            Check(FindAny("firewood", axe, null, null, log) != null, "dull axe makes firewood");
            new GearState(axe).HeadOff = true;
            Check(FindAny("firewood", axe, null, null, log) == null, "broken axe makes none");
        }

        private void VanillaRecipe()
        {
            ItemStack pick = CraftAny("pickaxe-iron", Stack("game:pickaxehead-iron"), null, null, Stack("game:stick"));
            Check(pick != null && Modular(pick).GetFaults(pick) == EnumGearFault.None && Left(pick) == 1000, "vanilla recipe still works: " + Describe(pick));

            ItemStack bits = CraftAny("metalbit-iron", Stack("game:chisel-copper"), null, null, Stack("game:pickaxehead-iron"));
            Check(bits != null, "head can be cut into bits");
            Check(CraftAny("haft-oak", Stack("game:knife-generic-flint"), Stack("game:plank-oak")) != null, "handle can be carved");
            Check(CraftAny("whetstone-coarse", Stack("game:stone-granite"), Stack("game:stone-granite")) != null, "whetstone can be made");
            Check(CraftAny("strap-rawhide", Stack("game:knife-generic-flint"), Stack("game:hide-scraped-small")) != null, "rawhide strap can be cut");
        }

        private void Quenched()
        {
            ItemStack head = Stack("game:pickaxehead-iron");
            head.Attributes.SetFloat("powervalue", 0.1f);
            head.Attributes.SetFloat("durationbonus", 0.2f);
            head.Attributes.SetInt("quenchIteration", 2);

            ItemStack pick = Craft(GearOp.Assemble, head, Stack("modulargear:haft-oak"));
            Check(pick != null && Math.Abs(Max(pick) - 1200) <= 1 && Left(pick) == Max(pick), "quenching carries over: " + Describe(pick));
            ItemStack back = Craft(GearOp.Disassemble, pick);
            Check(back?.Attributes.GetInt("quenchIteration") == 2 && back.Attributes.GetFloat("durationbonus") == 0.2f, "and back to the head");

            // One from before the mod only has the buffs
            pick.Attributes.RemoveAttribute(GearState.TreeKey);
            back = Craft(GearOp.Disassemble, pick);
            Check(back != null && Math.Abs(back.Attributes.GetFloat("durationbonus") - 0.2f) < 0.01f && back.Attributes.GetInt("quenchIteration") > 0, "old quenched tool keeps its bonus: " + Describe(back));
        }

        /// <summary>Every modular tool survives being worn out completely, whatever its item class.</summary>
        private void EveryTool()
        {
            foreach (Item item in api.World.Items)
            {
                if (item?.Code == null || !item.HasBehavior<CollectibleBehaviorModularTool>()) continue;

                ItemStack stack = new ItemStack(item);
                var modular = Modular(stack);
                for (int i = 0; i < 400 && modular.IsUsable(stack); i++) Use(stack, Math.Max(1, item.Durability / 20));

                bool wornOut = modular.Setup.WorksWhenWorn ? (modular.GetFaults(stack) & EnumGearFault.Split) != 0 : !modular.IsUsable(stack);
                bool ok = wornOut && stack.StackSize == 1 && Left(stack) >= 1;
                if (item.MiningSpeed != null) ok &= item.GetMiningSpeeds(new DummySlot(stack)).Count == item.MiningSpeed.Count;
                ok &= !string.IsNullOrEmpty(stack.GetName());
                StringBuilder info = new StringBuilder();
                modular.GetHeldItemInfo(new DummySlot(stack), info, api.World, false);
                ok &= !info.ToString().Contains("modulargear:");
                Check(ok, item.Code + " wears out properly");
            }
        }

        // --- Helpers ---

        private void Check(bool ok, string what)
        {
            checks++;
            if (!ok) failures.Add(what);
        }

        private ItemStack Stack(string code)
        {
            Item item = api.World.GetItem(new AssetLocation(code)) ?? throw new Exception("no item " + code);
            return new ItemStack(item, item.MaxStackSize > 1 ? 4 : 1);
        }

        private static CollectibleBehaviorModularTool Modular(ItemStack stack) => stack.Collectible.GetBehavior<CollectibleBehaviorModularTool>();
        private static int Max(ItemStack stack) => stack.Collectible.GetMaxDurability(stack);
        private static int Left(ItemStack stack) => stack.Collectible.GetRemainingDurability(stack);
        private static float Speed(ItemStack stack, EnumBlockMaterial material) => stack.Collectible.GetMiningSpeeds(new DummySlot(stack))[material];
        private void Use(ItemStack stack, int amount) => stack.Collectible.DamageItem(api.World, null, new DummySlot(stack), amount);

        private static string Describe(ItemStack stack)
        {
            return stack == null ? "nothing" : $"{stack.Collectible.Code} {Left(stack)}/{Max(stack)} {stack.Attributes.ToJsonToken()}";
        }

        private static ItemSlot[] Grid(params ItemStack[] stacks)
        {
            ItemSlot[] grid = new ItemSlot[9];
            for (int i = 0; i < 9; i++) grid[i] = new DummySlot(i < stacks.Length ? stacks[i]?.Clone() : null);
            return grid;
        }

        private ItemStack Craft(GearOp op, params ItemStack[] inputs) => Output(Find(op, Grid(inputs)), inputs);
        private ItemStack CraftAny(string output, params ItemStack[] inputs) => Output(FindAny(output, inputs), inputs);

        private static ItemStack Output(GridRecipe recipe, ItemStack[] inputs)
        {
            if (recipe == null) return null;
            DummySlot output = new DummySlot();
            recipe.GenerateOutputStack(Grid(inputs), output);
            return output.Itemstack;
        }

        private GridRecipe Find(GearOp op, ItemSlot[] grid) => Matching(grid).FirstOrDefault(r => GearRecipes.GetOp(r) == op);

        private GridRecipe FindAny(string output, params ItemStack[] inputs)
        {
            return Matching(Grid(inputs)).FirstOrDefault(r => r.Output.Code.Path == output);
        }

        private static readonly MethodInfo shapeless = typeof(GridRecipe).GetMethod("MatchesShapeLess", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly MethodInfo shaped = typeof(GridRecipe).GetMethod("MatchesAtPosition", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            new[] { typeof(int), typeof(int), typeof(ItemSlot[]), typeof(int), typeof(int), typeof(IRecipeIngredient[]) });

        /// <summary>GridRecipe.Matches without the player it insists on. Shaped recipes are only tried in the top left corner.</summary>
        private IEnumerable<GridRecipe> Matching(ItemSlot[] grid)
        {
            foreach (GridRecipe recipe in api.World.GridRecipes)
            {
                if (!recipe.Enabled || recipe.ResolvedIngredients == null) continue;
                object match = recipe.Shapeless
                    ? shapeless.Invoke(recipe, new object[] { grid, api.World, recipe.ResolvedIngredients })
                    : shaped.Invoke(recipe, new object[] { 0, 0, grid, 3, recipe.Width, recipe.ResolvedIngredients });
                if ((bool)match) yield return recipe;
            }
        }
    }
}

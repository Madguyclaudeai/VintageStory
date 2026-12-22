using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Sawmill
{
    /// <summary>
    /// /sawmilltest build | report | clear: floats a row of small test rigs high above spawn and says
    /// whether each did what it should. Runs from the server console, so no player is needed.
    /// </summary>
    public class SawmillTestCommand
    {
        private const int Height = 40;
        private const int Spacing = 6;
        private const int Logs = 3;

        private readonly ICoreServerAPI sapi;
        private readonly SawmillModSystem mod;
        private readonly List<Rig> rigs = new List<Rig>();

        private class Rig
        {
            public string Name;
            public BlockPos Mill;
            public BlockPos Chest;
            public string Expected;
            public int ExpectedInChest, ExpectedInOutput, ExpectedInInput;
        }

        public SawmillTestCommand(ICoreServerAPI sapi, SawmillModSystem mod)
        {
            this.sapi = sapi;
            this.mod = mod;
        }

        public void Register()
        {
            sapi.ChatCommands.Create("sawmilltest")
                .WithDescription("Sawmill test rigs above spawn: build, wait about a minute, then report")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("build").HandleWith(_ => Build()).EndSubCommand()
                .BeginSubCommand("report").HandleWith(_ => Report()).EndSubCommand()
                .BeginSubCommand("clear").HandleWith(_ => { Clear(); return TextCommandResult.Success("Cleared"); }).EndSubCommand()
                .BeginSubCommand("cuts").HandleWith(_ => Cuts()).EndSubCommand();
        }

        private TextCommandResult Cuts()
        {
            return TextCommandResult.Success(mod.Cuts.Count + " cuts: " + string.Join(", ",
                mod.Cuts.All.Select(c => c.Key + " = " + c.Value.Output.StackSize + " " + c.Value.Output.Collectible.Code)));
        }

        private TextCommandResult Build()
        {
            Clear();
            KeepLoaded();
            const string log = "log-placed-oak-ud";

            // Each side in turn, logs from a hopper on top, timber into a chest in front.
            foreach (BlockFacing side in BlockFacing.HORIZONTALS)
            {
                Rig rig = Add("hopper-to-chest-" + side.Code, side, "plank-oak");
                Set("chest-south", rig.Chest);
                BlockPos hopper = rig.Mill.UpCopy();
                Set("hopper", hopper);
                Fill(hopper, 0, log, Logs);
                rig.ExpectedInChest = Logs * 12;
            }

            Rig slot = Add("output-slot", BlockFacing.NORTH, "plank-oak");
            Set("rock-granite", slot.Chest);
            Fill(slot.Mill, 0, log, Logs);
            slot.ExpectedInOutput = Logs * 12;

            // Nothing in front that takes timber, but a chute below carries it off.
            Rig chute = Add("chute-below", BlockFacing.NORTH, "plank-oak");
            Set("rock-granite", chute.Chest);
            chute.Chest = chute.Mill.DownCopy(2);
            Set("chest-south", chute.Chest);
            Set("chute-straight-ud", chute.Mill.DownCopy());
            Fill(chute.Mill, 0, log, Logs);
            chute.ExpectedInChest = Logs * 12;

            Rig ground = Add("drops-in-front", BlockFacing.NORTH, "plank-oak");
            Fill(ground.Mill, 1, "plank-oak", sapi.World.GetItem(new AssetLocation("plank-oak")).MaxStackSize);
            Fill(ground.Mill, 0, log, Logs);
            ground.ExpectedInOutput = sapi.World.GetItem(new AssetLocation("plank-oak")).MaxStackSize;

            // Room for one more log's planks only: it must stop, keep the other logs, and lose nothing.
            Rig full = Add("full-output-waits", BlockFacing.NORTH, "plank-oak");
            Set("rock-granite", full.Chest);
            int max = sapi.World.GetItem(new AssetLocation("plank-oak"))?.MaxStackSize ?? 64;
            Fill(full.Mill, 1, "plank-oak", max - 12);
            Fill(full.Mill, 0, log, Logs);
            full.ExpectedInOutput = max;
            full.ExpectedInInput = Logs - 1;

            Rig beams = Add("debarked-to-beams", BlockFacing.NORTH, "supportbeam-oak");
            Set("chest-south", beams.Chest);
            Fill(beams.Mill, 0, "debarkedlog-oak-ud", Logs);
            beams.ExpectedInChest = Logs * 3;

            Rig unpowered = Add("no-power-no-cut", BlockFacing.NORTH, "plank-oak", powered: false);
            Set("chest-south", unpowered.Chest);
            Fill(unpowered.Mill, 0, log, Logs);
            unpowered.ExpectedInInput = Logs;

            return TextCommandResult.Success(rigs.Count + " rigs built, first mill at " + rigs[0].Mill);
        }

        /// <summary>With no player online the chunks around spawn unload within seconds and the mills would stop.</summary>
        private void KeepLoaded()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = spawn.X / GlobalConstants.ChunkSize, cz = spawn.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions { KeepLoaded = true });
        }

        private Rig Add(string name, BlockFacing side, string expected, bool powered = true)
        {
            BlockPos mill = sapi.World.DefaultSpawnPosition.AsBlockPos;
            mill.Y = sapi.World.BlockAccessor.GetRainMapHeightAt(mill.X, mill.Z);
            if (rigs.Count > 0) mill.Set(rigs[0].Mill); else mill.Y += Height;
            mill.Add(rigs.Count * Spacing % (Spacing * 4), 0, rigs.Count / 4 * Spacing);

            var rig = new Rig { Name = name, Mill = mill, Chest = mill.AddCopy(side), Expected = expected };
            rigs.Add(rig);

            BlockFacing axleSide = side.GetCW();
            string axis = axleSide.Axis == EnumAxis.X ? "we" : "ns";
            Set("sawmill:sawmill-" + side.Code, mill);
            Set("woodenaxle-" + axis, mill.AddCopy(axleSide));
            // The creative rotor's power comes out opposite its "side", and it discovers the network when it is placed.
            if (powered) Set("creativerotor-" + axleSide.Code, mill.AddCopy(axleSide, 2));
            return rig;
        }

        private void Set(string code, BlockPos pos)
        {
            Block block = sapi.World.GetBlock(new AssetLocation(code));
            if (block == null)
            {
                mod.Mod.Logger.Error("Test rig block not found: " + code);
                return;
            }
            sapi.World.BlockAccessor.SetBlock(block.Id, pos);
        }

        private void Fill(BlockPos pos, int slot, string code, int quantity)
        {
            var loc = new AssetLocation(code);
            CollectibleObject collectible = (CollectibleObject)sapi.World.GetBlock(loc) ?? sapi.World.GetItem(loc);
            var be = sapi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntityContainer;
            if (collectible == null || be == null)
            {
                mod.Mod.Logger.Error("Test rig could not put " + code + " into the block at " + pos);
                return;
            }
            be.Inventory[slot].Itemstack = new ItemStack(collectible, quantity);
            be.Inventory[slot].MarkDirty();
        }

        private TextCommandResult Report()
        {
            if (rigs.Count == 0) return TextCommandResult.Error("Nothing built yet");

            var sb = new StringBuilder();
            int passed = 0;
            foreach (Rig rig in rigs)
            {
                var be = sapi.World.BlockAccessor.GetBlockEntity(rig.Mill) as BlockEntitySawmill;
                if (be == null)
                {
                    sb.AppendLine("FAIL " + rig.Name + ": no sawmill block entity");
                    continue;
                }
                int inChest = Count(sapi.World.BlockAccessor.GetBlockEntity(rig.Chest) as BlockEntityContainer, rig.Expected);
                int inOutput = be.OutputSlot.Itemstack?.Collectible.Code.Path == rig.Expected ? be.OutputSlot.StackSize : 0;
                int inInput = be.InputSlot.StackSize;
                bool ok = inChest == rig.ExpectedInChest && inOutput == rig.ExpectedInOutput && inInput == rig.ExpectedInInput;
                if (ok) passed++;
                sb.AppendLine($"{(ok ? "PASS" : "FAIL")} {rig.Name}: chest {inChest}/{rig.ExpectedInChest}, output {inOutput}/{rig.ExpectedInOutput}, "
                    + $"logs left {inInput}/{rig.ExpectedInInput}, speed {be.Speed:0.00}, progress {be.Progress:0.00}");
            }
            sb.AppendLine($"{passed}/{rigs.Count} rigs passed");
            sb.Append(CheckRecipes());
            return TextCommandResult.Success(sb.ToString());
        }

        /// <summary>Every hand saw recipe that takes a log must give 6 planks, and the mill itself must be craftable.</summary>
        private string CheckRecipes()
        {
            var handSawn = sapi.World.GridRecipes
                .Where(r => r.Output?.ResolvedItemStack?.Collectible.Code.Path.StartsWith("plank-") == true
                    && r.ResolvedIngredients?.Any(i => i?.Code?.Path.StartsWith("log") == true) == true)
                .Select(r => r.Output.ResolvedItemStack.StackSize).ToList();
            int mill = sapi.World.GridRecipes.Count(r => r.Output?.ResolvedItemStack?.Collectible is BlockSawmill);
            return (handSawn.Count > 0 && handSawn.All(q => q == 6) ? "PASS" : "FAIL") + " hand saw: " + handSawn.Count
                + " log recipes giving " + string.Join("/", handSawn.Distinct()) + " planks\n"
                + (mill > 0 ? "PASS" : "FAIL") + " sawmill recipe: " + mill + " loaded";
        }

        private static int Count(BlockEntityContainer container, string path)
        {
            return container?.Inventory.Where(s => s.Itemstack?.Collectible.Code.Path == path).Sum(s => s.StackSize) ?? 0;
        }

        private void Clear()
        {
            foreach (Rig rig in rigs)
            {
                sapi.World.BlockAccessor.WalkBlocks(rig.Mill.AddCopy(-2, -2, -2), rig.Mill.AddCopy(2, 1, 2),
                    (block, x, y, z) => { if (block.Id != 0) sapi.World.BlockAccessor.SetBlock(0, new BlockPos(x, y, z, 0)); });
            }
            rigs.Clear();
        }
    }
}

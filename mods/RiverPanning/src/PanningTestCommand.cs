using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RiverPanning
{
    /// <summary>/panningtest: checks that run from the server console, so no player is needed.</summary>
    public class PanningTestCommand
    {
        private const int Rolls = 4000;

        private readonly ICoreServerAPI sapi;
        private readonly RiverPanningModSystem mod;
        private readonly StringBuilder report = new StringBuilder();
        private int passed, failed;
        private BlockPos loadedBar;

        public PanningTestCommand(ICoreServerAPI sapi, RiverPanningModSystem mod)
        {
            this.sapi = sapi;
            this.mod = mod;
        }

        public void Register()
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("panningtest")
                .WithDescription("River Life: Panning checks")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("run").HandleWith(_ => Run()).EndSubCommand()
                .BeginSubCommand("bars").WithDescription("Gravel bars made since the server started").HandleWith(_ => Bars()).EndSubCommand()
                .BeginSubCommand("load").WithDescription("Loads the land round the last gravel bar and makes it the default place for map and upstream").HandleWith(_ => LoadBar()).EndSubCommand()
                .BeginSubCommand("map").WithDescription("Text map of water flow (arrows), bar gravel (B) and height above the water, in the log. Default: the bar picked with load")
                    .WithArgs(parsers.OptionalInt("x"), parsers.OptionalInt("z")).HandleWith(Map).EndSubCommand()
                .BeginSubCommand("upstream").WithDescription("Ores upstream of a place (default: where you stand, or the bar picked with load)")
                    .WithArgs(parsers.OptionalInt("x"), parsers.OptionalInt("z")).HandleWith(Upstream).EndSubCommand();
        }

        private void Check(string name, bool ok, string detail)
        {
            if (ok) passed++; else failed++;
            report.AppendLine((ok ? "PASS " : "FAIL ") + name + ": " + detail);
        }

        private TextCommandResult Finish()
        {
            report.Append(passed + " passed, " + failed + " failed");
            foreach (string line in report.ToString().Split('\n')) sapi.Logger.Notification("[panningtest] " + line.TrimEnd());
            return TextCommandResult.Success(report.ToString());
        }

        private Block Get(string code) => sapi.World.GetBlock(new AssetLocation(code));

        private TextCommandResult Run()
        {
            report.Clear();
            passed = failed = 0;

            var bars = sapi.World.Blocks.Where(b => b.Code?.Domain == RiverPanningModSystem.Domain && b.Code.Path.StartsWith("bargravel-")).ToList();
            Check("bar gravel blocks", bars.Count > 0 && bars.All(b => b.Attributes.IsTrue("pannable")), bars.Count + " registered");
            var broken = bars.Where(b => sapi.World.GetBlock(AssetLocation.Create(b.Attributes["pannedBlock"].AsString("missing"), b.Code.Domain)) == null).ToList();
            Check("bar gravel wears down", broken.Count == 0, broken.Count + " with a missing next step");
            Check("recipe", sapi.World.GridRecipes.Any(r => r.Output?.ResolvedItemStack?.Block is BlockSluiceBox), "sluice box can be crafted");

            CheckDrops();
            CheckBus();
            CheckSluice();
            return Finish();
        }

        private void CheckDrops()
        {
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int plain = Count("gravel-granite", spawn), bar = Count("riverpanning:bargravel-granite-8", spawn);
            Check("a pan gives something", plain > Rolls * 0.2 && plain < Rolls, plain + " items from " + Rolls + " pans of gravel");
            Check("bar gravel is richer", bar > plain * 1.2, bar + " items from " + Rolls + " pans of bar gravel");
        }

        private int Count(string material, BlockPos pos)
        {
            int items = 0;
            for (int i = 0; i < Rolls; i++) items += PanLoot.Roll(sapi, material, pos, mod.Upstream).Count();
            return items;
        }

        /// <summary>A pretend deposit mod: what it answers must be what comes out.</summary>
        private void CheckBus()
        {
            bool answer = true;
            sapi.Event.RegisterEventBusListener((string name, ref EnumHandling handling, IAttribute data) =>
            {
                if (!answer) return;
                var ores = new TreeAttribute();
                ores.SetFloat("cassiterite", 1);
                ores.SetFloat("nosuchore", 1);
                ((ITreeAttribute)data)["ores"] = ores;
            }, 0.1, UpstreamOres.EventName);

            mod.Upstream.ClearCache();
            BlockPos spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var reading = mod.Upstream.At(spawn);
            int nuggets = 0, other = 0;
            for (int i = 0; i < Rolls; i++)
            {
                ItemStack stack = PanLoot.RollUpstream(sapi, false, spawn, mod.Upstream);
                if (stack == null) continue;
                if (stack.Collectible.Code.Path == "nugget-cassiterite") nuggets++; else other++;
            }
            float expected = Rolls * RiverPanningModSystem.Config.UpstreamNuggetChance;
            Check("deposits from another mod", reading.FromDeposits && other == 0 && nuggets > expected * 0.8 && nuggets < expected * 1.2,
                nuggets + " tin nuggets, about " + expected + " expected, " + other + " others");
            answer = false;
            mod.Upstream.ClearCache();
        }

        private void CheckSluice()
        {
            BlockPos at = sapi.World.DefaultSpawnPosition.AsBlockPos;
            at.Y = sapi.World.BlockAccessor.GetRainMapHeightAt(at) + 30;

            BlockEntitySluiceBox still = Build(at, "water-still-7");
            BlockEntitySluiceBox calm = Build(at.AddCopy(6, 0, 0), "water-e-6");
            BlockEntitySluiceBox rapids = Build(at.AddCopy(12, 0, 0), "rapidwater-e-7");
            Check("still water", still.WaterSpeed() == 0, "speed " + still.WaterSpeed());
            Check("flowing water", calm.WaterSpeed() == 1, "speed " + calm.WaterSpeed());
            Check("rapid water", rapids.WaterSpeed() == 2, "speed " + rapids.WaterSpeed());

            // Two hours pass while nobody is near: 0 blocks still, 5 blocks calm, 10 blocks in rapids.
            foreach (var (be, expected) in new[] { (still, 0), (calm, 5), (rapids, 10) })
            {
                be.InputSlot.Itemstack = new ItemStack(Get("gravel-granite"), 32);
                Rewind(be, 2.01);
                be.Work();
                int used = 32 - be.InputSlot.StackSize;
                int found = be.OutputsInUse.Sum(slot => slot.StackSize);
                bool filled = be.OutputsInUse.Count() == be.Inventory.Count - 1;
                Check("sluice in two hours at speed " + be.WaterSpeed(), (used == expected || (filled && used < expected && used > 0)) && (expected == 0 || found > 0),
                    used + " blocks washed (" + expected + " expected), " + found + " items" + (filled ? ", output full" : ""));
            }

            var held = new DummySlot(new ItemStack(Get("rock-granite")));
            Check("sluice takes only gravel and sand", !calm.InputSlot.CanHold(held)
                && calm.InputSlot.CanHold(new DummySlot(new ItemStack(Get("sand-granite"))))
                && calm.InputSlot.CanHold(new DummySlot(new ItemStack(Get("riverpanning:bargravel-granite-8")))), "rock refused");
            Check("chutes can empty it", calm.Inventory.GetAutoPullFromSlot(BlockFacing.DOWN)?.Empty == false, "output offered");

            foreach (var be in new[] { still, calm, rapids })
            {
                BlockPos pos = be.Pos.Copy();
                be.Inventory.Clear();
                sapi.World.BlockAccessor.SetBlock(0, pos);
                sapi.World.BlockAccessor.SetBlock(0, pos, BlockLayersAccess.Fluid);
                sapi.World.BlockAccessor.SetBlock(0, pos.DownCopy());
            }
        }

        private BlockEntitySluiceBox Build(BlockPos pos, string water)
        {
            sapi.World.BlockAccessor.SetBlock(Get("rock-granite").Id, pos.DownCopy());
            sapi.World.BlockAccessor.SetBlock(Get("riverpanning:sluicebox-north").Id, pos);
            sapi.World.BlockAccessor.SetBlock(Get(water).Id, pos, BlockLayersAccess.Fluid);
            return sapi.World.BlockAccessor.GetBlockEntity<BlockEntitySluiceBox>(pos);
        }

        private void Rewind(BlockEntitySluiceBox be, double hours)
        {
            var tree = new TreeAttribute();
            be.ToTreeAttributes(tree);
            tree.SetDouble("lastHours", sapi.World.Calendar.TotalHours - hours);
            be.FromTreeAttributes(tree, sapi.World);
        }

        private TextCommandResult Bars()
        {
            var bars = sapi.ModLoader.GetModSystem<GravelBars>();
            string text = bars.BlocksPlaced + " blocks of bar gravel in " + bars.ChunksWithBars + " chunks, last bank block at " + (bars.LastBar?.ToString() ?? "none");
            sapi.Logger.Notification("[panningtest] " + text);
            return TextCommandResult.Success(text);
        }

        private TextCommandResult LoadBar()
        {
            loadedBar = sapi.ModLoader.GetModSystem<GravelBars>().LastBar;
            if (loadedBar == null) return TextCommandResult.Error("No gravel bar made yet");
            const int chunks = 8;
            int cx = loadedBar.X / GlobalConstants.ChunkSize, cz = loadedBar.Z / GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority(cx - chunks, cz - chunks, cx + chunks, cz + chunks, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => sapi.Logger.Notification("[panningtest] land round " + loadedBar + " loaded")
            });
            return TextCommandResult.Success("Loading the land round " + loadedBar);
        }

        private TextCommandResult Upstream(TextCommandCallingArgs args)
        {
            BlockPos pos = args.Caller.Entity?.Pos.AsBlockPos ?? loadedBar ?? sapi.World.DefaultSpawnPosition.AsBlockPos;
            if (!args.Parsers[1].IsMissing)
            {
                pos = new BlockPos((int)args[0], 0, (int)args[1], 0);
                pos.Y = sapi.World.BlockAccessor.GetRainMapHeightAt(pos);
            }
            mod.Upstream.ClearCache();
            var reading = mod.Upstream.At(pos);
            string ores = string.Join(", ", reading.Ores.OrderByDescending(o => o.Value).Select(o => o.Key + " " + o.Value.ToString("0.00", GlobalConstants.DefaultCultureInfo)));
            string text = "From " + pos + ": " + reading.Points.Count + " points upstream to " + reading.Points.Last()
                + (reading.FromDeposits ? " (real deposits)" : " (ore maps)") + ": " + (ores == "" ? "nothing" : ores);
            sapi.Logger.Notification("[panningtest] " + text);
            return TextCommandResult.Success(text);
        }

        private TextCommandResult Map(TextCommandCallingArgs args)
        {
            const int radius = 24;
            const string arrows = "\\^/<o>/v\\";     // by row (north first), then west to east
            IBlockAccessor ba = sapi.World.BlockAccessor;
            var pos = new BlockPos(0);
            int cx, cz;
            if (args.Parsers[1].IsMissing)
            {
                BlockPos bar = loadedBar;
                if (bar == null) return TextCommandResult.Error("Use load first, or give a place");
                cx = bar.X;
                cz = bar.Z;
            }
            else
            {
                cx = (int)args[0];
                cz = (int)args[1];
            }
            pos.Set(cx, 0, cz);
            int level = ba.GetRainMapHeightAt(pos);
            for (int z = cz - radius; z <= cz + radius; z++)
            {
                var line = new StringBuilder();
                for (int x = cx - radius; x <= cx + radius; x++)
                {
                    pos.Set(x, 0, z);
                    pos.Y = ba.GetRainMapHeightAt(pos);
                    Vec2i step = Current.Step(Current.PushAt(ba, pos));
                    if (step.X != 0 || step.Y != 0) line.Append(arrows[(step.Y + 1) * 3 + step.X + 1]);
                    else if (ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) line.Append('~');
                    else if (ba.GetBlock(pos).Code.Path.StartsWith("bargravel")) line.Append('B');
                    else line.Append(pos.Y <= level ? '.' : pos.Y - level > 9 ? '#' : (char)('0' + pos.Y - level));
                }
                sapi.Logger.Notification("[panningtest] " + line);
            }
            return TextCommandResult.Success("Written to the server log");
        }
    }
}

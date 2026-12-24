using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RiverCurrents
{
    /// <summary>
    /// <c>/rivertest [auto|slow|calm|rapids] [length] [width]</c>: builds a straight, walled test river in front of the player,
    /// flowing the way the player is looking, with a river spring at its head, then pokes every water block so vanilla's
    /// spreading code runs on all of them. The centre is 2 deep; the outermost column on each side is a 1-deep shallow.
    /// Speed tiers then follow the channel (width, depth), so "auto" and an explicit tier only set the starting blocks.
    ///
    /// Subcommands act on the last river built: <c>dam|undam|gates|gate|canal|report</c> (see <see cref="Register"/>).
    /// </summary>
    public static class TestRiverCommand
    {
        class TestRiver
        {
            public BlockPos Start;
            public Vec3i Dir, Side;
            public int Length, Width, SurfaceY;
            public int Half => Width / 2;
            public BlockPos At(int i, int j, int y) => new BlockPos(Start.X + Dir.X * i + Side.X * j, y, Start.Z + Dir.Z * i + Side.Z * j, Start.dimension);
            // Optional side canal.
            public BlockPos CanalStart;
            public int CanalLength, CanalWidth, CanalStepAt = -1;
        }

        static TestRiver last;
        static BlockPos origin;
        static Vec3i originDir = new Vec3i(1, 0, 0);
        static int consoleBuilds;
        /// <summary>The chunks round the console origin have loaded. Before 0.8.0 a build that came too soon wrote into
        /// unloaded chunks, which does nothing, so scripted dam and canal checks reported an empty river (0.6.1 to 0.7.4).</summary>
        static bool originReady = true;

        static TextCommandResult Origin(ICoreServerAPI sapi, int x, int y, int z, string dir)
        {
            Cardinal c = Cardinal.FromInitial(dir);
            originDir = c.Normali.Clone();
            origin = new BlockPos(x, y, z, 0);
            consoleBuilds = 0;
            int cx = x / 32, cz = z / 32;
            // Rivers go up to 256 along dir and 16 per build across: keep a generous area loaded.
            originReady = false;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 10, cz - 10, cx + 10, cz + 10, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => { originReady = true; sapi.Logger.Notification("[rivercurrents] /rivertest origin: chunks loaded, ready to build."); }
            });
            return TextCommandResult.Success(string.Format("Test rivers will be built at {0} {1} {2} flowing {3}; loading chunks round it (wait ~20 s).", x, y, z, dir));
        }

        static TextCommandResult Why(ICoreServerAPI sapi, int row, int col, int dy)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            IBlockAccessor ba = sapi.World.BlockAccessor;
            BlockPos pos = last.At(row, col, last.SurfaceY + dy);
            Block f = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            Block below = ba.GetBlock(pos.DownCopy(), BlockLayersAccess.Fluid);
            Block ours = Reservoir.PoolStill;
            string flow = RiverFlow.IsRiver(f) ? RiverFlow.FlowOf(f) : "-";
            return TextCommandResult.Success(string.Format(
                "row {0} col {1} dy {2} at {3}: {4} (below {5}). canStand={6} holds={7} [{8}] rim [{9}] fed={10}",
                row, col, dy, pos, Describe(f), Describe(below),
                ours != null && Reservoir.CanStand(ba, pos, ours), ours != null && Reservoir.Holds(ba, pos, ours, false),
                ours != null ? Reservoir.Explain(ba, pos, ours, false) : "", ours != null ? Reservoir.Explain(ba, pos, ours, true) : "",
                RiverFlow.IsRiver(f) && RiverFlow.IsHorizontal(flow) ? RiverRules.IsFed(ba, pos, f, flow).ToString() : "-"));
        }

        public static void Register(ICoreServerAPI sapi)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("rivertest")
                .WithDescription("Test river tools: build, dam, undam, gate, gates, canal, report")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("origin")
                    .WithDescription("For console/headless tests: build test rivers at x y z (y = the block the player would stand on + 1), flowing dir, and keep the chunks there loaded")
                    .WithArgs(parsers.Int("x"), parsers.Int("y"), parsers.Int("z"), parsers.OptionalWordRange("dir", "e", "w", "n", "s"))
                    .HandleWith(args => Origin(sapi, (int)args[0], (int)args[1], (int)args[2], args[3] as string ?? "e"))
                .EndSubCommand()
                .BeginSubCommand("originspawn")
                    .WithDescription("Like origin, but 40 blocks east of the world spawn at height y (default 230): the test rivers float in the air, clear of terrain (180 met hills on World Layout worlds)")
                    .WithArgs(parsers.OptionalInt("y", 230))
                    .HandleWith(args =>
                    {
                        BlockPos sp = sapi.World.DefaultSpawnPosition.AsBlockPos;
                        return Origin(sapi, sp.X + 40, (int)args[0], sp.Z, "e");
                    })
                .EndSubCommand()
                .BeginSubCommand("trace")
                    .WithDescription("Log why river and reservoir water is lowered or removed ([rctrace] lines in server-main.log, up to 20000)")
                    .WithArgs(parsers.WordRange("state", "on", "off"))
                    .HandleWith(args =>
                    {
                        RiverRules.Config.TraceWater = (string)args[0] == "on";
                        Trace.Logger = sapi.Logger;
                        Trace.Reset();
                        return TextCommandResult.Success("Water trace " + (string)args[0]);
                    })
                .EndSubCommand()
                .BeginSubCommand("why")
                    .WithDescription("Explain a cell of the last test river: row i, column j (0 = centre), dy above the water surface")
                    .WithArgs(parsers.Int("row"), parsers.Int("col"), parsers.Int("dy"))
                    .HandleWith(args => Why(sapi, (int)args[0], (int)args[1], (int)args[2]))
                .EndSubCommand()
                .BeginSubCommand("build")
                    .WithDescription("Build a test river in front of you, flowing the way you look")
                    .WithArgs(parsers.OptionalWordRange("speed", "auto", "slow", "calm", "rapids"), parsers.OptionalInt("length", 48), parsers.OptionalInt("width", 5), parsers.OptionalWordRange("water", "fresh", "salt"), parsers.OptionalInt("banks", 0))
                    .HandleWith(args => Build(sapi, args))
                .EndSubCommand()
                .BeginSubCommand("dam")
                    .WithDescription("Wall off the last test river across its full width and depth at row i (height = blocks above the water; above 0 backs up a reservoir)")
                    .WithArgs(parsers.Int("row"), parsers.OptionalInt("height", 0))
                    .HandleWith(args => Row(sapi, (int)args[0], "dam", (int)args[1]))
                .EndSubCommand()
                .BeginSubCommand("undam")
                    .WithDescription("Remove the wall at row i again")
                    .WithArgs(parsers.Int("row"))
                    .HandleWith(args => Row(sapi, (int)args[0], "undam"))
                .EndSubCommand()
                .BeginSubCommand("ford")
                    .WithDescription("Make a ford at rows i to i+2 of the last test river: raised bed, half-height water")
                    .WithArgs(parsers.Int("row"))
                    .HandleWith(args => Ford3(sapi, (int)args[0]))
                .EndSubCommand()
                .BeginSubCommand("gate")
                    .WithDescription("Put open sluice gates across the full width and depth at row i")
                    .WithArgs(parsers.Int("row"))
                    .HandleWith(args => Row(sapi, (int)args[0], "gate"))
                .EndSubCommand()
                .BeginSubCommand("gates")
                    .WithDescription("Open or close every sluice gate in the last test river")
                    .WithArgs(parsers.WordRange("state", "open", "closed"))
                    .HandleWith(args => Gates(sapi, (string)args[0]))
                .EndSubCommand()
                .BeginSubCommand("canal")
                    .WithDescription("Dig a side canal off the last test river at row i (length, width, step = row of a one-block drop or -1)")
                    .WithArgs(parsers.Int("row"), parsers.OptionalInt("length", 16), parsers.OptionalInt("width", 1), parsers.OptionalInt("step", -1))
                    .HandleWith(args => Canal(sapi, (int)args[0], (int)args[1], (int)args[2], (int)args[3]))
                .EndSubCommand()
                .BeginSubCommand("report")
                    .WithDescription("Count the water in the last test river (and canal) by block and level, row by row")
                    .HandleWith(args => Report(sapi))
                .EndSubCommand();
        }

        static TextCommandResult Build(ICoreServerAPI sapi, TextCommandCallingArgs args)
        {
            string speed = args[0] as string ?? "auto";
            int length = GameMath.Clamp((int)args[1], 4, 256);
            int width = GameMath.Clamp((int)args[2], 1, 31);
            bool salt = (args[3] as string) == "salt";
            int banks = GameMath.Clamp((int)args[4], 0, 8);

            IServerPlayer player = args.Caller.Player as IServerPlayer;
            Vec3i dir;
            BlockPos feet;
            if (player?.Entity != null)
            {
                Vec3f view = player.Entity.Pos.GetViewVector();
                dir = Math.Abs(view.X) > Math.Abs(view.Z)
                    ? new Vec3i(Math.Sign(view.X), 0, 0)
                    : new Vec3i(0, 0, Math.Sign(view.Z) == 0 ? 1 : Math.Sign(view.Z));
                feet = player.Entity.Pos.AsBlockPos;
            }
            else
            {
                if (origin == null) return TextCommandResult.Error("No player: set a place first with /rivertest origin x y z [dir]");
                if (!originReady) return TextCommandResult.Error("The chunks round the test origin are still loading; try again in a few seconds.");
                dir = originDir;
                // Each console build goes 64 blocks further (clear of the last one's side canal) along the side, so a script can build several in a row.
                feet = origin.AddCopy(-dir.Z * consoleBuilds * 64, 0, dir.X * consoleBuilds * 64).AddCopy(-dir.X * 3, 0, -dir.Z * 3);
                consoleBuilds++;
            }
            Vec3i side = new Vec3i(-dir.Z, 0, dir.X);
            string flow = Cardinal.FromNormali(dir).Initial;

            IWorldAccessor world = sapi.World;
            RiverTier centreTier = speed == "auto" ? RiverTiers.FromWidth(width) : (RiverTiers.TryParse(speed, out RiverTier parsed) ? parsed : RiverTier.Calm);
            RiverTier shallowTier = RiverTiers.Slower(centreTier);
            Block centreWater = RiverTiers.SourceBlock(world, centreTier, flow, salt);
            Block shallowWater = RiverTiers.SourceBlock(world, shallowTier, flow, salt);
            Block rock = world.GetBlock(new AssetLocation("game", "rock-granite"));
            Block spring = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riverspring"));
            Block sink = world.GetBlock(new AssetLocation(RiverTiers.Domain, "riversink"));
            if (centreWater == null || shallowWater == null || rock == null || spring == null) return TextCommandResult.Error("River, spring or rock block not found");

            IBlockAccessor ba = world.BlockAccessor;
            var river = new TestRiver
            {
                Start = feet.AddCopy(dir.X * 3, 0, dir.Z * 3),
                Dir = dir, Side = side, Length = length, Width = width, SurfaceY = feet.Y - 1
            };
            int surfaceY = river.SurfaceY;
            int half = river.Half;
            bool hasShallows = width >= 3;
            var waterPositions = new List<BlockPos>();

            for (int i = -1; i <= length; i++)
            {
                for (int j = -half - 1; j <= half + 1; j++)
                {
                    bool sideWall = j < -half || j > half;
                    bool wall = i < 0 || i == length || sideWall;
                    bool shallow = hasShallows && (j == -half || j == half);
                    int floorY = shallow ? surfaceY - 1 : surfaceY - 2;
                    Block water = shallow ? shallowWater : centreWater;

                    for (int y = surfaceY - 3; y <= surfaceY + Math.Max(3, banks + 1); y++)
                    {
                        BlockPos pos = river.At(i, j, y);
                        ba.SetBlock(0, pos, BlockLayersAccess.Fluid);

                        if (y <= floorY || (wall && y <= surfaceY + banks))
                        {
                            // The head wall is river springs where the water starts, so the river is fed.
                            bool springCell = i == -1 && !sideWall && y > floorY && y <= surfaceY;
                            // The end wall is river sinks: the river runs out there instead of backing up.
                            bool sinkCell = i == length && !sideWall && y > floorY && y <= surfaceY && sink != null;
                            ba.SetBlock(springCell ? spring.BlockId : sinkCell ? sink.BlockId : rock.BlockId, pos);
                        }
                        else if (y <= surfaceY)
                        {
                            ba.SetBlock(0, pos);
                            ba.SetBlock(water.BlockId, pos, BlockLayersAccess.Fluid);
                            waterPositions.Add(pos);
                        }
                        else
                        {
                            ba.SetBlock(0, pos);
                        }
                    }
                }
            }
            last = river;
            if (ba.GetBlock(river.At(0, 0, surfaceY), BlockLayersAccess.Fluid).Id == 0)
                return TextCommandResult.Error("The river could not be written (its chunks are not loaded). Run /rivertest origin again and wait for 'ready to build'.");

            // Make vanilla's spreading code look at every river block, as a player editing nearby would.
            foreach (BlockPos wpos in waterPositions) ba.TriggerNeighbourBlockUpdate(wpos);

            return TextCommandResult.Success(string.Format(
                "Built a {0}-block river, {1} wide, flowing {2}, spring at the head, sink at the end: centre {3} (2 deep){4}. Tiers then follow the channel. Subcommands: dam, undam, gate, gates, canal, report.",
                length, width, flow.ToUpperInvariant(), centreTier.ToString().ToLowerInvariant(),
                hasShallows ? ", shallows " + shallowTier.ToString().ToLowerInvariant() + " (1 deep)" : ""));
        }

        static TextCommandResult Row(ICoreServerAPI sapi, int row, string what, int height = 0)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            if (row < 0 || row >= last.Length) return TextCommandResult.Error("Row must be 0 to " + (last.Length - 1));
            IWorldAccessor world = sapi.World;
            IBlockAccessor ba = world.BlockAccessor;
            Block rock = world.GetBlock(new AssetLocation("game", "rock-granite"));
            string axis = Math.Abs(last.Dir.X) > 0 ? "we" : "ns";
            Block gate = world.GetBlock(new AssetLocation(RiverTiers.Domain, "sluicegate-" + Orientation.Other(axis) + "-open"));

            int n = 0;
            for (int j = -last.Half; j <= last.Half; j++)
            {
                int top = last.SurfaceY + (what == "dam" ? GameMath.Clamp(height, 0, 8) : what == "undam" ? 8 : 0);
                for (int y = last.SurfaceY - 1; y <= top; y++)
                {
                    BlockPos pos = last.At(row, j, y);
                    if (what == "undam" && y > last.SurfaceY && ba.GetBlock(pos).Id != rock.Id) continue;
                    Block solidBelow = ba.GetBlock(pos.DownCopy());
                    bool isBed = y == last.SurfaceY - 1 && ba.GetBlock(pos).Id == rock.Id && ba.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0 && what != "undam";
                    if (isBed) continue;   // shallows' floor
                    switch (what)
                    {
                        case "dam":
                            ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                            ba.SetBlock(rock.BlockId, pos);
                            break;
                        case "undam":
                            bool shallowFloor = (j == -last.Half || j == last.Half) && last.Width >= 3 && y == last.SurfaceY - 1;
                            if (shallowFloor) continue;
                            ba.SetBlock(0, pos);
                            break;
                        case "gate":
                            ba.SetBlock(gate.BlockId, pos);
                            break;
                    }
                    ba.TriggerNeighbourBlockUpdate(pos);
                    n++;
                }
            }
            return TextCommandResult.Success(string.Format("{0} at row {1}: {2} blocks.", what, row, n));
        }

        static TextCommandResult Ford3(ICoreServerAPI sapi, int row)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            if (row < 0 || row + 2 >= last.Length) return TextCommandResult.Error("Row must be 0 to " + (last.Length - 3));
            IWorldAccessor world = sapi.World;
            IBlockAccessor ba = world.BlockAccessor;
            Block rock = world.GetBlock(new AssetLocation("game", "rock-granite"));
            Block ford = RiverCurrents.Ford.Block(world, Cardinal.FromNormali(last.Dir).Initial);
            if (ford == null) return TextCommandResult.Error("Ford block not found");
            int n = 0;
            for (int i = row; i <= row + 2; i++)
                for (int j = -last.Half; j <= last.Half; j++)
                {
                    BlockPos bed = last.At(i, j, last.SurfaceY - 1);
                    ba.SetBlock(0, bed, BlockLayersAccess.Fluid);
                    ba.SetBlock(rock.BlockId, bed);
                    BlockPos top = last.At(i, j, last.SurfaceY);
                    ba.SetBlock(ford.BlockId, top, BlockLayersAccess.Fluid);
                    ba.TriggerNeighbourBlockUpdate(bed);
                    ba.TriggerNeighbourBlockUpdate(top);
                    n++;
                }
            return TextCommandResult.Success(string.Format("Ford at rows {0}-{1}: {2} cells of half-height water on a raised bed.", row, row + 2, n));
        }

        static TextCommandResult Gates(ICoreServerAPI sapi, string state)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            IBlockAccessor ba = sapi.World.BlockAccessor;
            int n = 0;
            for (int i = 0; i < last.Length; i++)
                for (int j = -last.Half; j <= last.Half; j++)
                    for (int y = last.SurfaceY - 1; y <= last.SurfaceY; y++)
                    {
                        BlockPos pos = last.At(i, j, y);
                        if (!(ba.GetBlock(pos) is BlockSluiceGate g) || g.Variant["state"] == state) continue;
                        Block target = sapi.World.GetBlock(g.CodeWithVariant("state", state));
                        ba.ExchangeBlock(target.BlockId, pos);
                        if (state == "closed") ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                        ba.MarkBlockDirty(pos);
                        ba.TriggerNeighbourBlockUpdate(pos);
                        n++;
                    }
            return TextCommandResult.Success(string.Format("Set {0} gates {1}.", n, state));
        }

        static TextCommandResult Canal(ICoreServerAPI sapi, int row, int length, int width, int step)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            length = GameMath.Clamp(length, 2, 64);
            width = GameMath.Clamp(width, 1, 7);
            IBlockAccessor ba = sapi.World.BlockAccessor;
            Block rock = sapi.World.GetBlock(new AssetLocation("game", "rock-granite"));
            int y = last.SurfaceY;
            // The canal leaves the river's +side bank at rows row..row+width-1 and runs along +Side, 1 deep (floor at y-1).
            // After the step row the canal floor and surface drop by one block.
            int bankJ = last.Half + 1;
            var opened = new List<BlockPos>();
            for (int k = 0; k <= length; k++)
            {
                bool lowered = step >= 0 && k >= step;
                int surf = lowered ? y - 1 : y;
                for (int w = -1; w <= width; w++)
                {
                    bool wall = w < 0 || w == width || k == length;
                    for (int yy = y - 3; yy <= y + 2; yy++)
                    {
                        BlockPos pos = last.At(row + w, bankJ + k, yy);
                        ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                        if (yy < surf || (wall && yy <= y)) ba.SetBlock(rock.BlockId, pos);
                        else
                        {
                            ba.SetBlock(0, pos);
                            if (k == 0 && yy == y) opened.Add(pos);
                        }
                    }
                }
            }
            last.CanalStart = last.At(row, bankJ, y);
            last.CanalLength = length;
            last.CanalWidth = width;
            last.CanalStepAt = step;
            foreach (var p in opened) ba.TriggerNeighbourBlockUpdate(p);
            return TextCommandResult.Success(string.Format("Dug a {0}-wide, {1}-long canal off row {2}{3}. Water should run into it as a flowing canal.",
                width, length, row, step >= 0 ? ", dropping one block at " + step : ""));
        }

        static string Describe(Block b)
        {
            if (b.Id == 0) return "air";
            string path = b.Code.Path;
            return b.Code.Domain == RiverTiers.Domain ? path : b.Code.ToShortString();
        }

        static TextCommandResult Report(ICoreServerAPI sapi)
        {
            if (last == null) return TextCommandResult.Error("Build a river with /rivertest first");
            IBlockAccessor ba = sapi.World.BlockAccessor;
            var lines = new List<string>();
            var totals = new Dictionary<string, int>();
            void Count(Block b)
            {
                string key = Describe(b);
                totals[key] = totals.TryGetValue(key, out int c) ? c + 1 : 1;
            }

            for (int i = 0; i < last.Length; i++)
            {
                var row = new List<string>();
                for (int j = -last.Half; j <= last.Half; j++)
                {
                    Block top = ba.GetBlock(last.At(i, j, last.SurfaceY), BlockLayersAccess.Fluid);
                    Count(top);
                    Count(ba.GetBlock(last.At(i, j, last.SurfaceY - 1), BlockLayersAccess.Fluid));
                    // Reservoir layers above the river surface: depth of standing reservoir water.
                    int depth = 0, other = 0;
                    for (int y = last.SurfaceY + 1; y <= last.SurfaceY + 9; y++)
                    {
                        Block above = ba.GetBlock(last.At(i, j, y), BlockLayersAccess.Fluid);
                        if (above.Id == 0) break;
                        Count(above);
                        if (Reservoir.IsPoolSource(above)) depth++; else other++;
                    }
                    // +n = reservoir layers above the river surface, ^n = other water above it (spills, stray river layers).
                    row.Add(Short(top) + (depth > 0 ? "+" + depth : "") + (other > 0 ? "^" + other : ""));
                }
                lines.Add(string.Format("row {0}: {1}", i, string.Join(" ", row)));
            }

            if (last.CanalStart != null)
            {
                var row = new List<string>();
                for (int k = 0; k < last.CanalLength; k++)
                {
                    int surf = last.CanalStepAt >= 0 && k >= last.CanalStepAt ? last.SurfaceY - 1 : last.SurfaceY;
                    Block b = ba.GetBlock(last.At(0, last.Half + 1 + k, surf).Add(last.CanalStart.X - last.At(0, last.Half + 1, surf).X, 0, last.CanalStart.Z - last.At(0, last.Half + 1, surf).Z), BlockLayersAccess.Fluid);
                    Count(b);
                    row.Add(Short(b));
                }
                lines.Add("canal (first column): " + string.Join(" ", row));
            }

            lines.Add("totals: " + string.Join(", ", totals.OrderByDescending(kv => kv.Value).Select(kv => kv.Key + " " + kv.Value)));
            string text = string.Join("\n", lines);
            sapi.Logger.Notification("[rivercurrents] /rivertest report\n" + text);
            return TextCommandResult.Success(text);
        }

        /// <summary>Compact cell code: tier letter (S slow, C calm, R rapids; lower case = salt; V vanilla, I ice), flow, level. "." = no water.</summary>
        static string Short(Block b)
        {
            if (b.Id == 0) return ".";
            if (b is BlockRiverIce) return "I";
            string path = b.Code.Path;
            string tier = path.StartsWith("riversaltslow") ? "s" : path.StartsWith("riversaltrapids") ? "r" : path.StartsWith("riversalt") ? "c"
                : path.StartsWith("riverpool") ? "P" : path.StartsWith("riverford") ? "F" : path.StartsWith("riverslow") ? "S" : path.StartsWith("riverwater") ? "C" : path.StartsWith("riverrapids") ? "R" : "V";
            string flow = b.Variant["flow"] ?? "?";
            if (flow == "still") flow = "o";
            return tier + flow + b.LiquidLevel;
        }
    }
}

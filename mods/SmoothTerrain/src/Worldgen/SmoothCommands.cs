using System;
using System.Collections.Generic;
using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SmoothTerrain.Worldgen
{
    /// <summary>/smooth area, undo and stats, for land that was made before the mod was added and for tests.</summary>
    public class SmoothCommands
    {
        private const int MaxRadius = 512;
        private readonly ICoreServerAPI api;
        private readonly SmoothWorldgen worldgen;
        private Queue<Action> work;
        private long listener;

        public SmoothCommands(ICoreServerAPI api, SmoothWorldgen worldgen)
        {
            this.api = api;
            this.worldgen = worldgen;
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("smooth")
                .WithDescription("Smooth the land around you, or undo that")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("area")
                    .WithDescription("Lay layers and cliff pieces on the loaded land within a number of blocks. Also touches land you have built on")
                    .WithArgs(parsers.Int("radius"), parsers.OptionalWorldPosition("middle"))
                    .HandleWith(args => Run(args, true))
                .EndSubCommand()
                .BeginSubCommand("undo")
                    .WithDescription("Take away all layers and cliff pieces within a number of blocks, also those placed by hand")
                    .WithArgs(parsers.Int("radius"), parsers.OptionalWorldPosition("middle"))
                    .HandleWith(args => Run(args, false))
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("Count the layers and cliff pieces within a number of blocks and look for faults")
                    .WithArgs(parsers.Int("radius"), parsers.OptionalWorldPosition("middle"))
                    .HandleWith(Stats)
                .EndSubCommand();
        }

        private IEnumerable<Vec2i> Columns(TextCommandCallingArgs args)
        {
            int radius = GameMath.Clamp((int)args[0], 1, MaxRadius);
            var middle = (args[1] as Vec3d)?.AsBlockPos ?? args.Caller.Pos?.AsBlockPos ?? api.World.DefaultSpawnPosition.AsBlockPos;
            for (int cz = (middle.Z - radius) >> 5; cz <= (middle.Z + radius) >> 5; cz++)
                for (int cx = (middle.X - radius) >> 5; cx <= (middle.X + radius) >> 5; cx++)
                    yield return new Vec2i(cx, cz);
        }

        private TextCommandResult Run(TextCommandCallingArgs args, bool smooth)
        {
            if (work != null) return TextCommandResult.Error("Still busy with the last area.");
            worldgen.EnsureBlocks();
            var smoother = new Smoother(worldgen.Blocks, worldgen.Config);
            var accessor = api.World.GetBlockAccessorBulkUpdate(true, false);
            int done = 0, skipped = 0;
            work = new Queue<Action>();
            foreach (var column in Columns(args))
                work.Enqueue(() =>
                {
                    var land = new ChunkWindow(api.World.BlockAccessor, column.X, column.Y, null);
                    if (!land.Complete)
                    {
                        skipped++;
                        return;
                    }
                    if (!smooth) UndoColumn(smoother, land, column, accessor);
                    else
                    {
                        if (!ChunkWindow.IsCut(land.Map))
                        {
                            // Land smoothed by 0.1.0 goes back first.
                            UndoColumn(smoother, land, column, accessor);
                            accessor.Commit();
                            ChunkWindow.MarkCut(land.Map);
                            land = new ChunkWindow(api.World.BlockAccessor, column.X, column.Y, null);
                        }
                        SmoothColumn(smoother, land, column, accessor);
                    }
                    accessor.Commit();
                    done++;
                });
            var caller = args.Caller.Player as IServerPlayer;
            listener = api.Event.RegisterGameTickListener(_ =>
            {
                // A few chunks each tick, so the server keeps running.
                try
                {
                    for (int i = 0; i < 4 && work.Count > 0; i++) work.Dequeue()();
                }
                catch (Exception e)
                {
                    worldgen.Mod.Logger.Error("Smoothing stopped: {0}", e);
                    work.Clear();
                }
                if (work.Count > 0) return;
                api.Event.UnregisterGameTickListener(listener);
                work = null;
                string text = (smooth ? "Smoothed " : "Undid ") + done + " chunks." + (skipped > 0 ? " Skipped " + skipped + " at the edge of the loaded land." : "");
                worldgen.Mod.Logger.Notification(text);
                caller?.SendMessage(GlobalConstantsGroup, text, EnumChatType.Notification);
            }, 20);
            return TextCommandResult.Success((smooth ? "Smoothing " : "Undoing ") + work.Count + " chunks.");
        }

        private static int GlobalConstantsGroup => Vintagestory.API.Config.GlobalConstants.GeneralChatGroup;

        private void SmoothColumn(Smoother smoother, ChunkWindow land, Vec2i column, IBlockAccessor accessor)
        {
            var restore = worldgen.Blocks.Restore;
            smoother.Smooth(land, (x, y, z) => restore[land.Solid(x, y + 1, z)] >= 0 || Structure(land, column, x, y, z), Placer(column, accessor));
        }

        private System.Func<int, int, int, bool> structures;
        private Vec2i structuresOf;

        private bool Structure(ChunkWindow land, Vec2i column, int x, int y, int z)
        {
            if (!ReferenceEquals(structuresOf, column))
            {
                structures = SmoothWorldgen.StructureTest(land.Map.MapRegion, column.X, column.Y);
                structuresOf = column;
            }
            return structures != null && structures(x, y, z);
        }

        private static Smoother.Place Placer(Vec2i column, IBlockAccessor accessor)
        {
            var pos = new BlockPos(0);
            return (x, y, z, id) =>
            {
                pos.Set(column.X * 32 + x, y, column.Y * 32 + z);
                accessor.SetBlock(id, pos);
            };
        }

        private void UndoColumn(Smoother smoother, ChunkWindow land, Vec2i column, IBlockAccessor accessor)
        {
            var blocks = worldgen.Blocks;
            var place = Placer(column, accessor);
            for (int z = 0; z < 32; z++)
                for (int x = 0; x < 32; x++)
                {
                    int ground = smoother.GroundHeight(land, x, z);
                    for (int y = 1; y < land.Height - 1; y++)
                    {
                        int id = land.Solid(x, y, z);
                        if (id == 0 || blocks.Restore[id] < 0) continue;
                        if (blocks.IsPiece[id])
                        {
                            place(x, y, z, y < ground ? blocks.Rock[id] : 0);
                            continue;
                        }
                        if (land.IsCutLayer(x, z, LayerTable.Height(id)))
                        {
                            place(x, y, z, blocks.Restore[id]);
                            continue;
                        }
                        int below = land.Solid(x, y - 1, z), original = blocks.Restore[id];
                        if (below == blocks.Under[original]) place(x, y - 1, z, original);
                        int above = land.Solid(x, y + 1, z);
                        bool rides = LayerTable.Rides(above);
                        place(x, y, z, rides ? above : 0);
                        if (rides) place(x, y + 1, z, 0);
                    }
                }
        }

        private TextCommandResult Stats(TextCommandCallingArgs args)
        {
            worldgen.EnsureBlocks();
            var blocks = worldgen.Blocks;
            var all = api.World.Blocks;
            var counts = new SortedDictionary<string, int>();
            var faults = new SortedDictionary<string, int>();
            var smoother = new Smoother(blocks, worldgen.Config);
            int columns = 0, layerColumns = 0, eighths = 0;
            void Count(SortedDictionary<string, int> to, string key) => to[key] = to.TryGetValue(key, out int n) ? n + 1 : 1;
            void Fault(string what, Vec2i c, int x, int y, int z)
            {
                Count(faults, what);
                if (faults[what] <= 3) worldgen.Mod.Logger.Notification("{0} at {1},{2},{3}", what, c.X * 32 + x, y, c.Y * 32 + z);
            }

            foreach (var column in Columns(args))
            {
                var land = new ChunkWindow(api.World.BlockAccessor, column.X, column.Y, null);
                if (!land.Complete) continue;
                for (int z = 0; z < 32; z++)
                    for (int x = 0; x < 32; x++)
                    {
                        columns++;
                        int ground = smoother.GroundHeight(land, x, z);
                        int cutTo = LayerTable.Height(land.Solid(x, ground, z)), added = LayerTable.Height(land.Solid(x, ground + 1, z));
                        if (cutTo > 0 || added > 0) layerColumns++;
                        eighths += cutTo > 0 ? cutTo - 8 : added;
                        if (added == 0 && land.Solid(x, ground + 1, z) != 0 && !LayerTable.Rides(land.Solid(x, ground + 1, z)))
                            Count(counts, "on ground: " + all[land.Solid(x, ground + 1, z)].FirstCodePart());
                        for (int y = 1; y < land.Height - 1; y++)
                        {
                            int id = land.Solid(x, y, z);
                            if (id == 0) continue;
                            if (blocks.IsPiece[id])
                            {
                                bool cut = y < ground;
                                Count(counts, (cut ? "cut piece " : "added piece ") + all[id].Variant["part"].Split('-')[0]);
                                var corners = ((RockPiece)all[id]).Corners;
                                bool held = false;
                                foreach (var face in BlockFacing.HORIZONTALS)
                                    held |= smoother.RockAt(land, x + face.Normali.X, y, z + face.Normali.Z) != null;
                                held |= cut;
                                if (!held || corners == 0) Fault("loose piece", column, x, y, z);
                                if (land.Fluid(x, y, z) != 0) Fault("piece in " + all[land.Fluid(x, y, z)].Code.Path, column, x, y, z);
                                continue;
                            }
                            int layer = LayerTable.Height(id);
                            if (layer == 0) continue;
                            Count(counts, "layer " + all[id].FirstCodePart());
                            Count(counts, "height " + layer);
                            if (!all[land.Solid(x, y - 1, z)].SideSolid[BlockFacing.indexUP]) Fault("floating layer", column, x, y, z);
                            if (land.Fluid(x, y, z) != 0) Fault("layer in " + all[land.Fluid(x, y, z)].Code.Path, column, x, y, z);
                            int above = land.Solid(x, y + 1, z);
                            if (above != 0 && !LayerTable.Rides(above) && !LayerRules.HeldElsewhere(all[above])) Fault("on a layer: " + all[above].Code, column, x, y, z);
                            else if (above != 0 && LayerTable.Rides(above)) Count(counts, "resting: " + all[above].FirstCodePart());
                        }
                    }
            }
            var cost = worldgen.Cost;
            var shape = api.ModLoader.GetModSystem<ShapeWorldgen>().Cost;
            string text = string.Format("{0} columns, {1:0.0}% with a layer, {6:+0.000;-0.000} blocks higher on average. {2}. Faults: {3}. {4:0.00} ms per chunk over {5} chunks, reshaping {7:0.00} ms over {8}.",
                columns, 100.0 * layerColumns / Math.Max(1, columns), Join(counts), faults.Count == 0 ? "none" : Join(faults), cost.ms, cost.columns, eighths / 8.0 / Math.Max(1, columns), shape.ms, shape.columns);
            worldgen.Mod.Logger.Notification("STATS " + text);
            return TextCommandResult.Success(text);
        }

        private static string Join(SortedDictionary<string, int> counts)
        {
            var parts = new List<string>();
            foreach (var pair in counts) parts.Add(pair.Key + " " + pair.Value);
            return string.Join(", ", parts);
        }
    }
}

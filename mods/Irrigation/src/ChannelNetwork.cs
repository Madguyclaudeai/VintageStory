using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Irrigation
{
    /// <summary>Something that lifts water into channels: a noria or a water screw.</summary>
    public interface IWaterLift
    {
        /// <summary>Is it pouring water into the channel at <paramref name="channel"/> right now?</summary>
        bool Fills(BlockPos channel);
    }

    /// <summary>
    /// Works out which channels hold water. It only runs when a channel, or something touching one, changes: it collects all
    /// channels joined to the change, finds where water enters, and follows it along level channels and down one-block steps
    /// (never up). Channels it doesn't reach go dry.
    /// </summary>
    public class ChannelNetwork : ModSystem
    {
        const int MaxCells = 6000;

        ICoreServerAPI sapi;
        IBlockAccessor ba;

        readonly HashSet<BlockPos> changed = new HashSet<BlockPos>();
        readonly HashSet<BlockPos> recheck = new HashSet<BlockPos>();
        readonly Queue<BlockPos> farmland = new Queue<BlockPos>();
        readonly HashSet<BlockPos> farmlandQueued = new HashSet<BlockPos>();

        static readonly Action<BlockEntitySoilNutrition, double> updateMoisture = FarmlandPatches.MoistureUpdater();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            ba = api.World.BlockAccessor;
            api.Event.RegisterGameTickListener(_ => ProcessChanges(), 200);
            api.Event.RegisterGameTickListener(_ => { changed.UnionWith(recheck); recheck.Clear(); }, 10000);
        }

        public void Changed(BlockPos pos) => changed.Add(pos.Copy());
        public void Recheck(BlockPos pos) => recheck.Add(pos.Copy());

        BlockChannel ChannelAt(BlockPos pos) => ba.GetBlock(pos, BlockLayersAccess.Solid) as BlockChannel;

        public void ProcessChanges()
        {
            if (changed.Count > 0)
            {
                var starts = new List<BlockPos>(changed);
                changed.Clear();
                var done = new HashSet<BlockPos>();
                foreach (BlockPos pos in starts)
                {
                    if (ChannelAt(pos) != null) { Solve(pos, done); continue; }
                    // A channel was removed here: look at everything that could have joined it.
                    foreach (BlockFacing f in BlockChannel.Sides)
                        for (int dy = -1; dy <= 1; dy++)
                        {
                            BlockPos n = new BlockPos(pos.X + f.Normali.X, pos.Y + dy, pos.Z + f.Normali.Z, pos.dimension);
                            if (ChannelAt(n) != null) Solve(n, done);
                        }
                }
            }

            // Farmland beside channels that just filled or dried shows it right away instead of hours later.
            for (int i = 0; i < 40 && farmland.Count > 0; i++)
            {
                BlockPos pos = farmland.Dequeue();
                farmlandQueued.Remove(pos);
                if (ba.GetBlockEntity(pos) is BlockEntityFarmland be)
                {
                    updateMoisture(be, sapi.World.Calendar.TotalDays);
                    be.MarkDirty(true);
                }
            }
        }

        class Cell
        {
            public BlockChannel Block;
            public int Mask;
            public int Distance = int.MaxValue;
            public bool Feed;
            public readonly List<BlockPos> Level = new List<BlockPos>(4), Down = new List<BlockPos>(2);
        }

        /// <summary>Water can drop through this cell into the channel under it.</summary>
        bool Open(BlockPos pos)
        {
            Block b = ba.GetBlock(pos, BlockLayersAccess.Solid);
            return b.Id == 0 || (b.Replaceable >= 6000 && !b.SideSolid.Any);
        }

        void Solve(BlockPos start, HashSet<BlockPos> done)
        {
            if (done.Contains(start)) return;
            var cells = new Dictionary<BlockPos, Cell>();
            var order = new Queue<BlockPos>();
            bool incomplete = false;

            void Visit(BlockPos p, BlockChannel c)
            {
                if (cells.ContainsKey(p)) return;
                if (cells.Count >= MaxCells) { incomplete = true; return; }
                cells[p] = new Cell { Block = c };
                order.Enqueue(p);
            }

            Visit(start.Copy(), ChannelAt(start));
            while (order.Count > 0)
            {
                BlockPos p = order.Dequeue();
                Cell cell = cells[p];
                done.Add(p);

                for (int i = 0; i < 4; i++)
                {
                    BlockFacing f = BlockChannel.Sides[i];
                    if (!cell.Block.Joins(f)) continue;
                    BlockPos n = p.AddCopy(f);
                    // Unloaded: it may well be bringing water, so don't dry anything on its account.
                    if (ba.GetChunkAtBlockPos(n) == null) { incomplete = true; continue; }

                    BlockChannel level = ChannelAt(n);
                    if (level != null)
                    {
                        if (level.Joins(f.Opposite)) { cell.Mask |= 1 << i; cell.Level.Add(n); Visit(n, level); }
                        continue;
                    }
                    if (IsWater(n)) { cell.Mask |= 1 << i; cell.Feed = true; continue; }
                    if (LiftAt(n)?.Fills(p) == true) { cell.Mask |= 1 << i; cell.Feed = true; continue; }

                    BlockPos below = n.DownCopy();
                    if (Open(n) && ChannelAt(below) is BlockChannel low && low.Joins(f.Opposite))
                    {
                        cell.Mask |= 1 << i;
                        cell.Down.Add(below);
                        Visit(below, low);
                    }
                    BlockPos above = n.UpCopy();
                    if (ChannelAt(above) is BlockChannel high && high.Joins(f.Opposite) && Open(p.UpCopy())) Visit(above, high);
                }

                // Falling water from above, or a noria beside the channel, one block lower.
                if (IsWater(p.UpCopy())) cell.Feed = true;
                foreach (BlockFacing f in BlockChannel.Sides)
                {
                    if (cell.Feed) break;
                    if (LiftAt(p.AddCopy(f).Down()) is BlockEntityNoria noria && noria.Fills(p)) cell.Feed = true;
                }
            }

            Spread(cells);

            var filled = new List<BlockPos>();
            foreach (var (pos, cell) in cells)
            {
                bool wet = cell.Distance <= IrrigationModSystem.Config.MaxChannelLength;
                if (!wet && incomplete && cell.Block.Wet) wet = true;
                Block want = cell.Block.InState(wet && cell.Block.Passes, cell.Mask);
                if (want.Id == cell.Block.Id) continue;
                bool waterChanged = ((BlockChannel)want).Wet != cell.Block.Wet;
                ba.ExchangeBlock(want.Id, pos);
                if (waterChanged && cell.Block.WatersFarmland) filled.Add(pos);
            }
            foreach (BlockPos pos in filled) QueueFarmland(pos);
        }

        /// <summary>Breadth-first from every place water enters, level both ways and down steps one way.</summary>
        static void Spread(Dictionary<BlockPos, Cell> cells)
        {
            var queue = new Queue<Cell>();
            foreach (Cell c in cells.Values) if (c.Feed) { c.Distance = 1; queue.Enqueue(c); }
            while (queue.Count > 0)
            {
                Cell c = queue.Dequeue();
                if (!c.Block.Passes) continue;
                foreach (List<BlockPos> list in new[] { c.Level, c.Down })
                    foreach (BlockPos n in list)
                    {
                        if (!cells.TryGetValue(n, out Cell next) || next.Distance <= c.Distance + 1) continue;
                        next.Distance = c.Distance + 1;
                        queue.Enqueue(next);
                    }
            }
        }

        bool IsWater(BlockPos pos)
        {
            // Fresh water only, vanilla or any mod's (River Currents uses the same liquid code).
            Block b = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            return b.Id != 0 && b.LiquidCode == "water" && b.LiquidLevel > 0;
        }

        IWaterLift LiftAt(BlockPos pos)
        {
            Block b = ba.GetBlock(pos, BlockLayersAccess.Solid);
            return b is BlockNoria || b is BlockWaterScrew ? ba.GetBlockEntity(pos) as IWaterLift : null;
        }

        void QueueFarmland(BlockPos ditch)
        {
            int r = IrrigationModSystem.Config.DitchMoisture.Length;
            for (int dx = -r; dx <= r; dx++)
                for (int dz = -r; dz <= r; dz++)
                {
                    BlockPos p = new BlockPos(ditch.X + dx, ditch.Y, ditch.Z + dz, ditch.dimension);
                    if (ba.GetBlock(p, BlockLayersAccess.Solid) is BlockFarmland && farmlandQueued.Add(p)) farmland.Enqueue(p);
                }
        }
    }
}

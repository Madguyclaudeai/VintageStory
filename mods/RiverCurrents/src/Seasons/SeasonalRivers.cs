using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace RiverCurrents
{
    /// <summary>
    /// Seasonal rivers. Every chunk column with river water is brought up to date with the season when it loads, and again
    /// every few hours of game time while it stays loaded, like river ice:
    /// - speed: one tier faster in spring and while snow melts upstream, one tier slower in late summer (TierFor applies it);
    /// - flood: in spring or snowmelt, water one block above the river and a thin sheet over its worldgen floodplain, which
    ///   washes away fragile things (crops, skeps, loose items) and puts out fires; when it drains it leaves silt on farmland;
    /// - low water: in late summer in drier climates, edge shallows and fords drop to a thin layer;
    /// - washes: worldgen dry channels. Snowmelt channels run while snow melts at their head; others flash flood, rarely,
    ///   in dry climates, with a rumble first, rapids for a couple of hours, then calmer water until they drain.
    /// Flood, low and wash water are placed without waking the water around them, so the river's own rules are not disturbed.
    /// </summary>
    public class SeasonalRivers : ModSystem
    {
        public static SeasonalRivers Instance;
        const string PhaseKey = "rivercurrents:seasonPhase";
        public SeasonModel Model;

        ICoreServerAPI sapi;
        readonly ConcurrentQueue<Vec2i> queue = new ConcurrentQueue<Vec2i>();
        readonly Dictionary<long, ChunkSeason> chunks = new Dictionary<long, ChunkSeason>(KeyComparer.Instance);
        /// <summary>Wash cells holding wash water now: these count as fed (no spring upstream).</summary>
        readonly ConcurrentDictionary<long, byte> wetCells = new ConcurrentDictionary<long, byte>(KeyComparer.Instance);
        /// <summary>Test aid: flash floods started by /riverseason flash, by system key.</summary>
        readonly Dictionary<long, double> forcedFlash = new Dictionary<long, double>(KeyComparer.Instance);
        readonly Dictionary<long, double> warned = new Dictionary<long, double>(KeyComparer.Instance);

        Block[] floodFull = new Block[9];
        Block floodSheet;
        AssetLocation[] fragile = new AssetLocation[0];

        // Counters for /riverseason stats.
        public long StatFlood, StatSheet, StatLow, StatTier, StatWashFill, StatWashDrain, StatWashedAway, StatSilt, StatRestored;

        class ChunkSeason
        {
            public int X, Z;
            public SeasonData Data = new SeasonData();
            public double LastCheck = -1000;
            public double LastFull = -1000;
        }

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After RiverIceSystem (0.1, loads the config) has started.
        public override double ExecuteOrder() => 0.2;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            Instance = this;
            api.Event.SaveGameLoaded += () =>
            {
                Model = new SeasonModel(api.World, RiverIce.Model ?? new IceModel(api.World));
                for (int i = 0; i < 8; i++) floodFull[i] = api.World.GetBlock(new AssetLocation(RiverTiers.Domain, "riverflood-" + SeasonData.Flows[i] + "-7"));
                floodFull[8] = api.World.GetBlock(new AssetLocation(RiverTiers.Domain, "riverflood-still-7"));
                floodSheet = api.World.GetBlock(new AssetLocation(RiverTiers.Domain, "riverflood-still-2"));
                var list = new List<AssetLocation>();
                foreach (string f in RiverRules.Config.FloodFragile ?? new string[0]) list.Add(new AssetLocation(f));
                fragile = list.ToArray();
            };
            api.Event.ChunkColumnLoaded += (coord, cols) => { if (RiverRules.Config.Seasons) Queue(coord.X, coord.Y); };
            api.Event.ChunkColumnUnloaded += coord =>
            {
                lock (chunks) chunks.Remove(Key(coord.X, coord.Z));
            };
            api.Event.RegisterGameTickListener(_ => ProcessQueue(), 500);
            api.Event.RegisterGameTickListener(_ => TickWashes(), 10000);
            api.Event.RegisterGameTickListener(_ => RequeueLoaded(), 60000);
            SeasonCommands.Register(api, this);
        }

        public override void Dispose()
        {
            if (Instance == this) Instance = null;
        }

        static long Key(int cx, int cz) => ((long)cx << 32) ^ (uint)cz;
        static long PosKey(BlockPos p) => ((long)(p.X & 0xFFFFFF) << 36) | ((long)(p.Z & 0xFFFFFF) << 12) | (long)(p.Y & 0xFFF);

        /// <summary>For <see cref="RiverRules.IsFed"/>: wash water placed by a running wash is fed.</summary>
        public static bool IsWetWash(BlockPos pos) => Instance != null && Instance.wetCells.ContainsKey(PosKey(pos));

        /// <summary>Chunk columns waiting in the queue, so each is queued once (0.7.3: re-queuing every loaded column each
        /// minute grew the queue faster than it drained, and newly loaded chunks waited many minutes).</summary>
        readonly ConcurrentDictionary<long, byte> queued = new ConcurrentDictionary<long, byte>(KeyComparer.Instance);

        void Queue(int cx, int cz)
        {
            if (queued.TryAdd(Key(cx, cz), 0)) queue.Enqueue(new Vec2i(cx, cz));
        }

        /// <summary>Works through the queue for up to 8 ms a tick: columns whose season hasn't changed cost little.</summary>
        void ProcessQueue()
        {
            if (Model == null || !RiverRules.Config.Seasons) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (watch.ElapsedMilliseconds < 8 && queue.TryDequeue(out Vec2i c))
            {
                queued.TryRemove(Key(c.X, c.Y), out _);
                try { Reconcile(c.X, c.Y, false); }
                catch (Exception e) { sapi.Logger.Error("[rivercurrents] Seasonal update failed in chunk {0},{1}: {2}", c.X, c.Y, e); }
            }
        }

        void RequeueLoaded()
        {
            if (Model == null || !RiverRules.Config.Seasons || queue.Count > 2000) return;
            double now = sapi.World.Calendar.TotalDays;
            foreach (var kv in sapi.WorldManager.AllLoadedMapchunks)
            {
                Vec2i c = sapi.WorldManager.MapChunkPosFromChunkIndex2D(kv.Key);
                ChunkSeason cs;
                lock (chunks) chunks.TryGetValue(Key(c.X, c.Y), out cs);
                if (cs != null && now - cs.LastCheck < 0.2) continue;
                Queue(c.X, c.Y);
            }
        }

        ChunkSeason Get(int cx, int cz, IMapChunk mapChunk)
        {
            long key = Key(cx, cz);
            lock (chunks)
            {
                if (chunks.TryGetValue(key, out var cs)) return cs;
                cs = new ChunkSeason { X = cx, Z = cz };
                cs.Data.Floodplain = SeasonData.ReadFloodplain(mapChunk.GetModdata(SeasonData.FloodplainKey));
                cs.Data.ReadWashes(mapChunk.GetModdata(SeasonData.WashKey));
                chunks[key] = cs;
                return cs;
            }
        }

        public void Enqueue(int cx, int cz) => Queue(cx, cz);

        /// <summary>Brings one chunk column up to date with the season. Returns blocks changed.</summary>
        public int Reconcile(int cx, int cz, bool force)
        {
            IMapChunk mapChunk = sapi.WorldManager.GetMapChunk(cx, cz);
            if (mapChunk == null || Model == null) return 0;
            ChunkSeason cs = Get(cx, cz, mapChunk);
            double now = sapi.World.Calendar.TotalDays;
            if (!force && now - cs.LastCheck < 0.1) return 0;
            cs.LastCheck = now;

            IBlockAccessor ba = sapi.World.BlockAccessor;
            int size = GlobalConstants.ChunkSize;
            ushort[] heights = mapChunk.RainHeightMap;
            var pos = new BlockPos(0);
            var washedAt = new List<BlockPos>();
            int changed = 0;

            // The full scan costs tens of ms: skip it while the season here is what it was at the last scan
            // (kept in the chunk, so a chunk reloaded in the same season is skipped too). Washes follow the hour anyway.
            var centre = new BlockPos(cx * size + size / 2, heights[(size / 2) * size + size / 2], cz * size + size / 2, 0);
            int code = Model.PhaseAt(centre).Code;
            int lastCode = mapChunk.GetModdata(PhaseKey, -1);
            if (cs.LastFull < 0) cs.LastFull = mapChunk.GetModdata(PhaseKey + "Day", -1000.0);
            if (!force && code == lastCode && now - cs.LastFull < 2)
            {
                changed += ReconcileWashes(cs, washedAt);
                WashAwayItems(washedAt);
                if (changed > 0) mapChunk.MarkDirty();
                return changed;
            }
            cs.LastFull = now;
            mapChunk.SetModdata(PhaseKey, code);
            mapChunk.SetModdata(PhaseKey + "Day", now);
            mapChunk.MarkDirty();
            var washColumns = new HashSet<int>();
            foreach (var w in cs.Data.Washes) washColumns.Add(w.Index);

            for (int lz = 0; lz < size; lz++)
            {
                for (int lx = 0; lx < size; lx++)
                {
                    if (washColumns.Contains(lz * size + lx)) continue;
                    int rainY = heights[lz * size + lx];
                    for (int y = rainY + 3; y >= Math.Max(1, rainY - 4); y--)
                    {
                        pos.Set(cx * size + lx, y, cz * size + lz);
                        Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        if (fluid.Id == 0) continue;
                        changed += Column(ba, pos, fluid, washedAt);
                        break;
                    }
                }
            }

            // Floodplain sheets.
            foreach (int packed in cs.Data.Floodplain)
            {
                int idx = packed & 0x3FF, top = packed >> 10;
                pos.Set(cx * size + idx % size, top + 1, cz * size + idx / size);
                SeasonPhase ph = Model.PhaseAt(pos.DownCopy(2));
                Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                if (ph.Flood)
                {
                    if (fluid.Id != 0 || floodSheet == null) continue;
                    var ground = pos.DownCopy();
                    Block g = ba.GetBlock(ground, BlockLayersAccess.Solid);
                    if (g.Id == 0 || g.Replaceable >= 6000 || !g.SideSolid[BlockFacing.UP.Index]) continue;
                    if (!MakeRoom(ba, pos, washedAt)) continue;
                    ba.SetBlock(floodSheet.Id, pos, BlockLayersAccess.Fluid);
                    StatSheet++; changed++;
                }
                else if (IsFlood(fluid))
                {
                    ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                    Silt(ba, pos.DownCopy());
                    changed++;
                }
            }

            changed += ReconcileWashes(cs, washedAt);
            WashAwayItems(washedAt);
            if (changed > 0) mapChunk.MarkDirty();
            return changed;
        }

        static bool IsFlood(Block b) => b?.Code?.Domain == RiverTiers.Domain && b.Code.Path.StartsWith("riverflood-");
        static bool IsLow(Block b) => b?.Code?.Domain == RiverTiers.Domain && b.Code.Path.StartsWith("riverlow-");

        /// <summary>The topmost fluid of one map column: flood, low water or river surface.</summary>
        int Column(IBlockAccessor ba, BlockPos pos, Block fluid, List<BlockPos> washedAt)
        {
            int changed = 0;
            if (IsFlood(fluid))
            {
                BlockPos below = pos.DownCopy();
                Block under = ba.GetBlock(below, BlockLayersAccess.Fluid);
                if (Model.PhaseAt(below).Flood && under.Id != 0) return 0;
                ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                changed++;
                if (under.Id == 0) { Silt(ba, below); return changed; }
                pos = below;
                fluid = under;
            }

            SeasonPhase ph = Model.PhaseAt(pos);
            if (IsLow(fluid))
            {
                if (ph.Low) return changed;
                Block back = Restore(ba, pos, fluid);
                if (back == null) return changed;
                ba.SetBlock(back.Id, pos, BlockLayersAccess.Fluid);
                StatRestored++;
                changed++;
                fluid = back;
            }

            if (!RiverFlow.IsRiver(fluid) || RiverTiers.IsSalt(fluid) || Reservoir.IsPool(fluid) || fluid is BlockRiverIce) return changed;
            if (fluid.LiquidLevel != RiverFlow.SourceLevel && !Ford.IsFord(fluid)) return changed;
            string flow = RiverFlow.FlowOf(fluid);
            if (flow == "d") return changed;

            // Speed: TierFor includes the season's shift.
            if (RiverRules.Config.WidthTiers && RiverFlow.IsHorizontal(flow) && !Ford.IsFord(fluid))
            {
                RiverTier? t = RiverRules.TierFor(ba, pos, fluid, flow);
                RiverTier cur = RiverRules.TierOfBlock(fluid);
                if (t != null && t.Value != cur && t.Value != RiverTier.Still)
                {
                    Block nb = RiverTiers.SourceBlock(sapi.World, t.Value, flow, false);
                    if (nb != null)
                    {
                        ba.SetBlock(nb.Id, pos, BlockLayersAccess.Fluid);
                        fluid = nb;
                        StatTier++;
                        changed++;
                    }
                }
            }

            // Low water: edge shallows (one deep, at the bank) and fords drop.
            if (ph.Low && (Ford.IsFord(fluid) || (IsShallow(ba, pos) && AtBank(ba, pos))))
            {
                Block low = sapi.World.GetBlock(new AssetLocation(RiverTiers.Domain, "riverlow-" + (Ford.IsFord(fluid) ? "ford" : "river") + "-" + flow));
                if (low != null)
                {
                    ba.SetBlock(low.Id, pos, BlockLayersAccess.Fluid);
                    StatLow++;
                    return changed + 1;
                }
            }

            // Flood: one block up over the river, unless that would stand at a drop.
            if (ph.Flood && !Ford.IsFord(fluid))
            {
                BlockPos up = pos.UpCopy();
                if (ba.GetBlock(up, BlockLayersAccess.Fluid).Id != 0) return changed;
                Block s = ba.GetBlock(up, BlockLayersAccess.Solid);
                if (s.Id != 0 && s.Replaceable < 6000) return changed;
                var n = new BlockPos(pos.dimension);
                foreach (BlockFacing f in BlockFacing.HORIZONTALS)
                {
                    n.Set(pos.X + f.Normali.X, pos.Y, pos.Z + f.Normali.Z);
                    if (ba.GetBlock(n, BlockLayersAccess.Fluid).Id == 0 && ba.GetBlock(n, BlockLayersAccess.Solid).Id == 0) return changed;
                }
                int fi = Array.IndexOf(SeasonData.Flows, flow);
                Block fb = floodFull[fi < 0 ? 8 : fi];
                if (fb == null) return changed;
                ba.SetBlock(fb.Id, up, BlockLayersAccess.Fluid);
                StatFlood++;
                changed++;
            }
            return changed;
        }

        Block Restore(IBlockAccessor ba, BlockPos pos, Block low)
        {
            string kind = low.Variant["kind"], flow = low.Variant["flow"];
            if (kind == "ford") return Ford.Block(sapi.World, flow);
            if (flow == "still") return RiverTiers.SourceBlock(sapi.World, RiverTier.Still, "still", false);
            Block calm = RiverTiers.SourceBlock(sapi.World, RiverTier.Slow, flow, false);
            RiverTier t = RiverRules.TierFor(ba, pos, calm, flow) ?? RiverTier.Slow;
            if (t == RiverTier.Still) t = RiverTier.Slow;
            return RiverTiers.SourceBlock(sapi.World, t, flow, false);
        }

        static bool IsShallow(IBlockAccessor ba, BlockPos pos)
        {
            Block below = ba.GetBlock(pos.DownCopy(), BlockLayersAccess.Solid);
            return below.Id != 0 && below.SideSolid[BlockFacing.UP.Index];
        }

        static bool AtBank(IBlockAccessor ba, BlockPos pos)
        {
            var n = new BlockPos(pos.dimension);
            foreach (BlockFacing f in BlockFacing.HORIZONTALS)
            {
                n.Set(pos.X + f.Normali.X, pos.Y, pos.Z + f.Normali.Z);
                Block s = ba.GetBlock(n, BlockLayersAccess.Solid);
                if (s.Id != 0 && s.SideSolid[f.Opposite.Index]) return true;
            }
            return false;
        }

        /// <summary>
        /// Gets a cell ready for flood water: empty or plants stay; fragile things wash away; fires and torches go out (and
        /// keep the water off). Solid building blocks are never touched. True if water may go in.
        /// </summary>
        bool MakeRoom(IBlockAccessor ba, BlockPos pos, List<BlockPos> washedAt)
        {
            washedAt?.Add(pos.Copy());
            Block s = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (s.Id == 0) return true;
            string path = s.Code?.Path ?? "";
            BlockEntity be = ba.GetBlockEntity(pos);
            if (be is BlockEntityFirepit fp)
            {
                if (fp.IsBurning) { fp.fuelBurnTime = 0; fp.setBlockState("extinct"); StatWashedAway++; }
                return false;
            }
            if (be is BlockEntityPitKiln kiln)
            {
                if (kiln.Lit) { kiln.KillFire(false); StatWashedAway++; }
                return false;
            }
            if (path.StartsWith("torch-") && s.Variant["state"] == "lit")
            {
                Block put = sapi.World.GetBlock(s.CodeWithVariant("state", "extinct"));
                if (put != null) { ba.ExchangeBlock(put.Id, pos); StatWashedAway++; }
                return false;
            }
            foreach (var f in fragile)
            {
                if (s.WildCardMatch(f))
                {
                    ba.SetBlock(0, pos);
                    StatWashedAway++;
                    return true;
                }
            }
            return s.Replaceable >= 6000;
        }

        void WashAwayItems(List<BlockPos> cells)
        {
            if (cells.Count == 0) return;
            var set = new HashSet<long>();
            foreach (var c in cells) set.Add(PosKey(c));
            var seen = new HashSet<long>();
            foreach (var c in cells)
            {
                long ck = ((long)(c.X >> 3) << 32) ^ (uint)(c.Z >> 3);
                if (!seen.Add(ck)) continue;
                var centre = new Vec3d((c.X & ~7) + 4, c.Y, (c.Z & ~7) + 4);
                foreach (Entity e in sapi.World.GetEntitiesAround(centre, 7, 4, en => en is EntityItem))
                {
                    if (set.Contains(PosKey(e.Pos.AsBlockPos))) { e.Die(EnumDespawnReason.Removed); StatWashedAway++; }
                }
            }
        }

        /// <summary>Flood silt: farmland a flood covered gets nutrients back, up to its soil's fertility plus FloodSilt.</summary>
        void Silt(IBlockAccessor ba, BlockPos ground)
        {
            if (!(ba.GetBlockEntity(ground) is BlockEntityFarmland farm)) return;
            float add = RiverRules.Config.FloodSilt;
            float[] n = farm.Nutrients;
            int[] orig = farm.OriginalFertility;
            for (int i = 0; i < 3 && i < n.Length; i++)
            {
                float cap = Math.Min(100f, (orig != null && i < orig.Length ? orig[i] : 50) + add);
                if (n[i] < cap) n[i] = Math.Min(cap, n[i] + add);
            }
            farm.MarkDirty(true);
            StatSilt++;
        }

        // ---- Washes ----

        public struct WashState
        {
            public bool Wet;
            public RiverTier Tier;
            public double WarnAt;   // start of the next flash flood when it is close (else -1)
            public string Why;
        }

        double Hash01(long key, long day, int salt)
        {
            ulong h = (ulong)sapi.World.SeedWorldgen * 0x9E3779B97F4A7C15UL ^ (ulong)key * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(day * 0x165667B19E3779F9L) ^ (ulong)salt * 0x27D4EB2F165667C5UL;
            h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
            return (h >> 11) / (double)(1UL << 53);
        }

        public WashState StateOf(WashSystem sys)
        {
            var cfg = RiverRules.Config;
            double now = sapi.World.Calendar.TotalDays;
            var st = new WashState { WarnAt = -1, Tier = RiverTier.Calm };
            if (sys.Melt)
            {
                float melt = Model.MeltAt(new BlockPos(sys.HeadX, sys.HeadY + 8, sys.HeadZ, 0));
                st.Wet = melt >= cfg.RunMelt;
                st.Tier = melt >= 6 ? RiverTier.Rapids : RiverTier.Calm;
                st.Why = string.Format("snowmelt {0:0.0} mm/day at its head", melt);
                return st;
            }
            double start = -1;
            if (forcedFlash.TryGetValue(sys.Key, out double fs) && now < fs + 0.3) start = fs;
            else
            {
                var end = new BlockPos(sys.EndX, sapi.World.SeaLevel + 10, sys.EndZ, 0);
                float rain = Model.RainAt(end);
                if (rain >= cfg.FlashFloodMaxRain) { st.Why = string.Format("too rainy for flash floods ({0:0.00})", rain); return st; }
                long today = (long)Math.Floor(now);
                for (long d = today - 1; d <= today + 1; d++)
                {
                    if (SeasonModel.IsWinter(Model.SeasonRel(end, d))) continue;
                    if (Hash01(sys.Key, d, 1) >= cfg.FlashFloodChancePerDay) continue;
                    double s = d + Hash01(sys.Key, d, 2);
                    if (now >= s - 0.06 && now < s + 0.3) { start = s; break; }
                }
                st.Why = string.Format("dry climate ({0:0.00}), next flash flood unknown", rain);
            }
            if (start < 0) return st;
            if (now < start) { st.WarnAt = start; st.Why = "flash flood coming"; return st; }
            st.Wet = true;
            st.Tier = now - start < 0.08 ? RiverTier.Rapids : RiverTier.Calm;
            st.Why = string.Format("flash flood, {0:0.0} hours in", (now - start) * 24);
            return st;
        }

        public void ForceFlash(WashSystem sys) => forcedFlash[sys.Key] = sapi.World.Calendar.TotalDays;
        public void ClearForced() => forcedFlash.Clear();

        int ReconcileWashes(ChunkSeason cs, List<BlockPos> washedAt)
        {
            var d = cs.Data;
            if (d.Washes.Count == 0) return 0;
            IBlockAccessor ba = sapi.World.BlockAccessor;
            int size = GlobalConstants.ChunkSize;
            var states = new WashState[d.Systems.Count];
            for (int i = 0; i < states.Length; i++) states[i] = StateOf(d.Systems[i]);
            int changed = 0;
            var pos = new BlockPos(0);
            var npos = new BlockPos(0);
            List<WashCell> joined = null;
            foreach (var c in d.Washes)
            {
                if (c.System >= states.Length) continue;
                // A wash that runs into a lake: where the lake's water stands beside the bed (across a chunk border,
                // which worldgen can't see), the bed takes the lake's water, cell by cell as each neighbour fills.
                if (!states[c.System].Wet && JoinLake(ba, cs, c, pos, npos))
                {
                    (joined ??= new List<WashCell>()).Add(c);
                    changed += c.Depth;
                    continue;
                }
                var st = states[c.System];
                string flow = SeasonData.Flows[c.Flow % 8];
                Block water = RiverTiers.SourceBlock(sapi.World, st.Tier, flow, false);
                for (int y = c.WaterY - c.Depth + 1; y <= c.WaterY; y++)
                {
                    pos.Set(cs.X * size + c.Index % size, y, cs.Z * size + c.Index / size);
                    Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                    long pk = PosKey(pos);
                    if (st.Wet && water != null)
                    {
                        wetCells[pk] = 1;
                        if (fluid.Id == water.Id) continue;
                        if (fluid.Id != 0 && !(RiverFlow.IsRiver(fluid) && fluid.LiquidLevel == RiverFlow.SourceLevel)) continue;
                        if (fluid.Id == 0 && !MakeRoom(ba, pos, washedAt)) continue;
                        ba.SetBlock(water.Id, pos, BlockLayersAccess.Fluid);
                        StatWashFill++;
                        changed++;
                    }
                    else
                    {
                        if (!wetCells.TryRemove(pk, out _) && !RiverFlow.IsRiver(fluid)) continue;
                        if (!RiverFlow.IsRiver(fluid)) continue;
                        ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
                        StatWashDrain++;
                        changed++;
                        if (y == c.WaterY - c.Depth + 1) Silt(ba, pos.DownCopy());
                        // Wake the water around so any that spilled from the wash drains too.
                        ba.TriggerNeighbourBlockUpdate(pos);
                    }
                }
            }
            if (joined != null)
            {
                foreach (var c in joined) d.Washes.Remove(c);
                IMapChunk mc = sapi.WorldManager.GetMapChunk(cs.X, cs.Z);
                if (mc != null) { mc.SetModdata(SeasonData.WashKey, d.WashBytes()); mc.MarkDirty(); }
                StatWashJoined += joined.Count;
            }
            return changed;
        }

        public long StatWashJoined;

        bool JoinLake(IBlockAccessor ba, ChunkSeason cs, WashCell c, BlockPos pos, BlockPos npos)
        {
            if (lakeWater == null) lakeWater = sapi.World.GetBlock(new AssetLocation("game", "water-still-7"));
            if (lakeWater == null) return false;
            int size = GlobalConstants.ChunkSize;
            int x = cs.X * size + c.Index % size, z = cs.Z * size + c.Index / size;
            int bottom = c.WaterY - c.Depth + 1, top = -1;
            for (int y = c.WaterY; y >= bottom && top < 0; y--)
            {
                foreach (BlockFacing f in BlockFacing.HORIZONTALS)
                {
                    npos.Set(x + f.Normali.X, y, z + f.Normali.Z);
                    Block n = ba.GetBlock(npos, BlockLayersAccess.Fluid);
                    if (n.Id == 0 || RiverFlow.IsRiver(n) || n.LiquidLevel != RiverFlow.SourceLevel) continue;
                    if (n.LiquidCode != "water" && n.LiquidCode != "saltwater") continue;
                    if (RiverFlow.FlowOf(n) != "still") continue;
                    top = y;
                    break;
                }
            }
            if (top < 0) return false;
            for (int y = bottom; y <= top; y++)
            {
                pos.Set(x, y, z);
                if (ba.GetBlock(pos, BlockLayersAccess.Solid).Id != 0 || ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) continue;
                ba.SetBlock(lakeWater.Id, pos, BlockLayersAccess.Fluid);
            }
            return true;
        }

        Block lakeWater;

        /// <summary>Every few seconds: washes in loaded chunks follow their flash floods by the hour, with a rumble first.</summary>
        void TickWashes()
        {
            if (Model == null || !RiverRules.Config.Seasons) return;
            List<ChunkSeason> list;
            lock (chunks) list = new List<ChunkSeason>(chunks.Values);
            double now = sapi.World.Calendar.TotalDays;
            foreach (var cs in list)
            {
                if (cs.Data.Washes.Count == 0) continue;
                var washedAt = new List<BlockPos>();
                try
                {
                    int changed = ReconcileWashes(cs, washedAt);
                    WashAwayItems(washedAt);
                    if (changed > 0) sapi.WorldManager.GetMapChunk(cs.X, cs.Z)?.MarkDirty();
                }
                catch (Exception e) { sapi.Logger.Error("[rivercurrents] Wash update failed: {0}", e); }

                foreach (var sys in cs.Data.Systems)
                {
                    if (sys.Melt) continue;
                    var st = StateOf(sys);
                    if (st.WarnAt < 0) continue;
                    if (warned.TryGetValue(sys.Key, out double w) && Math.Abs(w - st.WarnAt) < 0.01) continue;
                    warned[sys.Key] = st.WarnAt;
                    Rumble(cs);
                }
            }
            if (warned.Count > 500) warned.Clear();
        }

        void Rumble(ChunkSeason cs)
        {
            int size = GlobalConstants.ChunkSize;
            var c = cs.Data.Washes[0];
            double x = cs.X * size + c.Index % size + 0.5, z = cs.Z * size + c.Index / size + 0.5, y = c.WaterY;
            foreach (IPlayer p in sapi.World.AllOnlinePlayers)
            {
                var e = p.Entity;
                if (e == null) continue;
                double dx = e.Pos.X - x, dz = e.Pos.Z - z;
                if (dx * dx + dz * dz > 160 * 160) continue;
                sapi.World.PlaySoundAt(new AssetLocation("game", "sounds/weather/lowgrumble"), x, y, z, null, true, 96, 1f);
                sapi.World.PlaySoundAt(new AssetLocation("game", "sounds/weather/lightning-distant"), x, y + 40, z, null, true, 128, 0.8f);
                break;
            }
        }

        // ---- Inspection (commands, tests) ----

        public SeasonData DataAt(int cx, int cz)
        {
            IMapChunk mc = sapi.WorldManager.GetMapChunk(cx, cz);
            return mc == null ? null : Get(cx, cz, mc).Data;
        }

        /// <summary>Counts of seasonal and river blocks in a chunk column's surface band.</summary>
        public string Census(int cx, int cz)
        {
            IMapChunk mc = sapi.WorldManager.GetMapChunk(cx, cz);
            if (mc == null) return "not loaded";
            IBlockAccessor ba = sapi.World.BlockAccessor;
            int size = GlobalConstants.ChunkSize;
            var counts = new SortedDictionary<string, int>();
            var pos = new BlockPos(0);
            for (int lz = 0; lz < size; lz++)
                for (int lx = 0; lx < size; lx++)
                {
                    int rainY = mc.RainHeightMap[lz * size + lx];
                    for (int y = rainY + 3; y >= Math.Max(1, rainY - 6); y--)
                    {
                        pos.Set(cx * size + lx, y, cz * size + lz);
                        Block f = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        if (f.Id == 0 || f.Code.Domain != RiverTiers.Domain) continue;
                        string k = f.Code.Path.Split('-')[0];
                        if (f.Code.Path.StartsWith("riverflood-")) k = f.Code.Path.EndsWith("-2") ? "floodsheet" : "flood";
                        counts.TryGetValue(k, out int n);
                        counts[k] = n + 1;
                    }
                }
            var sb = new StringBuilder();
            foreach (var kv in counts) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            return sb.Length == 0 ? "none" : sb.ToString().Trim();
        }
    }
}

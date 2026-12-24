using System;
using System.Collections.Generic;
using ProtoBuf;
using TerrainOverhaul.Valleys;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// Wells: a narrow hole dug down to the groundwater fills from the bottom, a little after the last block is dug, and
    /// fills again when water is taken. Groundwater comes in through natural ground only, and only through a layer
    /// <see cref="Layer"/> blocks thick: whoever digs on leaves it behind and the water drains, so mines stay dry. So do
    /// cellars, which are wider than a well, and any hole with a paved floor.
    /// </summary>
    public class Wells : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        const string WellKey = "terrainoverhaul:wells", LevelKey = "terrainoverhaul:groundwater";
        /// <summary>A well is at most this many blocks across in all (2x2).</summary>
        const int MaxCells = 4;
        /// <summary>How far under the groundwater's surface a hole still fills, and how deep the water gets.</summary>
        public const int Layer = 5, MaxWater = 3;
        const int SeepSeconds = 8;

        [ProtoContract]
        public class Well
        {
            /// <summary>The lowest block of water, and how many blocks of water stand in the well so far.</summary>
            [ProtoMember(1)] public int X;
            [ProtoMember(2)] public int Y;
            [ProtoMember(3)] public int Z;
            [ProtoMember(4)] public int Filled;
        }

        ICoreServerAPI sapi;
        ValleyWorldgen gen;
        TerrainOverhaulConfig config;
        int waterId;
        readonly Dictionary<BlockPos, long> waiting = new Dictionary<BlockPos, long>();
        /// <summary>Wells in loaded chunk columns.</summary>
        readonly Dictionary<Vec2i, List<Well>> loaded = new Dictionary<Vec2i, List<Well>>();
        readonly HashSet<Vec2i> working = new HashSet<Vec2i>();
        long lastRefill;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = TerrainOverhaulConfig.Load(api);
            if (!config.Wells) return;
            gen = api.ModLoader.GetModSystem<ValleyWorldgen>();
            waterId = api.World.GetBlock(new AssetLocation("water-still-7"))?.Id ?? 0;
            if (waterId == 0) return;
            api.Event.DidBreakBlock += (player, oldBlock, sel) => Changed(sel.Position, true);
            api.Event.DidPlaceBlock += (player, oldBlock, sel, stack) => Changed(sel.Position, false);
            api.Event.ChunkColumnLoaded += (at, chunks) =>
            {
                var list = chunks.Length == 0 ? null : chunks[0]?.MapChunk?.GetModdata<List<Well>>(WellKey);
                if (list != null && list.Count > 0) loaded[at.Copy()] = list;
            };
            api.Event.ChunkColumnUnloaded += at => loaded.Remove(new Vec2i(at.X, at.Z));
            api.Event.RegisterGameTickListener(_ => Tick(), 1000);
        }

        /// <summary>
        /// Height of the groundwater's top block at a column, or null while it isn't known yet. Never above the block under
        /// the surface. Main thread only.
        /// </summary>
        public int? LevelAt(int x, int z)
        {
            var at = new Vec2i(x / Cs, z / Cs);
            var map = sapi.WorldManager.GetMapChunk(at.X, at.Y);
            if (map?.WorldGenTerrainHeightMap == null) return null;
            var c = map.GetModdata<float[]>(LevelKey);
            if (c == null || c.Length != 4)
            {
                Survey(at);
                return null;
            }
            int lx = x % Cs, lz = z % Cs;
            float level = GameMath.BiLerp(c[0], c[1], c[2], c[3], lx / (float)Cs, lz / (float)Cs);
            return Math.Min((int)Math.Floor(level), map.WorldGenTerrainHeightMap[lz * Cs + lx] - 1);
        }

        /// <summary>Whether this block is water that a well keeps filled.</summary>
        public bool IsWell(BlockPos pos)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!loaded.TryGetValue(new Vec2i((pos.X + dx * 3) / Cs, (pos.Z + dz * 3) / Cs), out var list)) continue;
                    foreach (var w in list)
                        if (pos.Y >= w.Y && pos.Y < w.Y + w.Filled && Math.Abs(pos.X - w.X) <= 3 && Math.Abs(pos.Z - w.Z) <= 3
                            && LevelCells(new BlockPos(w.X, pos.Y, w.Z, 0))?.Contains(pos) == true) return true;
                }
            return false;
        }

        /// <summary>Works out the groundwater of a chunk column in the background, as unplanned land can take a while.</summary>
        void Survey(Vec2i at)
        {
            if (working.Count > 4 || !working.Add(at)) return;
            TyronThreadPool.QueueTask(() =>
            {
                float[] levels = null;
                try
                {
                    if (gen.EnsureReady())
                    {
                        levels = new float[4];
                        for (int k = 0; k < 4; k++) levels[k] = gen.GroundwaterLevel((at.X + k % 2) * Cs, (at.Y + k / 2) * Cs);
                    }
                }
                catch (Exception e) { sapi.Logger.Error("[terrainoverhaul] Groundwater of chunk {0},{1} failed: {2}", at.X, at.Y, e); }
                sapi.Event.EnqueueMainThreadTask(() =>
                {
                    working.Remove(at);
                    var map = levels == null ? null : sapi.WorldManager.GetMapChunk(at.X, at.Y);
                    if (map == null) return;
                    map.SetModdata(LevelKey, levels);
                    map.MarkDirty();
                }, "terrainoverhaul-groundwater");
            }, "terrainoverhaul-groundwater");
        }

        /// <summary>A block was dug or placed here.</summary>
        public void Changed(BlockPos pos, bool dug)
        {
            if (pos.dimension != 0) return;
            // Check wells whose water or floor this may have opened, before anything runs off.
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var at = new Vec2i((pos.X + dx * 3) / Cs, (pos.Z + dz * 3) / Cs);
                    if (!loaded.TryGetValue(at, out var list)) continue;
                    foreach (var w in list.ToArray())
                        if (Math.Abs(w.X - pos.X) <= 3 && Math.Abs(w.Z - pos.Z) <= 3 && pos.Y >= w.Y - 1 && pos.Y <= w.Y + MaxWater) Fill(at, w, false);
                }
            if (!dug) return;
            int? level = LevelAt(pos.X, pos.Z);
            if (level is int top)
            {
                if (pos.Y > top && pos.Y <= top + 3) Damp(pos);
                if (pos.Y > top || pos.Y <= top - Layer) return;
            }
            waiting[pos.Copy()] = sapi.World.ElapsedMilliseconds + SeepSeconds * 1000;
        }

        /// <summary>A few drops where someone digs just above the groundwater.</summary>
        void Damp(BlockPos pos)
        {
            sapi.World.SpawnParticles(12, ColorUtil.ToRgba(190, 200, 140, 90), new Vec3d(pos.X + 0.1, pos.Y + 0.05, pos.Z + 0.1), new Vec3d(pos.X + 0.9, pos.Y + 0.3, pos.Z + 0.9),
                new Vec3f(-0.2f, 0.2f, -0.2f), new Vec3f(0.2f, 0.8f, 0.2f), 1.2f, 1, 0.25f, EnumParticleModel.Cube);
        }

        void Tick()
        {
            long now = sapi.World.ElapsedMilliseconds;
            if (waiting.Count > 0)
            {
                List<BlockPos> ready = null;
                foreach (var kv in waiting) if (kv.Value <= now) (ready ??= new List<BlockPos>()).Add(kv.Key);
                if (ready != null)
                    foreach (var pos in ready)
                    {
                        waiting.Remove(pos);
                        if (LevelAt(pos.X, pos.Z) is int level) TryStart(pos, level);
                        else if (sapi.WorldManager.GetMapChunk(pos.X / Cs, pos.Z / Cs) != null) waiting[pos] = now + 2000;
                    }
            }
            if (loaded.Count == 0 || now - lastRefill < SeepSeconds * 1000) return;
            lastRefill = now;
            foreach (var kv in new List<KeyValuePair<Vec2i, List<Well>>>(loaded))
                foreach (var w in kv.Value.ToArray()) Fill(kv.Key, w, true);
        }

        void TryStart(BlockPos pos, int level)
        {
            if (pos.Y > level || pos.Y <= level - Layer) return;
            var cells = LevelCells(pos);
            if (cells == null || !NaturalFloor(cells)) return;
            // The hole must be a shaft: open above, and no wider there.
            if (LevelCells(pos.UpCopy()) == null) return;
            var first = cells[0];
            foreach (var c in cells) if (c.Z < first.Z || c.Z == first.Z && c.X < first.X) first = c;
            var at = new Vec2i(first.X / Cs, first.Z / Cs);
            if (!loaded.TryGetValue(at, out var list)) loaded[at] = list = new List<Well>();
            foreach (var w in list) if (Math.Abs(w.X - first.X) <= 1 && Math.Abs(w.Z - first.Z) <= 1 && first.Y >= w.Y && first.Y < w.Y + MaxWater) return;
            var well = new Well { X = first.X, Y = first.Y, Z = first.Z };
            list.Add(well);
            Fill(at, well, true);
        }

        /// <summary>Tops a well up by one block, or empties it when its hole no longer holds water.</summary>
        void Fill(Vec2i at, Well well, bool rise)
        {
            var ba = sapi.World.BlockAccessor;
            var pos = new BlockPos(well.X, well.Y, well.Z, 0);
            int? known = LevelAt(well.X, well.Z);
            if (known == null || ba.GetChunkAtBlockPos(pos) == null) return;
            int depth = Math.Min(MaxWater, known.Value - well.Y + 1), before = well.Filled, tight = 0;
            var levels = new List<List<BlockPos>>();
            for (int k = 0; k < depth; k++)
            {
                var cells = LevelCells(pos.UpCopy(k));
                if (cells == null || k == 0 && !NaturalFloor(cells)) break;
                levels.Add(cells);
                tight++;
            }
            int target = Math.Min(tight, rise ? well.Filled + 1 : well.Filled);
            // Water that no longer has a tight hole round it is taken away, or it would run off for ever.
            for (int k = target; k < before; k++) Drain(pos.UpCopy(k));
            for (int k = 0; k < target; k++)
                foreach (var c in levels[k])
                {
                    var fluid = ba.GetBlock(c, BlockLayersAccess.Fluid);
                    if (fluid.Id == waterId || fluid.Id != 0 && !fluid.IsLiquid()) continue;   // full, or frozen
                    ba.SetBlock(waterId, c, BlockLayersAccess.Fluid);
                    ba.TriggerNeighbourBlockUpdate(c);
                }
            well.Filled = target;
            if (target == 0)
            {
                loaded[at].Remove(well);
                if (loaded[at].Count == 0) loaded.Remove(at);
            }
            if (target != before || target == 0) Save(at);
        }

        void Drain(BlockPos pos)
        {
            var ba = sapi.World.BlockAccessor;
            var p = new BlockPos(0);
            for (int dx = -MaxCells; dx <= MaxCells; dx++)
                for (int dz = -MaxCells; dz <= MaxCells; dz++)
                {
                    if (Math.Abs(dx) + Math.Abs(dz) >= MaxCells) continue;
                    p.Set(pos.X + dx, pos.Y, pos.Z + dz);
                    if (ba.GetBlock(p, BlockLayersAccess.Fluid).Id != waterId) continue;
                    ba.SetBlock(0, p, BlockLayersAccess.Fluid);
                    ba.TriggerNeighbourBlockUpdate(p);
                }
        }

        void Save(Vec2i at)
        {
            var map = sapi.WorldManager.GetMapChunk(at.X, at.Y);
            if (map == null) return;
            if (loaded.TryGetValue(at, out var list)) map.SetModdata(WellKey, list);
            else map.RemoveModdata(WellKey);
            map.MarkDirty();
        }

        /// <summary>The open blocks of a hole at one height, or null when it is wider than a well there or solid.</summary>
        List<BlockPos> LevelCells(BlockPos start)
        {
            var ba = sapi.World.BlockAccessor;
            if (!Open(ba, start)) return null;
            var cells = new List<BlockPos> { start.Copy() };
            for (int i = 0; i < cells.Count; i++)
                foreach (var face in BlockFacing.HORIZONTALS)
                {
                    var next = cells[i].AddCopy(face);
                    if (cells.Contains(next) || !Open(ba, next)) continue;
                    if (cells.Count >= MaxCells) return null;
                    cells.Add(next);
                }
            return cells;
        }

        /// <summary>Ladders and the like leave a block open to water; whole blocks don't.</summary>
        static bool Open(IBlockAccessor ba, BlockPos pos)
        {
            var solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
            if (solid.Id == 0) return true;
            foreach (var face in BlockFacing.HORIZONTALS) if (!solid.SideSolid[face.Index]) return true;
            return false;
        }

        /// <summary>The whole floor is natural ground, which water can seep through.</summary>
        bool NaturalFloor(List<BlockPos> cells)
        {
            var ba = sapi.World.BlockAccessor;
            foreach (var c in cells)
            {
                var floor = ba.GetBlock(c.DownCopy(), BlockLayersAccess.Solid);
                switch (floor.BlockMaterial)
                {
                    case EnumBlockMaterial.Soil: case EnumBlockMaterial.Gravel: case EnumBlockMaterial.Sand: case EnumBlockMaterial.Ore: break;
                    case EnumBlockMaterial.Stone: if (floor.Code.Path.StartsWith("rock-") || floor.Code.Path.StartsWith("crackedrock-")) break; return false;
                    default: return false;
                }
                if (!floor.SideSolid[BlockFacing.UP.Index]) return false;
            }
            return true;
        }
    }
}

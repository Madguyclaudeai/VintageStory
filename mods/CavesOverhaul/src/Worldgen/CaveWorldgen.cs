using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using OverhaulCore.Routing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace CavesOverhaul.Worldgen
{
    /// <summary>
    /// Carves the planned caves into new chunks, right after the game's own tunnels and before soil is laid, so openings get
    /// soil and grass on their rims. Water goes in with the carving; once the neighbouring chunks exist, a second pass makes
    /// sure no water stands next to an open hole.
    /// </summary>
    public class CaveWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        /// <summary>Rock left between a cave and any sea, lake or river above it.</summary>
        const int Roof = 5;

        ICoreServerAPI sapi;
        CavesConfig config;
        GlobalConfig gcfg;
        RiverRouting routing;
        ModSystemWorldGenStructures structures;
        NormalizedSimplexNoise wallNoise;
        IBlockAccessor blockAccessor;
        readonly object initLock = new object();
        readonly ConcurrentDictionary<long, ChunkCaves> built = new ConcurrentDictionary<long, ChunkCaves>();
        /// <summary>River Currents' flowing water by stream kind, and its spring; empty without that mod.</summary>
        readonly int[] streamIds = new int[32];
        int springId, iceId, packedIceId, haliteId;
        bool[] isRock;

        public CavePlanner Planner { get; private set; }
        public RockOracle Rock { get; private set; }
        public TerrainEstimate Terrain { get; private set; }
        public bool FlowingRivers { get; private set; }

        public long StatChunks, StatCarved, StatBlocks, StatWater, StatSealed, StatErrors, StatTicks, StatNotReady;
        public string LastError;
        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After GenCaves (0.3), before GenBlockLayers (0.4). In the later pass: after ore (0.2), before ponds (0.4).
        public override double ExecuteOrder() => 0.32;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<CavesModSystem>().Config;
            routing = api.ModLoader.GetModSystem<RiverRouting>();
            structures = api.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            if (!TerraGenConfig.DoDecorationPass) return;
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = p.GetBlockAccessor(false));
            api.Event.InitWorldGenerator(LoadBlocks, "standard");
            api.Event.ChunkColumnGeneration(r => Timed(r, Carve), EnumWorldGenPass.Terrain, "standard");
            api.Event.ChunkColumnGeneration(r => Timed(r, Finish), EnumWorldGenPass.TerrainFeatures, "standard");
            api.Event.ChunkColumnGeneration(r => Timed(r, Flow), EnumWorldGenPass.Vegetation, "standard");
        }

        void LoadBlocks()
        {
            gcfg = GlobalConfig.GetInstance(sapi);
            isRock = new bool[sapi.World.Blocks.Count];
            foreach (var b in sapi.World.Blocks)
                if (b?.Code != null) isRock[b.Id] = b.Code.Path.StartsWith("rock-", StringComparison.Ordinal);
            iceId = sapi.World.GetBlock(new AssetLocation("glacierice"))?.Id ?? 0;
            packedIceId = sapi.World.GetBlock(new AssetLocation("packedglacierice"))?.Id ?? 0;
            haliteId = sapi.World.GetBlock(new AssetLocation("rock-halite"))?.Id ?? 0;
            Array.Clear(streamIds);
            FlowingRivers = false;
            if (config.FlowingRivers && sapi.ModLoader.IsModEnabled("rivercurrents"))
            {
                string[] flows = { "e", "se", "s", "sw", "w", "nw", "n", "ne" };
                bool all = true;
                for (int i = 0; i < 32; i++)
                {
                    string speed = (i & 8) != 0 ? "riverrapids" : (i & 16) != 0 ? "riverwater" : "riverrapids";
                    streamIds[i] = sapi.World.GetBlock(new AssetLocation("rivercurrents", speed + "-" + flows[i & 7] + "-7"))?.Id ?? 0;
                    // The foot of a fall is a ford: over full water the upper reach would run on at its own level, because
                    // River Currents takes full water between two banks for the floor of a channel.
                    if ((i & 8) != 0) streamIds[i] = sapi.World.GetBlock(new AssetLocation("rivercurrents", "riverford-" + flows[i & 7] + "-4"))?.Id ?? streamIds[i];
                    all &= streamIds[i] != 0;
                }
                springId = sapi.World.GetBlock(new AssetLocation("rivercurrents", "riverspring"))?.Id ?? 0;
                FlowingRivers = all && springId != 0;
                if (!FlowingRivers) Mod.Logger.Warning("River Currents is installed but its water blocks weren't found; underground rivers will stand still.");
            }
        }

        public bool EnsureReady()
        {
            if (Planner != null) return true;
            lock (initLock)
            {
                if (Planner != null) return true;
                if (routing == null || !routing.EnsureReady()) return false;
                var rock = RockOracle.Create(sapi);
                if (rock == null) return false;
                Rock = rock;
                Terrain = routing.Terrain;
                wallNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 11.0, 0.6, sapi.WorldManager.SeedWorldgen + 4177);
                Planner = new CavePlanner(sapi, config, Terrain, rock);
                return true;
            }
        }

        void Timed(IChunkColumnGenerateRequest request, Action<IChunkColumnGenerateRequest> work)
        {
            if (!EnsureReady()) { Interlocked.Increment(ref StatNotReady); return; }
            long start = Stopwatch.GetTimestamp();
            try { work(request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Making caves failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        /// <summary>The planned caves of a chunk column, whether or not it has been generated.</summary>
        public ChunkCaves CavesOf(int chunkX, int chunkZ)
        {
            long key = ((long)chunkX << 32) ^ (uint)chunkZ;
            if (built.TryGetValue(key, out var c)) return c;
            if (built.Count > 1500) built.Clear();
            // Story locations keep their own ground, like with the game's tunnels.
            if (structures?.GetIntersectingStructure(chunkX * Cs + Cs / 2, chunkZ * Cs + Cs / 2, ModStdWorldGen.CavesHashCode) != null) c = ChunkCaves.Empty;
            else c = ChunkCaves.Build(Planner.Near(chunkX * Cs, chunkZ * Cs, chunkX * Cs + Cs - 1, chunkZ * Cs + Cs - 1), wallNoise, chunkX, chunkZ, sapi.WorldManager.MapSizeY);
            built[key] = c;
            return c;
        }

        static int Solid(IServerChunk[] chunks, int index) => chunks[index >> 15].Data.GetBlockId(index & 32767, BlockLayersAccess.Solid);
        static int Fluid(IServerChunk[] chunks, int index) => chunks[index >> 15].Data.GetFluid(index & 32767);

        static void Set(IServerChunk[] chunks, int index, int solid, int fluid)
        {
            var data = chunks[index >> 15].Data;
            data[index & 32767] = solid;
            data.SetFluid(index & 32767, fluid);
        }

        void Carve(IChunkColumnGenerateRequest request)
        {
            Interlocked.Increment(ref StatChunks);
            var caves = CavesOf(request.ChunkX, request.ChunkZ);
            if (caves.Cells.Length == 0) return;
            Interlocked.Increment(ref StatCarved);
            var chunks = request.Chunks;
            var mapChunk = chunks[0].MapChunk;
            ushort[] ground = mapChunk.WorldGenTerrainHeightMap, rain = mapChunk.RainHeightMap;
            var limit = DryLimit(chunks, ground, rain);
            var touched = new bool[Cs * Cs];
            int blocks = 0, water = 0;

            foreach (int cell in caves.Cells)
            {
                int index = ChunkCaves.IndexOf(cell), y = index / (Cs * Cs), column = index % (Cs * Cs);
                var what = ChunkCaves.CellOf(cell);
                if (what == CaveCell.SaltWater)
                {
                    // Open to the sea: only the rock goes.
                    if (Solid(chunks, index) == 0 && Fluid(chunks, index) != 0) continue;
                    Set(chunks, index, 0, gcfg.saltWaterBlockId);
                }
                else if (ChunkCaves.KindOf(cell) != CaveKind.SeaCave && y > limit[column]) continue;
                else if (what == CaveCell.Air)
                {
                    if (Solid(chunks, index) == 0 && Fluid(chunks, index) == 0) continue;
                    Set(chunks, index, 0, 0);
                }
                else if (y > ground[column]) continue;   // a river can't hang in the open air
                else if (what == CaveCell.Bank || what == CaveCell.Spring)
                {
                    if (what == CaveCell.Spring && FlowingRivers) Set(chunks, index, springId, 0);
                    else if (Solid(chunks, index) == 0) Set(chunks, index, gcfg.defaultRockId, 0);
                    continue;
                }
                else Set(chunks, index, 0, gcfg.waterBlockId);
                blocks++;
                if (what != CaveCell.Air) water++;
                if (y == ground[column]) touched[column] = true;
            }

            int sea = TerraGenConfig.seaLevel;
            for (int c = 0; c < touched.Length; c++)
            {
                if (!touched[c]) continue;
                int g = ground[c], old = g;
                while (g > 1 && Solid(chunks, g * Cs * Cs + c) == 0) g--;
                if (g == old) continue;
                int top = g;
                while (top < old && Fluid(chunks, (top + 1) * Cs * Cs + c) != 0) top++;
                rain[c] = (ushort)top;
                // Soil goes on what the height map calls ground. Below sea level the game would first fill the hole up again,
                // so there the map points at air, which makes it skip the column; Finish puts the true height back.
                ground[c] = (ushort)(g >= sea ? g : Math.Max(sea, top + 1));
            }
            Interlocked.Add(ref StatBlocks, blocks);
            Interlocked.Add(ref StatWater, water);
        }

        /// <summary>The highest block a dry cave may open in each column: well below any water on the surface there or close by.</summary>
        static int[] DryLimit(IServerChunk[] chunks, ushort[] ground, ushort[] rain)
        {
            var own = new int[Cs * Cs];
            bool any = false;
            for (int c = 0; c < own.Length; c++)
            {
                own[c] = int.MaxValue;
                int y = Math.Max(ground[c], rain[c]) + 1;
                if (y >= chunks.Length * Cs) continue;
                bool wet = Fluid(chunks, y * Cs * Cs + c) != 0;
                for (int k = 0; k < 2 && !wet; k++) wet = Fluid(chunks, --y * Cs * Cs + c) != 0;
                if (!wet) continue;
                while (y > 1 && Solid(chunks, y * Cs * Cs + c) == 0) y--;
                own[c] = y - Roof;
                any = true;
            }
            if (!any) return own;
            var result = (int[])own.Clone();
            for (int c = 0; c < own.Length; c++)
            {
                if (own[c] == int.MaxValue) continue;
                int cx = c % Cs, cz = c / Cs;
                for (int z = Math.Max(0, cz - 3); z <= Math.Min(Cs - 1, cz + 3); z++)
                    for (int x = Math.Max(0, cx - 3); x <= Math.Min(Cs - 1, cx + 3); x++)
                        result[z * Cs + x] = Math.Min(result[z * Cs + x], own[c]);
            }
            return result;
        }

        static readonly (int x, int y, int z)[] Around = { (1, 0, 0), (-1, 0, 0), (0, 0, 1), (0, 0, -1), (0, -1, 0), (0, 1, 0) };

        /// <summary>
        /// With the neighbours there: true heights, ice on the walls of ice caves, and rock wherever water
        /// would stand next to open air that isn't part of the same stream.
        /// </summary>
        void Finish(IChunkColumnGenerateRequest request)
        {
            var caves = CavesOf(request.ChunkX, request.ChunkZ);
            if (caves.Cells.Length == 0) return;
            var chunks = request.Chunks;
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs, height = chunks.Length * Cs, plugged = 0;
            var pos = new BlockPos(Dimensions.NormalWorld);
            if (blockAccessor is IWorldGenBlockAccessor w) w.BeginColumn();

            foreach (int cell in caves.Cells)
            {
                int index = ChunkCaves.IndexOf(cell), y = index / (Cs * Cs), lx = index % Cs, lz = index / Cs % Cs;
                var what = ChunkCaves.CellOf(cell);
                var kind = ChunkCaves.KindOf(cell);
                if (what == CaveCell.Bank || what == CaveCell.Spring || y >= height - 2) continue;
                int solid = Solid(chunks, index);
                if (solid != 0)
                {
                    // The game's salt domes fill whatever hollow they meet, and could cut a cave in two.
                    if (solid != haliteId || y > chunks[0].MapChunk.WorldGenTerrainHeightMap[index % (Cs * Cs)] - 12) continue;
                    Set(chunks, index, 0, what == CaveCell.Air ? 0 : what == CaveCell.SaltWater ? gcfg.saltWaterBlockId : gcfg.waterBlockId);
                }
                int fluid = Fluid(chunks, index);

                if (what == CaveCell.Air)
                {
                    if (kind == CaveKind.IceCave) Freeze(chunks, x0, z0, lx, y, lz);
                    // Only the edge of the chunk can touch water the first pass couldn't see.
                    if (fluid != 0 || kind == CaveKind.SeaCave || (lx != 0 && lz != 0 && lx != Cs - 1 && lz != Cs - 1)) continue;
                    foreach (var (dx, dy, dz) in Around)
                    {
                        int nx = lx + dx, nz = lz + dz;
                        if (dy != 0 || (nx >= 0 && nz >= 0 && nx < Cs && nz < Cs)) continue;
                        pos.Set(x0 + nx, y, z0 + nz);
                        if (blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0 || PlannedAt(x0 + nx, y, z0 + nz) != 0) continue;
                        Set(chunks, index, HostRock(chunks, index), 0);
                        plugged++;
                        break;
                    }
                    continue;
                }

                if (fluid != gcfg.waterBlockId && fluid != gcfg.saltWaterBlockId) continue;
                foreach (var (dx, dy, dz) in Around)
                {
                    if (dy > 0) continue;
                    int nx = x0 + lx + dx, nz = z0 + lz + dz;
                    pos.Set(nx, y + dy, nz);
                    if (blockAccessor.GetBlock(pos, BlockLayersAccess.Solid).Id != 0 || blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) continue;
                    // A stream may fall into its own lower reach.
                    if (what == CaveCell.Stream && PlannedAt(nx, y + dy, nz) is int there && there != 0 && ChunkCaves.KindOf(there) == kind) continue;
                    blockAccessor.SetBlock(HostRock(chunks, index), pos);
                    plugged++;
                }
            }

            var mapChunk = chunks[0].MapChunk;
            ushort[] ground = mapChunk.WorldGenTerrainHeightMap;
            for (int c = 0; c < ground.Length; c++)
            {
                int g = ground[c];
                if (g > TerraGenConfig.seaLevel + 1 || g >= height || Solid(chunks, g * Cs * Cs + c) != 0) continue;
                if (caves.At(g * Cs * Cs + c) == 0 && caves.At((g - 1) * Cs * Cs + c) == 0) continue;
                while (g > 1 && Solid(chunks, g * Cs * Cs + c) == 0) g--;
                ground[c] = (ushort)g;
            }
            Interlocked.Add(ref StatSealed, plugged);
        }

        /// <summary>
        /// Real river water. Comes after the game's ponds, which fill whole hollows with still water, streams included, and
        /// may stand a layer higher than the lake a river ends in; the river would then run on across that layer.
        /// </summary>
        void Flow(IChunkColumnGenerateRequest request)
        {
            if (!FlowingRivers) return;
            var chunks = request.Chunks;
            var caves = CavesOf(request.ChunkX, request.ChunkZ);
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var pos = new BlockPos(Dimensions.NormalWorld);
            if (blockAccessor is IWorldGenBlockAccessor w) w.BeginColumn();
            foreach (int cell in caves.Cells)
            {
                var what = ChunkCaves.CellOf(cell);
                int index = ChunkCaves.IndexOf(cell), y = index / (Cs * Cs), x = x0 + index % Cs, z = z0 + index / Cs % Cs;
                if (ChunkCaves.KindOf(cell) != CaveKind.River || y >= chunks.Length * Cs - 2 || Solid(chunks, index) != 0) continue;
                int fluid = Fluid(chunks, index);
                if (fluid != gcfg.waterBlockId && fluid != gcfg.lakeIceBlockId) continue;

                if (what == CaveCell.Stream && caves.StreamKind.TryGetValue(index, out byte flow)) chunks[index >> 15].Data.SetFluid(index & 32767, streamIds[flow]);
                if (what != CaveCell.Air) continue;

                // Pond water: out with it, and shut the cave off from the rest of the pond.
                Set(chunks, index, 0, 0);
                foreach (var (dx, dy, dz) in Around)
                {
                    if (dy < 0) continue;
                    pos.Set(x + dx, y + dy, z + dz);
                    if (blockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0 || PlannedAt(x + dx, y + dy, z + dz) != 0) continue;
                    Set(chunks, index, HostRock(chunks, index), 0);
                    break;
                }
            }
        }

        int PlannedAt(int x, int y, int z) => CavesOf(x / Cs, z / Cs).At(ChunkCaves.Index(x % Cs, y, z % Cs));

        /// <summary>The kind of rock around here.</summary>
        int HostRock(IServerChunk[] chunks, int index)
        {
            for (int k = 1; k < 24; k++)
                foreach (int i in new[] { index - k * Cs * Cs, index + k * Cs * Cs })
                {
                    if (i < 0 || i >> 15 >= chunks.Length) continue;
                    int id = Solid(chunks, i);
                    if (id != 0 && isRock[id]) return id;
                }
            return gcfg.defaultRockId;
        }

        /// <summary>Turns the rock around an open block to glacier ice, one or two blocks deep.</summary>
        void Freeze(IServerChunk[] chunks, int x0, int z0, int lx, int y, int lz)
        {
            if (iceId == 0 || packedIceId == 0) return;
            foreach (var (dx, dy, dz) in Around)
                for (int k = 1; k <= 2; k++)
                {
                    int nx = lx + dx * k, nz = lz + dz * k, ny = y + dy * k;
                    if (nx < 0 || nz < 0 || nx >= Cs || nz >= Cs) break;
                    int i = ChunkCaves.Index(nx, ny, nz), id = Solid(chunks, i);
                    if (id == 0 || !isRock[id]) break;
                    double n = wallNoise.Noise(x0 + nx, ny * 2.0 + 900, z0 + nz);
                    if (k == 2 && n < 0.45) break;
                    chunks[i >> 15].Data[i & 32767] = k == 1 && n > 0.52 ? iceId : packedIceId;
                }
        }
    }
}

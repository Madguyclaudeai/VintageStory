using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace SmoothTerrain.Worldgen
{
    /// <summary>Writes down the finished ground of a new chunk, before any chunk next to it is reshaped.</summary>
    public class GroundNotes : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        /// <summary>After everything that makes ground.</summary>
        public override double ExecuteOrder() => 100;

        public override void StartServerSide(ICoreServerAPI api)
        {
            var shaping = api.ModLoader.GetModSystem<ShapeWorldgen>();
            api.Event.ChunkColumnGeneration(shaping.Note, EnumWorldGenPass.Terrain, "standard");
        }
    }

    /// <summary>
    /// Moves the ground of new chunks to the shape that LandShaper asks for. Runs before ores, ponds, structures and
    /// plants, so they all come to stand on the new ground.
    /// </summary>
    public class ShapeWorldgen : ModSystem
    {
        private const string NoteKey = "smoothterrain:ground", TargetKey = "smoothterrain:target";
        private const ushort FixedBit = 0x8000;
        /// <summary>A target for a column that kept its height. The layers find their own way there.</summary>
        public const short NoTarget = short.MinValue;
        private const int DeepestSoil = 8;

        private ICoreServerAPI api;
        private SmoothWorldgen smoothing;
        private IWorldGenBlockAccessor accessor;
        [ThreadStatic] private static LandShaper shaper;
        private long ticks;
        private int columns;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        /// <summary>After the game has removed floating bits of land, at 0.01.</summary>
        public override double ExecuteOrder() => 0.02;

        public (double ms, int columns) Cost => (columns == 0 ? 0 : ticks * 1000.0 / Stopwatch.Frequency / columns, columns);

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            smoothing = api.ModLoader.GetModSystem<SmoothWorldgen>();
            api.Event.GetWorldgenBlockAccessor(provider => accessor = provider.GetBlockAccessor(true));
            api.Event.InitWorldGenerator(smoothing.EnsureBlocks, "standard");
            api.Event.ChunkColumnGeneration(Reshape, EnumWorldGenPass.TerrainFeatures, "standard");
        }

        /// <summary>The wanted height of each column's surface in eighths of a block, or null for land made without this step.</summary>
        public static short[] Targets(IMapChunk map) => map.GetModdata<short[]>(TargetKey);

        public void Note(IChunkColumnGenerateRequest request)
        {
            if (!smoothing.Config.ReshapeSlopes) return;
            var map = request.Chunks[0].MapChunk;
            var notes = new ushort[1024];
            for (int i = 0; i < 1024; i++)
            {
                int h = GroundAt(request.Chunks, map, i);
                notes[i] = (ushort)(h | (MustStay(request.Chunks, i, h) ? FixedBit : 0));
            }
            map.SetModdata(NoteKey, notes);
            // Without this the notes are lost when the game stops before the chunk is finished.
            map.MarkDirty();
        }

        private static int Solid(IServerChunk[] chunks, int i, int y) => chunks[y >> 5].Data.GetBlockId((y & 31) * 1024 + i, BlockLayersAccess.Solid);
        private static int Fluid(IServerChunk[] chunks, int i, int y) => chunks[y >> 5].Data.GetFluid((y & 31) * 1024 + i);

        private int GroundAt(IServerChunk[] chunks, IMapChunk map, int i)
        {
            var ground = smoothing.Blocks.Ground;
            int limit = chunks.Length * 32 - 2, y = Math.Min(map.WorldGenTerrainHeightMap[i], limit);
            while (y < limit && ground[Solid(chunks, i, y + 1)]) y++;
            while (y > 0 && !ground[Solid(chunks, i, y)]) y--;
            return y;
        }

        /// <summary>Water, land under the sea, and ground that isn't rock or loose earth, such as ice.</summary>
        private bool MustStay(IServerChunk[] chunks, int i, int h)
        {
            if (h < api.World.SeaLevel - 1 || h < DeepestSoil + 2) return true;
            int top = Solid(chunks, i, h);
            return Fluid(chunks, i, h) != 0 || Fluid(chunks, i, h + 1) != 0 || smoothing.Blocks.Layers[top] == null && !smoothing.Blocks.IsRock[top];
        }

        private void Reshape(IChunkColumnGenerateRequest request)
        {
            var map = request.Chunks[0].MapChunk;
            if (!smoothing.Config.ReshapeSlopes || map.GetModdata<ushort[]>(NoteKey) == null) return;
            long start = Stopwatch.GetTimestamp();
            var land = shaper = shaper ?? new LandShaper();
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var beside = dx == 0 && dz == 0 ? map : accessor.GetMapChunk(request.ChunkX + dx, request.ChunkZ + dz);
                    var notes = beside?.GetModdata<ushort[]>(NoteKey);
                    // Land from before this step stays as it is, and the new land runs up to it.
                    var old = notes == null ? beside?.WorldGenTerrainHeightMap : null;
                    if (notes == null && old == null) return;
                    for (int i = 0; i < 1024; i++)
                    {
                        int at = LandShaper.Index(dx * 32 + i % 32, dz * 32 + i / 32);
                        land.Heights[at] = (notes != null ? notes[i] & ~FixedBit : old[i]) + 1;
                        land.Fixed[at] = notes == null || (notes[i] & FixedBit) != 0;
                    }
                }
            // Chunks that come back from the save halfway through are still packed, and read as air.
            foreach (var chunk in request.Chunks) chunk.Unpack();
            FixWhatStands(request, land);
            land.Shape();

            var targets = new short[1024];
            for (int i = 0; i < 1024; i++)
            {
                int at = LandShaper.Index(i % 32, i / 32);
                int eighths = (int)Math.Round(land.Result[at] * 8);
                // 1 to 4 eighths lie on the block below, 5 to 7 are cut from a block of their own.
                int top = (eighths + 3 >> 3) - 1, h = (int)land.Heights[at] - 1;
                targets[i] = land.Freedom[at] < 0.5f ? NoTarget : (short)eighths;
                if (land.Fixed[at]) continue;
                bool face = land.AtCliff(i % 32, i / 32) && InFace(land, i % 32, i / 32);
                if (top == h && !face) continue;
                if (!Move(request.Chunks, map, i, h, top, face)) targets[i] = NoTarget;
            }
            map.SetModdata(TargetKey, targets);
            map.MarkDirty();
            Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - start);
            Interlocked.Increment(ref columns);
        }

        /// <summary>
        /// Chunks next to this one may be further on, and may have put a pond or a building across the border. The ground
        /// under those stays as they found it.
        /// </summary>
        private void FixWhatStands(IChunkColumnGenerateRequest request, LandShaper land)
        {
            const int reach = 12;
            for (int dz = -1; dz <= 1; dz++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    var map = dx == 0 && dz == 0 ? request.Chunks[0].MapChunk : accessor.GetMapChunk(request.ChunkX + dx, request.ChunkZ + dz);
                    var structures = SmoothWorldgen.StructureTest(map?.MapRegion, request.ChunkX + dx, request.ChunkZ + dz);
                    int x0 = Math.Max(0, -reach - dx * 32), x1 = Math.Min(32, 32 + reach - dx * 32);
                    int z0 = Math.Max(0, -reach - dz * 32), z1 = Math.Min(32, 32 + reach - dz * 32);
                    var chunks = new Dictionary<int, IWorldChunk>();
                    for (int z = z0; z < z1; z++)
                        for (int x = x0; x < x1; x++)
                        {
                            int at = LandShaper.Index(dx * 32 + x, dz * 32 + z);
                            if (land.Fixed[at]) continue;
                            // Water stands on the ground, and the rain map of a pond is its surface.
                            int y = map.RainHeightMap[z * 32 + x], cy = y >> 5;
                            if (!chunks.TryGetValue(cy, out var chunk))
                            {
                                chunks[cy] = chunk = dx == 0 && dz == 0 ? request.Chunks[cy] : accessor.GetChunk(request.ChunkX + dx, cy, request.ChunkZ + dz);
                                if (dx != 0 || dz != 0) chunk?.Unpack_ReadOnly();
                            }
                            land.Fixed[at] = chunk != null && chunk.Data.GetFluid(((y & 31) * 32 + z) * 32 + x) != 0
                                || structures != null && structures(x, (int)land.Heights[at], z);
                        }
                }
        }

        /// <summary>Whether a column is part of a wall: ground well above and well below it within two blocks.</summary>
        private static bool InFace(LandShaper land, int x, int z)
        {
            float height = land.Result[LandShaper.Index(x, z)], above = height, below = height;
            for (int dz = -2; dz <= 2; dz++)
                for (int dx = -2; dx <= 2; dx++)
                {
                    float other = land.Result[LandShaper.Index(x + dx, z + dz)];
                    above = Math.Max(above, other);
                    below = Math.Min(below, other);
                }
            return above - height > 3 && height - below > 3;
        }

        /// <summary>Moves the top of a column with its soil, or strips the soil from a wall. Returns false if it had to stay.</summary>
        private bool Move(IServerChunk[] chunks, IMapChunk map, int i, int from, int to, bool face)
        {
            var blocks = smoothing.Blocks;
            int limit = chunks.Length * 32 - 4;
            if (to > limit) return false;
            if (to < 2 || from + 1 > limit || !blocks.Ground[Solid(chunks, i, from)]) return false;
            // The game has already sown its grass. It goes along, except on a bare wall.
            int plant = Solid(chunks, i, from + 1);

            int soil = 0;
            while (soil < DeepestSoil && !blocks.IsRock[Solid(chunks, i, from - soil)]) soil++;
            // The ground may hold ore, but what fills it up is plain rock.
            int rock = 0;
            for (int d = soil; d < soil + 20 && d < from && rock == 0; d++)
                if (blocks.Pieces[Solid(chunks, i, from - d)] != null) rock = Solid(chunks, i, from - d);
            if (rock == 0) return false;
            // Underground water would run out. Caves may open up.
            for (int y = from; y >= to - soil - 1 && y > 0; y--)
                if (Fluid(chunks, i, y) != 0) return false;

            var layers = new int[soil];
            for (int d = 0; d < soil; d++) layers[d] = face ? rock : Solid(chunks, i, from - d);
            for (int y = from - soil + 1; y <= to - soil; y++) Set(chunks, i, y, rock);
            for (int d = 0; d < soil; d++) Set(chunks, i, to - d, layers[d]);
            for (int y = to + 1; y <= from + 1; y++) Set(chunks, i, y, 0);
            if (!face) Set(chunks, i, to + 1, plant);

            map.WorldGenTerrainHeightMap[i] = (ushort)to;
            if (map.RainHeightMap[i] == from || map.RainHeightMap[i] < to) map.RainHeightMap[i] = (ushort)to;
            if (map.YMax < to + 1) map.YMax = (ushort)(to + 1);
            return true;
        }

        private static void Set(IServerChunk[] chunks, int i, int y, int id) => chunks[y >> 5].Data[(y & 31) * 1024 + i] = id;
    }
}

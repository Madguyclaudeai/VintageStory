using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using SmoothTerrain.Blocks;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace SmoothTerrain.Worldgen
{
    /// <summary>
    /// Smooths new chunks. Runs once all eight neighbours have their trees and plants, and before the game lays its first
    /// snow at order 0, so nothing is placed on the ground afterwards that would have to move.
    /// </summary>
    public class SmoothWorldgen : ModSystem
    {
        private ICoreServerAPI api;
        private IWorldGenBlockAccessor accessor;
        private Smoother smoother;
        private long ticks;
        private int columns;

        public SmoothTerrainConfig Config { get; private set; }
        public LandBlocks Blocks { get; private set; }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => -0.1;

        /// <summary>Average milliseconds per chunk column, and how many there were.</summary>
        public (double ms, int columns) Cost => (columns == 0 ? 0 : ticks * 1000.0 / Stopwatch.Frequency / columns, columns);

        public override void StartServerSide(ICoreServerAPI api)
        {
            this.api = api;
            Config = LoadConfig();
            api.Event.GetWorldgenBlockAccessor(provider => accessor = provider.GetBlockAccessor(true));
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.ChunkColumnGeneration(Generate, EnumWorldGenPass.NeighbourSunLightFlood, "standard");
            new SmoothCommands(api, this);
        }

        private SmoothTerrainConfig LoadConfig()
        {
            const string file = "smoothterrain.json";
            SmoothTerrainConfig config = null;
            try
            {
                config = api.LoadModConfig<SmoothTerrainConfig>(file);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read ModConfig/{0}, using the defaults: {1}", file, e.Message);
                return new SmoothTerrainConfig();
            }
            config = config ?? new SmoothTerrainConfig();
            api.StoreModConfig(config, file);
            return config;
        }

        private void Init()
        {
            EnsureBlocks();
            smoother = new Smoother(Blocks, Config);
        }

        public void EnsureBlocks()
        {
            if (Blocks == null) Blocks = new LandBlocks(api.World);
        }

        private void Generate(IChunkColumnGenerateRequest request)
        {
            long start = Stopwatch.GetTimestamp();
            var land = new ChunkWindow(accessor, request.ChunkX, request.ChunkZ, request.Chunks);
            if (!land.Complete) return;
            var rain = land.Map.RainHeightMap;
            var terrain = land.Map.WorldGenTerrainHeightMap;
            foreach (var chunk in request.Chunks) chunk.Unpack();
            ChunkWindow.MarkCut(land.Map);
            smoother.Smooth(land, StructureTest(land.Map.MapRegion, request.ChunkX, request.ChunkZ), (x, y, z, id) =>
            {
                request.Chunks[y / 32].Data[((y & 31) * 32 + z) * 32 + x] = id;
                int i = z * 32 + x;
                if (LayerTable.Height(id) > 0)
                {
                    if (rain[i] < y) rain[i] = (ushort)y;
                    if (terrain[i] < y) terrain[i] = (ushort)y;
                }
                else if (rain[i] == y - 1 && LayerTable.Rides(id) && !api.World.Blocks[id].RainPermeable) rain[i] = (ushort)y;
            });
            Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - start);
            Interlocked.Increment(ref columns);
        }

        /// <summary>Tells which columns hold a structure that reaches the surface.</summary>
        public static System.Func<int, int, int, bool> StructureTest(IMapRegion region, int chunkX, int chunkZ)
        {
            List<Cuboidi> near = null;
            int x0 = chunkX * 32, z0 = chunkZ * 32;
            if (region?.GeneratedStructures != null)
                foreach (var structure in region.GeneratedStructures.ToArray())
                {
                    var box = structure?.Location;
                    if (box == null || box.X2 < x0 - 1 || box.X1 > x0 + 32 || box.Z2 < z0 - 1 || box.Z1 > z0 + 32) continue;
                    (near = near ?? new List<Cuboidi>()).Add(box);
                }
            if (near == null) return null;
            return (x, y, z) =>
            {
                x += x0;
                z += z0;
                foreach (var box in near)
                    if (x >= box.X1 - 1 && x <= box.X2 && z >= box.Z1 - 1 && z <= box.Z2 && y >= box.Y1 - 2 && y <= box.Y2 + 1) return true;
                return false;
            };
        }
    }
}

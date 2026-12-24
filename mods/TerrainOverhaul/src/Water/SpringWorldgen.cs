using System;
using System.Threading;
using TerrainOverhaul.Valleys;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.ServerMods.NoObf;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// Digs the springs and their brooks into new chunks, after River Currents (0.05) has dug its rivers, so that a brook
    /// fits the finished banks, and before the rock layers (0.1).
    /// </summary>
    public class SpringWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        /// <summary>Where the ground differs from the plan by more than this, the brook leaves it alone.</summary>
        const int MostChange = 4;

        ICoreServerAPI sapi;
        ValleyWorldgen gen;
        int rockId, waterId;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.06;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ValleyWorldgen>();
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            if (gen.Springs == null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { Generate(request); }
            catch (Exception e) { sapi.Logger.Error("[terrainoverhaul] Springs failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e); }
            Interlocked.Add(ref gen.StatMs, watch.ElapsedMilliseconds);
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        void Generate(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var springs = gen.Springs.Collect(x0, z0, x0 + Cs - 1, z0 + Cs - 1);
            if (springs.Count == 0) return;
            if (waterId == 0)
            {
                var blocks = GlobalConfig.GetInstance(sapi);
                rockId = blocks.defaultRockId;
                waterId = blocks.waterBlockId;
            }
            var chunks = request.Chunks;
            var map = chunks[0].MapChunk;
            ushort[] terrainH = map.WorldGenTerrainHeightMap, rainH = map.RainHeightMap;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    bool wet = Springs.At(springs, x0 + lx, z0 + lz, out int water, out int depth, out int rim);
                    if (!wet && rim == 0) continue;
                    int at = lz * Cs + lx, ground = terrainH[at];
                    // A river or lake is here already.
                    if (rainH[at] > ground || chunks[(ground + 1) / Cs].Data.GetFluid(Index(lx, ground + 1, lz)) != 0) continue;
                    int target = wet ? water - depth : Math.Max(ground, rim);
                    if (Math.Abs(target - ground) > MostChange) continue;
                    for (int y = Math.Min(ground, target); y <= Math.Max(ground, target); y++) chunks[y / Cs].Data[Index(lx, y, lz)] = y <= target ? rockId : 0;
                    if (wet)
                        for (int y = target + 1; y <= water; y++) chunks[y / Cs].Data.SetFluid(Index(lx, y, lz), waterId);
                    terrainH[at] = (ushort)target;
                    rainH[at] = (ushort)(wet ? water : target);
                    map.YMax = Math.Max(map.YMax, rainH[at]);
                }
        }
    }
}

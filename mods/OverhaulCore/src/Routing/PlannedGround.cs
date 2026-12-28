using System;
using System.Diagnostics;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// The ground of each new chunk between whole blocks, for mods that lay thin layers. Written right after GenTerra from
    /// the game's own land. A mod that then shapes the land reads it, changes it and writes it back, at a later order in the
    /// Terrain pass. It is only a plan: caves, river beds and buildings can still change the ground, so compare it with the
    /// blocks before using it. Nothing is worked out or stored unless a mod asks for it.
    /// </summary>
    public class PlannedGround : ModSystem
    {
        /// <summary>
        /// Map chunk data: 1024 little-endian ushorts, z * 32 + x. The height of the top block in 64ths of a block, where the
        /// nearest whole number is the top block itself. 0 where it isn't known.
        /// </summary>
        public const string Key = "overhaulcore:plannedground";
        const int Count = 1024, Parts = 64;

        ICoreServerAPI sapi;
        ExactTerrain exact;
        long ticks;
        int chunks, failed;

        /// <summary>Set in StartServerSide by a mod that reads the plan. Smooth Terrain, which doesn't need this library, counts too.</summary>
        public bool Wanted;

        /// <summary>Average milliseconds per chunk column, and how many there were.</summary>
        public (double ms, int chunks) Cost => (chunks == 0 ? 0 : ticks * 1000.0 / Stopwatch.Frequency / chunks, chunks);

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After GenTerra (0), before Terrain Overhaul (0.02).
        public override double ExecuteOrder() => 0.01;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            if (api.ModLoader.IsModEnabled("smoothterrain")) Wanted = true;
            api.Event.InitWorldGenerator(() => exact = new ExactTerrain(api, api.ModLoader.GetModSystem<GenMaps>()), "standard");
            api.Event.ChunkColumnGeneration(Generate, EnumWorldGenPass.Terrain, "standard");
        }

        public override void Dispose()
        {
            if (chunks > 0) sapi.Logger.Debug("[overhaulcore] Fine ground: {0:0.00} ms per chunk column over {1}, {2} failed.", Cost.ms, chunks, failed);
        }

        void Generate(IChunkColumnGenerateRequest request)
        {
            var terrain = exact;
            if (!Wanted || terrain == null || !terrain.Ready) return;
            long start = Stopwatch.GetTimestamp();
            try
            {
                var map = request.Chunks[0].MapChunk;
                Write(map, terrain.FineHeights(request.ChunkX, request.ChunkZ, map.WorldGenTerrainHeightMap));
            }
            catch (Exception e)
            {
                if (Interlocked.Increment(ref failed) == 1)
                    sapi.Logger.Error("[overhaulcore] Could not work out the fine ground of chunk {0},{1}. Later failures aren't logged. {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref ticks, Stopwatch.GetTimestamp() - start);
            Interlocked.Increment(ref chunks);
        }

        /// <summary>The planned height of each column, NaN where it isn't known. Null if the chunk has no plan.</summary>
        public static float[] Read(IMapChunk map)
        {
            var data = map.GetModdata(Key);
            if (data == null || data.Length != Count * 2) return null;
            var heights = new float[Count];
            for (int i = 0; i < Count; i++)
            {
                int parts = data[2 * i] | data[2 * i + 1] << 8;
                heights[i] = parts == 0 ? float.NaN : parts / (float)Parts;
            }
            return heights;
        }

        public static void Write(IMapChunk map, float[] heights)
        {
            var data = new byte[Count * 2];
            for (int i = 0; i < Count; i++)
            {
                int parts = float.IsNaN(heights[i]) ? 0 : Math.Clamp((int)Math.Round(heights[i] * Parts), 0, ushort.MaxValue);
                data[2 * i] = (byte)parts;
                data[2 * i + 1] = (byte)(parts >> 8);
            }
            map.SetModdata(Key, data);
            map.MarkDirty();
        }
    }
}

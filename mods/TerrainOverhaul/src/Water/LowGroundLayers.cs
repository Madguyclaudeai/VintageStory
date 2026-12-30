using OverhaulCore.Routing;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using TerrainOverhaul.Valleys;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TerrainOverhaul.Water
{
    /// <summary>
    /// Where rainfall is under 50%, the game's block layer step (Terrain pass, order 0.4) raises inland ground below sea
    /// level by up to 20 blocks. That would fill dry basins and river lakes with rock. These two steps note the ground
    /// just before it and put it back just after, keeping the soil, sand and grass the step laid.
    /// </summary>
    public class LowGroundLayers : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        struct Column
        {
            public int MapIndex, Ground;
            /// <summary>Fluids from just above the ground up to sea level; null for dry ground.</summary>
            public int[] Fluids;
        }

        readonly ConcurrentDictionary<long, List<Column>> noted = new ConcurrentDictionary<long, List<Column>>(PlaceKeys.Comparer);
        ICoreServerAPI sapi;
        ValleyWorldgen gen;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After every other terrain step, just before the block layers (0.4).
        public override double ExecuteOrder() => 0.399;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ValleyWorldgen>();
            api.Event.ChunkColumnGeneration(Note, EnumWorldGenPass.Terrain, "standard");
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        void Note(IChunkColumnGenerateRequest request)
        {
            var hydro = gen.Hydro;
            if (hydro == null) return;
            var chunks = request.Chunks;
            var terrainH = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            var exact = gen.Routing.Terrain.Exact;
            int sea = gen.Routing.Terrain.SeaLevel;
            List<Column> list = null;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int at = lz * Cs + lx, ground = terrainH[at];
                    if (ground >= sea - 1) continue;
                    if (chunks[ground / Cs].Data.GetBlockId(Index(lx, ground, lz), BlockLayersAccess.Solid) == 0) continue;   // the game skips these
                    if (exact.Oceanicity(request.ChunkX * Cs + lx, request.ChunkZ * Cs + lz) > 1) continue;   // the sea is left to the game
                    var column = new Column { MapIndex = at, Ground = ground };
                    if (chunks[(ground + 1) / Cs].Data.GetFluid(Index(lx, ground + 1, lz)) != 0)
                    {
                        column.Fluids = new int[sea - 1 - ground];
                        for (int k = 0; k < column.Fluids.Length; k++)
                            column.Fluids[k] = chunks[(ground + 1 + k) / Cs].Data.GetFluid(Index(lx, ground + 1 + k, lz));
                    }
                    (list ??= new List<Column>()).Add(column);
                }
            if (list != null) noted[((long)request.ChunkX << 32) ^ (uint)request.ChunkZ] = list;
        }

        internal void Restore(IChunkColumnGenerateRequest request)
        {
            if (!noted.TryRemove(((long)request.ChunkX << 32) ^ (uint)request.ChunkZ, out var list)) return;
            var chunks = request.Chunks;
            var terrainH = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            foreach (var c in list)
            {
                int lx = c.MapIndex % Cs, lz = c.MapIndex / Cs, raised = terrainH[c.MapIndex];
                if (raised <= c.Ground) continue;
                if (c.Fluids != null)
                {
                    // The lake bed was laid on top of the raised rock: move it down to the real bed.
                    for (int k = 0; k < 4 && c.Ground - k > 0; k++)
                        chunks[(c.Ground - k) / Cs].Data.SetBlockUnsafe(Index(lx, c.Ground - k, lz),
                            chunks[(raised - k) / Cs].Data.GetBlockIdUnsafe(Index(lx, raised - k, lz)));
                }
                for (int y = c.Ground + 1; y <= raised; y++)
                {
                    var data = chunks[y / Cs].Data;
                    int idx = Index(lx, y, lz);
                    // In dry ground the soil is already at the right height with rock heaped on it, and grass may stand on it.
                    if (c.Fluids != null || sapi.World.Blocks[data.GetBlockIdUnsafe(idx)].BlockMaterial == EnumBlockMaterial.Stone) data.SetBlockUnsafe(idx, 0);
                    if (c.Fluids != null && y - c.Ground - 1 < c.Fluids.Length) data.SetFluid(idx, c.Fluids[y - c.Ground - 1]);
                }
                terrainH[c.MapIndex] = (ushort)c.Ground;
            }
        }
    }

    /// <summary>The second half of <see cref="LowGroundLayers"/>, right after the block layers.</summary>
    public class LowGroundRestore : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.401;

        public override void StartServerSide(ICoreServerAPI api)
        {
            var layers = api.ModLoader.GetModSystem<LowGroundLayers>();
            api.Event.ChunkColumnGeneration(layers.Restore, EnumWorldGenPass.Terrain, "standard");
        }
    }
}

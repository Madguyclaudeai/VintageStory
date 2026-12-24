using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Colours badlands: their ridges are made of thin beds of claystone, sandstone and shale instead of the rock below.
    /// Only common rock is used, so badlands don't give away anything rare.
    /// </summary>
    public class BadlandLayers : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        ICoreServerAPI sapi;
        LandSystem land;
        int[] rocks;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After the rock layers (0.1), before caves (0.3).
        public override double ExecuteOrder() => 0.15;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            land = api.ModLoader.GetModSystem<LandSystem>();
            api.Event.ChunkColumnGeneration(request => Paint(request, false), EnumWorldGenPass.Terrain, "standard");
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        /// <param name="bare">
        /// False: swap the rock. True, after the block layers: also take off the soil, sand and grass they laid on the slopes.
        /// </param>
        internal void Paint(IChunkColumnGenerateRequest request, bool bare)
        {
            var field = land.Badlands;
            if (field == null) return;
            rocks ??= new[] { Rock("claystone"), Rock("sandstone"), Rock("shale") };
            if (rocks[0] == 0 || rocks[1] == 0 || rocks[2] == 0) return;

            var chunks = request.Chunks;
            var terrainH = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            var blocks = sapi.World.Blocks;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz;
                    float rise = field.Rise(x, z, out bool cap);
                    if (rise < 2 || bare && cap) continue;
                    int top = terrainH[lz * Cs + lx], down = (int)rise + 2;
                    if (bare)
                    {
                        down = 5;
                        var above = chunks[(top + 1) / Cs].Data;
                        int at = Index(lx, top + 1, lz);
                        if (blocks[above.GetBlockIdUnsafe(at)].BlockMaterial == EnumBlockMaterial.Plant) above.SetBlockUnsafe(at, 0);
                    }
                    for (int y = top; y > top - down && y > 1; y--)
                    {
                        var data = chunks[y / Cs].Data;
                        int at = Index(lx, y, lz);
                        var kind = blocks[data.GetBlockIdUnsafe(at)].BlockMaterial;
                        if (kind == EnumBlockMaterial.Stone ? !bare : bare && (kind == EnumBlockMaterial.Soil || kind == EnumBlockMaterial.Sand || kind == EnumBlockMaterial.Gravel))
                            data.SetBlockUnsafe(at, rocks[field.Bed(x, y, z)]);
                    }
                }
        }

        int Rock(string name) => sapi.World.GetBlock(new AssetLocation("game", "rock-" + name))?.Id ?? 0;
    }

    /// <summary>The second half of <see cref="BadlandLayers"/>, after the block layers (0.4) and our low ground (0.401).</summary>
    public class BadlandBare : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.402;

        public override void StartServerSide(ICoreServerAPI api)
        {
            var layers = api.ModLoader.GetModSystem<BadlandLayers>();
            api.Event.ChunkColumnGeneration(request => layers.Paint(request, true), EnumWorldGenPass.Terrain, "standard");
        }
    }
}

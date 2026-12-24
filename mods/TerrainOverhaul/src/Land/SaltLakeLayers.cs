using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Server;
using Vintagestory.ServerMods.NoObf;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Lays the salt crust round salt lakes, one block of halite thick, and turns fresh water the game left in their basin to
    /// salt water. After the block layers (0.4), our low ground (0.401) and the badlands (0.402).
    /// </summary>
    public class SaltLakeLayers : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        ICoreServerAPI sapi;
        LandSystem land;
        int salt, fresh, saline;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.403;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            land = api.ModLoader.GetModSystem<LandSystem>();
            api.Event.ChunkColumnGeneration(Lay, EnumWorldGenPass.Terrain, "standard");
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        void Lay(IChunkColumnGenerateRequest request)
        {
            var field = land.SaltLakes;
            if (field == null) return;
            if (saline == 0)
            {
                var blocks = GlobalConfig.GetInstance(sapi);
                fresh = blocks.waterBlockId;
                salt = sapi.World.GetBlock(new AssetLocation("game", "rock-halite"))?.Id ?? 0;
                saline = blocks.saltWaterBlockId;
            }
            var chunks = request.Chunks;
            var terrainH = chunks[0].MapChunk.WorldGenTerrainHeightMap;
            int sea = sapi.World.SeaLevel;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz, top = terrainH[lz * Cs + lx];
                    if (top > sea + 3 || !field.IsSalty(x, z)) continue;
                    for (int y = top + 1; y < sea; y++)
                    {
                        var data = chunks[y / Cs].Data;
                        if (data.GetFluid(Index(lx, y, lz)) == fresh) data.SetFluid(Index(lx, y, lz), saline);
                    }
                    // Deep water keeps its bed.
                    if (salt == 0 || top < sea - 4 || !field.IsCrust(x, z)) continue;
                    var above = chunks[(top + 1) / Cs].Data;
                    int at = Index(lx, top + 1, lz);
                    int plant = above.GetBlockIdUnsafe(at);
                    if (plant != 0 && sapi.World.Blocks[plant].BlockMaterial == EnumBlockMaterial.Plant) above.SetBlockUnsafe(at, 0);
                    int fluid = above.GetFluid(at);
                    if (fluid != 0 && fluid != saline) continue;   // a river's bed
                    if (chunks[top / Cs].Data.GetBlockId(Index(lx, top, lz), BlockLayersAccess.Solid) != 0) chunks[top / Cs].Data.SetBlockUnsafe(Index(lx, top, lz), salt);
                }
        }
    }
}

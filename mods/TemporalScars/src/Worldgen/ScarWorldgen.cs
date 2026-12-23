using System;
using System.Collections.Generic;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TemporalScars.Worldgen
{
    /// <summary>
    /// Rusts the ground of a scar, kills its plants, and scatters its materials. Runs right after the game's plants and trees,
    /// when the eight chunks around can still be changed too.
    /// </summary>
    public class ScarWorldgen : ModSystem
    {
        private const int Cs = GlobalConstants.ChunkSize;
        /// <summary>How far a tree can hang over a chunk's edge.</summary>
        private const int Overhang = 13;
        private const int TallestTree = 40;

        private ICoreServerAPI sapi;
        private ScarSystem scars;
        private IBlockAccessor blocks;
        private BlockTypes types;
        private HeartBuilder heartBuilder;

        public int StatErrors;
        public string LastError;

        /// <summary>The blocks world generation places, and what it may replace.</summary>
        public class BlockTypes
        {
            public int Soil, Tuft, Relic, Crystal, Drop, Wreck, Plating, Heart, CrystalBlock;
            public int[] Shards;
            public bool[] IsPlant, IsSoil, IsLog, IsLoose;

            public BlockTypes(ICoreServerAPI api)
            {
                int Id(string code) => api.World.GetBlock(new AssetLocation(code))?.Id ?? throw new InvalidOperationException("Missing block " + code);
                Soil = Id("temporalscars:rustedsoil");
                Tuft = Id("temporalscars:rusttuft");
                Relic = Id("temporalscars:relic");
                Crystal = Id("temporalscars:frozencrystals");
                Drop = Id("temporalscars:stilldrops");
                Wreck = Id("temporalscars:wreckage");
                Plating = Id("temporalscars:wreckplating");
                Heart = Id("temporalscars:heart");
                CrystalBlock = Id("temporalscars:frozencrystalblock");
                Shards = new[] { Id("temporalscars:shardcluster-small"), Id("temporalscars:shardcluster-medium"), Id("temporalscars:shardcluster-large") };
                var all = api.World.Blocks;
                IsPlant = new bool[all.Count];
                IsSoil = new bool[all.Count];
                IsLog = new bool[all.Count];
                IsLoose = new bool[all.Count];
                foreach (var b in all)
                {
                    if (b?.Code == null || b.Id == 0 || b.Code.Domain == "temporalscars") continue;
                    IsPlant[b.Id] = (b.BlockMaterial == EnumBlockMaterial.Plant || b.BlockMaterial == EnumBlockMaterial.Leaves) && !b.ForFluidsLayer;
                    IsSoil[b.Id] = b.BlockMaterial == EnumBlockMaterial.Soil && b.Fertility > 0 && b.SideSolid[BlockFacing.UP.Index] && b.EntityClass == null;
                    IsLog[b.Id] = b.BlockMaterial == EnumBlockMaterial.Wood;
                    // Stones, sticks and snow lying on the ground.
                    IsLoose[b.Id] = !IsPlant[b.Id] && !IsLog[b.Id] && !b.ForFluidsLayer && !b.SideSolid[BlockFacing.UP.Index];
                }
            }
        }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After the game's own plants (0.5).
        public override double ExecuteOrder() => 0.9;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            scars = api.ModLoader.GetModSystem<ScarSystem>();
            if (!Vintagestory.ServerMods.TerraGenConfig.DoDecorationPass) return;
            api.Event.GetWorldgenBlockAccessor(provider => blocks = provider.GetBlockAccessor(true));
            api.Event.InitWorldGenerator(() =>
            {
                types = new BlockTypes(api);
                heartBuilder = new HeartBuilder(api, blocks, types);
            }, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumn, EnumWorldGenPass.Vegetation, "standard");
        }

        private void OnChunkColumn(IChunkColumnGenerateRequest request)
        {
            if (types == null || scars.Planner == null) return;
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var scar = Touching(x0, z0);
            if (scar == null) return;
            try
            {
                if (blocks is IWorldGenBlockAccessor generating) generating.BeginColumn();
                Generate(scar, x0, z0);
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Making the scar failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
        }

        /// <summary>The scar that reaches into this chunk or the strip around it that its trees can hang over.</summary>
        private Scar Touching(int x0, int z0)
        {
            for (int dx = 0; dx <= 1; dx++)
                for (int dz = 0; dz <= 1; dz++)
                {
                    var scar = scars.Planner.Near(x0 + dx * Cs, z0 + dz * Cs);
                    if (scar == null) continue;
                    double cx = x0 + Cs / 2 - scar.X, cz = z0 + Cs / 2 - scar.Z, reach = scar.Reach + Cs;
                    if (cx * cx + cz * cz < reach * reach) return scar;
                }
            return null;
        }

        private void Generate(Scar scar, int x0, int z0)
        {
            var pos = new BlockPos(Dimensions.NormalWorld);
            var hanging = new List<Vec3i>();
            for (int x = x0 - Overhang; x < x0 + Cs + Overhang; x++)
                for (int z = z0 - Overhang; z < z0 + Cs + Overhang; z++)
                {
                    double depth = scar.Depth(x, z);
                    if (depth <= 0 || !IsBroken(scar, x, z, depth)) continue;
                    bool own = x >= x0 && z >= z0 && x < x0 + Cs && z < z0 + Cs;
                    int ground = Clear(pos, x, z, own);
                    if (!own || ground <= 1) continue;
                    Decorate(scar, pos, x, z, ground, depth, hanging);
                }
            foreach (var lump in hanging) HangEarth(pos, lump.X, lump.Y, lump.Z);

            if (scar.X >= x0 && scar.X < x0 + Cs && scar.Z >= z0 && scar.Z < z0 + Cs) scars.SetHeart(scar, heartBuilder.Build(scar));
        }

        /// <summary>Patchy at the rim, everything from a sixth of the way in.</summary>
        private static bool IsBroken(Scar scar, int x, int z, double depth)
        {
            if (depth > 0.17) return true;
            return Smooth(scar.Seed, x / 9.0, z / 9.0) < depth * 6;
        }

        /// <summary>Takes the leaves and plants off a column. Returns the height of the ground, or 0 if it isn't soil.</summary>
        private int Clear(BlockPos pos, int x, int z, bool own)
        {
            var mapChunk = blocks.GetMapChunk(x / Cs, z / Cs);
            if (mapChunk == null) return 0;
            int index = z % Cs * Cs + x % Cs;
            int top = Math.Min(blocks.MapSizeY - 2, Math.Max(mapChunk.RainHeightMap[index], mapChunk.WorldGenTerrainHeightMap[index]) + TallestTree);
            bool wasPlant = false, cleared = false;
            int ground = 0, y;
            for (y = top; y > 1; y--)
            {
                pos.Set(x, y, z);
                int id = blocks.GetBlock(pos, BlockLayersAccess.Solid).Id;
                if (id == 0 || types.IsLog[id] || types.IsLoose[id])
                {
                    if (id == 0 && blocks.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) break;
                    continue;
                }
                if (types.IsPlant[id])
                {
                    blocks.SetBlock(0, pos);
                    wasPlant = cleared = true;
                    continue;
                }
                if (types.IsSoil[id]) ground = y;
                break;
            }
            if (own && ground > 0)
            {
                bool deep = Hash(x, z, 3) < 0.6;
                blocks.SetBlock(types.Soil, pos);
                pos.Y--;
                if (deep && types.IsSoil[blocks.GetBlock(pos, BlockLayersAccess.Solid).Id]) blocks.SetBlock(types.Soil, pos);
                pos.Y = ground + 1;
                if (blocks.GetBlock(pos, BlockLayersAccess.Solid).Id != 0) ground = 0;   // something stands or lies here
                else if (Hash(x, z, 4) < (wasPlant ? 0.45 : 0.06)) blocks.SetBlock(types.Tuft, pos);
            }
            if (cleared) UpdateRainHeight(blocks, sapi.World.Blocks, mapChunk, x, z, top);
            return own ? ground : 0;
        }

        /// <summary>World generation doesn't keep the rain map up to date by itself.</summary>
        public static void UpdateRainHeight(IBlockAccessor blocks, IList<Block> all, IMapChunk mapChunk, int x, int z, int top)
        {
            var pos = new BlockPos(x, top, z, 0);
            while (pos.Y > 1 && blocks.GetBlock(pos, BlockLayersAccess.Solid).RainPermeable && blocks.GetBlock(pos, BlockLayersAccess.Fluid).RainPermeable) pos.Y--;
            mapChunk.RainHeightMap[z % Cs * Cs + x % Cs] = (ushort)pos.Y;
            if (mapChunk.YMax < pos.Y) mapChunk.YMax = (ushort)pos.Y;
        }

        private void Decorate(Scar scar, BlockPos pos, int x, int z, int ground, double depth, List<Vec3i> hanging)
        {
            double roll = Hash(x, z, scar.Seed);
            var anomaly = scar.AnomalyAt(x, z);
            pos.Set(x, ground + 1, z);
            if (anomaly?.Kind == AnomalyKind.Still)
            {
                if (roll < 0.022) { blocks.SetBlock(types.Crystal, pos); return; }
                // Rain and earth that stopped on their way down.
                if (roll < 0.06)
                {
                    pos.Y = ground + 3 + (int)(Hash(x, z, 5) * 16);
                    if (IsAir(pos)) blocks.SetBlock(types.Drop, pos);
                    return;
                }
                if (roll < 0.0625) hanging.Add(new Vec3i(x, ground + 6 + (int)(Hash(x, z, 6) * 9), z));
                return;
            }
            double shards = 0.0006 + 0.0022 * depth;
            if (roll < shards)
            {
                double size = Hash(x, z, 7) * 0.7 + depth * 0.6;
                blocks.SetBlock(types.Shards[size < 0.4 ? 0 : size < 0.8 ? 1 : 2], pos);
            }
            else if (roll < shards + 0.0002 + 0.0009 * depth) blocks.SetBlock(types.Relic, pos);
        }

        private bool IsAir(BlockPos pos) => blocks.GetBlock(pos, BlockLayersAccess.Solid).Id == 0 && blocks.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0;

        /// <summary>A lump of soil that was falling. It stays inside its chunk, so its neighbours are always there.</summary>
        private void HangEarth(BlockPos pos, int x, int y, int z)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        if (Math.Abs(dx) + Math.Abs(dy) + Math.Abs(dz) > 1 && Hash(x + dx * 7, z + dz * 7, dy + 20) < 0.6) continue;
                        if ((x + dx) / Cs != x / Cs || (z + dz) / Cs != z / Cs) continue;
                        pos.Set(x + dx, y + dy, z + dz);
                        if (!IsAir(pos)) continue;
                        blocks.SetBlock(types.Soil, pos);
                        var mapChunk = blocks.GetMapChunk(pos.X / Cs, pos.Z / Cs);
                        int index = pos.Z % Cs * Cs + pos.X % Cs;
                        if (mapChunk.RainHeightMap[index] < pos.Y) mapChunk.RainHeightMap[index] = (ushort)pos.Y;
                        if (mapChunk.YMax < pos.Y) mapChunk.YMax = (ushort)pos.Y;
                    }
        }

        public static double Hash(int x, int z, int salt)
        {
            uint h = unchecked((uint)(x * 374761393 + z * 668265263 + salt * 1442695041));
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            h *= 2246822519u;
            return (h ^ (h >> 13)) / 4294967296.0;
        }

        /// <summary>Smooth noise from 0 to 1.</summary>
        private static double Smooth(int seed, double x, double z)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            double tx = x - ix, tz = z - iz;
            tx = tx * tx * (3 - 2 * tx);
            tz = tz * tz * (3 - 2 * tz);
            double a = Hash(ix, iz, seed) * (1 - tx) + Hash(ix + 1, iz, seed) * tx, b = Hash(ix, iz + 1, seed) * (1 - tx) + Hash(ix + 1, iz + 1, seed) * tx;
            return a * (1 - tz) + b * tz;
        }
    }
}

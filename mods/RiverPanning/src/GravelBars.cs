using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace RiverPanning
{
    /// <summary>
    /// Lays gravel on the inside of river bends in new chunks. Finds rivers and bends from the water blocks, so it
    /// needs no other mod's code; without rivers in the world it finds nothing to do.
    /// </summary>
    public class GravelBars : ModSystem
    {
        private const int Size = GlobalConstants.ChunkSize;
        private const int Reach = 3;            // how far from the water a bar goes up the bank
        private const int BendReach = 9;        // steps up and down the river compared to find a bend
        private const int Margin = Reach + BendReach + 2;
        private const int Grid = Size + 2 * Margin;
        private const int BendCell = 40;        // one roll per bend, so a bar is whole or absent

        private ICoreServerAPI sapi;
        private IWorldGenBlockAccessor blocks;
        private NormalizedSimplexNoise edgeNoise;
        private int[] barByRock;                // rock block id -> full bar gravel block id

        // Only the world generation thread uses these.
        private readonly int[] waterY = new int[Grid * Grid];       // 0 = no river here
        private readonly sbyte[] stepX = new sbyte[Grid * Grid];
        private readonly sbyte[] stepZ = new sbyte[Grid * Grid];

        /// <summary>For the test command.</summary>
        public int ChunksWithBars, BlocksPlaced;
        public BlockPos LastBar;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // Before grass and bushes (0.5), so they don't end up floating over a lowered bank.
        public override double ExecuteOrder() => 0.45;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.GetWorldgenBlockAccessor(provider => blocks = provider.GetBlockAccessor(false));
            // River Currents places its water in the TerrainFeatures pass; one pass later the neighbours have theirs too.
            api.Event.ChunkColumnGeneration(OnChunkColumn, EnumWorldGenPass.Vegetation, "standard");
        }

        private void Init()
        {
            edgeNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 6.0, 0.7, sapi.World.SeedWorldgen + 8113);
            barByRock = new int[sapi.World.Blocks.Count];
            foreach (Block block in sapi.World.Blocks)
            {
                if (block.Code?.Domain != RiverPanningModSystem.Domain || !block.Code.Path.StartsWith("bargravel-") || block.Variant["pans"] != "8") continue;
                Block rock = sapi.World.GetBlock(new AssetLocation("rock-" + block.Variant["rock"]));
                if (rock != null) barByRock[rock.Id] = block.Id;
            }
        }

        private void OnChunkColumn(IChunkColumnGenerateRequest request)
        {
            if (!RiverPanningModSystem.Config.GravelBars || barByRock == null) return;
            blocks.BeginColumn();
            int x0 = request.ChunkX * Size - Margin, z0 = request.ChunkZ * Size - Margin;

            if (!FindWater(x0, z0, Margin - Reach, Grid - Margin + Reach)) return;
            FindWater(x0, z0, 0, Grid);

            int placed = 0;
            for (int gz = Margin; gz < Margin + Size; gz++)
            {
                for (int gx = Margin; gx < Margin + Size; gx++)
                {
                    if (PlaceAt(request, x0, z0, gx, gz)) placed++;
                }
            }
            if (placed == 0) return;
            ChunksWithBars++;
            BlocksPlaced += placed;
        }

        /// <summary>Notes the river surface and its flow for a square part of the grid. True if there is any.</summary>
        private bool FindWater(int x0, int z0, int from, int to)
        {
            bool any = false;
            var pos = new BlockPos(0);
            for (int gz = from; gz < to; gz++)
            {
                for (int gx = from; gx < to; gx++)
                {
                    int i = gz * Grid + gx;
                    waterY[i] = 0;
                    int x = x0 + gx, z = z0 + gz;
                    IMapChunk mapChunk = blocks.GetMapChunk(x / Size, z / Size);
                    if (mapChunk == null) continue;
                    pos.Set(x, mapChunk.RainHeightMap[(z % Size) * Size + x % Size], z);
                    Vec3f push = Current.PushAt(blocks, pos);
                    if (Current.Strength(push) <= 0) continue;
                    waterY[i] = pos.Y;
                    stepX[i] = (sbyte)Math.Sign(push.X);
                    stepZ[i] = (sbyte)Math.Sign(push.Z);
                    any = true;
                }
            }
            return any;
        }

        private bool PlaceAt(IChunkColumnGenerateRequest request, int x0, int z0, int gx, int gz)
        {
            int near = NearestWater(gx, gz, out int distSq);
            if (near < 0) return false;

            int turn = Turn(near, out int flowX, out int flowZ);
            if (turn == 0) return false;

            // The inside of a right-hand bend lies to the right of the flow. In the water itself every shallow counts.
            int dx = gx - near % Grid, dz = gz - near / Grid;
            int side = Math.Sign(dx * -flowZ + dz * flowX);
            if (distSq > 0 && side != turn) return false;
            if (distSq == 0 && !BankOnSide(gx, gz, -flowZ * turn, flowX * turn)) return false;

            int x = x0 + gx, z = z0 + gz;
            if (GameMath.MurmurHash3Mod(x / BendCell, turn, z / BendCell, 1000) >= RiverPanningModSystem.Config.GravelBarChance * 1000) return false;
            // Ragged outer edge.
            if (distSq > 1 && Math.Sqrt(distSq) > 1 + Reach * edgeNoise.Noise(x, z)) return false;

            return distSq == 0
                ? PlaceBed(request, gx - Margin, gz - Margin, waterY[near])
                : PlaceBank(request, gx - Margin, gz - Margin, waterY[near]);
        }

        private int NearestWater(int gx, int gz, out int bestSq)
        {
            int best = -1;
            bestSq = Reach * Reach + 1;
            for (int dz = -Reach; dz <= Reach; dz++)
            {
                for (int dx = -Reach; dx <= Reach; dx++)
                {
                    int sq = dx * dx + dz * dz;
                    int i = (gz + dz) * Grid + gx + dx;
                    if (sq >= bestSq || waterY[i] == 0) continue;
                    best = i;
                    bestSq = sq;
                }
            }
            return best;
        }

        /// <summary>1 where the river bends right (clockwise on the map), -1 left, 0 where it runs straight.</summary>
        private int Turn(int at, out int flowX, out int flowZ)
        {
            flowX = stepX[at];
            flowZ = stepZ[at];
            int up = Walk(at, -1), down = Walk(at, 1);
            return Math.Sign(stepX[up] * stepZ[down] - stepZ[up] * stepX[down]);
        }

        private int Walk(int at, int direction)
        {
            for (int n = 0; n < BendReach; n++)
            {
                int gx = at % Grid + stepX[at] * direction, gz = at / Grid + stepZ[at] * direction;
                if (gx < 0 || gz < 0 || gx >= Grid || gz >= Grid || waterY[gz * Grid + gx] == 0) break;
                at = gz * Grid + gx;
            }
            return at;
        }

        /// <summary>True if dry land lies within two blocks on the given side: this water is the river's inner edge.</summary>
        private bool BankOnSide(int gx, int gz, int dirX, int dirZ)
        {
            for (int n = 1; n <= 2; n++)
            {
                int x = gx + dirX * n, z = gz + dirZ * n;
                if (x < 0 || z < 0 || x >= Grid || z >= Grid) return false;
                if (waterY[z * Grid + x] == 0) return true;
            }
            return false;
        }

        private bool PlaceBed(IChunkColumnGenerateRequest request, int lx, int lz, int surface)
        {
            for (int y = surface - 1; y >= surface - 3; y--)
            {
                int solid = Solid(request, lx, y, lz);
                if (solid == 0) continue;
                return Replace(request, lx, y, lz, solid);
            }
            return false;
        }

        private bool PlaceBank(IChunkColumnGenerateRequest request, int lx, int lz, int surface)
        {
            IMapChunk mapChunk = request.Chunks[0].MapChunk;
            int column = lz * Size + lx;
            int top = mapChunk.WorldGenTerrainHeightMap[column];
            // A higher bank is a cut bank or a cliff. A lower one would let the river out.
            if (top != surface && top != surface + 1) return false;
            if (Solid(request, lx, top, lz) == 0 || Fluid(request, lx, top, lz) != 0) return false;
            int below = Solid(request, lx, surface, lz);
            if (below == 0 || !Replace(request, lx, surface, lz, below)) return false;

            if (top == surface + 1)
            {
                request.Chunks[top / Size].Data[Index(lx, top, lz)] = 0;
                mapChunk.WorldGenTerrainHeightMap[column] = (ushort)surface;
                mapChunk.RainHeightMap[column] = (ushort)surface;
            }
            LastBar = new BlockPos(request.ChunkX * Size + lx, surface, request.ChunkZ * Size + lz, 0);
            return true;
        }

        private bool Replace(IChunkColumnGenerateRequest request, int lx, int y, int lz, int existing)
        {
            if (!sapi.World.Blocks[existing].SideSolid.All) return false;
            int rock = request.Chunks[0].MapChunk.TopRockIdMap[lz * Size + lx];
            int bar = rock < barByRock.Length ? barByRock[rock] : 0;
            if (bar == 0) return false;
            request.Chunks[y / Size].Data[Index(lx, y, lz)] = bar;
            return true;
        }

        private static int Index(int lx, int y, int lz) => ((y % Size) * Size + lz) * Size + lx;

        private static int Solid(IChunkColumnGenerateRequest request, int lx, int y, int lz)
        {
            return y < 1 ? 0 : request.Chunks[y / Size].Data.GetBlockId(Index(lx, y, lz), BlockLayersAccess.Solid);
        }

        private static int Fluid(IChunkColumnGenerateRequest request, int lx, int y, int lz)
        {
            return request.Chunks[y / Size].Data.GetFluid(Index(lx, y, lz));
        }
    }
}

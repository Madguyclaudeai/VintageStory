using System;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TemporalScars.Worldgen
{
    /// <summary>
    /// The place where time broke: a crater with the heart floating over it, and around it what is left of whatever caused it.
    /// It reaches less than a chunk from the heart, so it can be built in one go from the middle chunk.
    /// </summary>
    public class HeartBuilder
    {
        private const int Cs = GlobalConstants.ChunkSize;
        private const int CraterRadius = 15;
        private const int CraterDepth = 5;
        /// <summary>From the lowest ground to the heart. A cage reaches 5 blocks out from the heart and has to fit.</summary>
        private const int HeartHeight = 7;
        private const int Headroom = 16;

        private readonly ICoreServerAPI sapi;
        private readonly IBlockAccessor blocks;
        private readonly ScarWorldgen.BlockTypes types;
        private readonly BlockPos pos = new BlockPos(0);

        public HeartBuilder(ICoreServerAPI sapi, IBlockAccessor blocks, ScarWorldgen.BlockTypes types)
        {
            this.sapi = sapi;
            this.blocks = blocks;
            this.types = types;
        }

        /// <summary>Returns the height of the heart.</summary>
        public int Build(Scar scar)
        {
            var rand = new Random(scar.Seed);
            int ground = Math.Clamp(Math.Max(AverageGround(scar), sapi.World.SeaLevel + 1), 20, blocks.MapSizeY - 40);
            for (int dx = -CraterRadius; dx <= CraterRadius; dx++)
                for (int dz = -CraterRadius; dz <= CraterRadius; dz++)
                {
                    double r = Math.Sqrt(dx * dx + dz * dz);
                    if (r <= CraterRadius) Dig(scar.X + dx, scar.Z + dz, Floor(ground, r));
                }

            switch (scar.Origin)
            {
                case ScarOrigin.Device: BuildDevice(scar, ground, rand); break;
                case ScarOrigin.Battle: BuildBattlefield(scar, ground, rand); break;
                default: BuildWound(scar, ground, rand); break;
            }

            for (int i = 0; i < 14; i++)
            {
                double a = rand.NextDouble() * GameMath.TWOPI, r = 4 + rand.NextDouble() * 9;
                Stand(scar, ground, r, a, types.Shards[rand.Next(3)]);
            }

            int heartY = ground - CraterDepth + HeartHeight;
            Set(scar.X, heartY, scar.Z, types.Heart);
            blocks.SpawnBlockEntity("TemporalScars.Heart", new BlockPos(scar.X, heartY, scar.Z, 0));

            for (int dx = -CraterRadius; dx <= CraterRadius; dx++)
                for (int dz = -CraterRadius; dz <= CraterRadius; dz++)
                {
                    int x = scar.X + dx, z = scar.Z + dz;
                    var mapChunk = blocks.GetMapChunk(x / Cs, z / Cs);
                    if (mapChunk != null) ScarWorldgen.UpdateRainHeight(blocks, sapi.World.Blocks, mapChunk, x, z, Math.Min(blocks.MapSizeY - 2, Math.Max(mapChunk.RainHeightMap[z % Cs * Cs + x % Cs], ground + Headroom) + 1));
                }
            return heartY;
        }

        private int AverageGround(Scar scar)
        {
            int sum = 0, n = 0;
            for (int dx = -12; dx <= 12; dx += 6)
                for (int dz = -12; dz <= 12; dz += 6)
                {
                    var mapChunk = blocks.GetMapChunk((scar.X + dx) / Cs, (scar.Z + dz) / Cs);
                    if (mapChunk == null) continue;
                    sum += mapChunk.WorldGenTerrainHeightMap[(scar.Z + dz) % Cs * Cs + (scar.X + dx) % Cs];
                    n++;
                }
            return n == 0 ? 0 : sum / n;
        }

        private static int Floor(int ground, double r) => ground - (int)Math.Round(CraterDepth * (1 - r * r / (CraterRadius * CraterRadius)));

        private void Dig(int x, int z, int floor)
        {
            var mapChunk = blocks.GetMapChunk(x / Cs, z / Cs);
            int top = Math.Max(floor + Headroom, mapChunk == null ? 0 : mapChunk.RainHeightMap[z % Cs * Cs + x % Cs] + 30);
            for (int y = Math.Min(top, blocks.MapSizeY - 2); y > floor; y--) Set(x, y, z, 0);
            // Down to firm ground, so that the crater doesn't hang over water or a slope.
            for (int y = floor; y > Math.Max(1, floor - 24); y--)
            {
                pos.Set(x, y, z);
                if (y < floor - 1 && blocks.GetBlock(pos, BlockLayersAccess.Solid).SideSolid[BlockFacing.UP.Index]) break;
                Set(x, y, z, types.Soil);
            }
        }

        private void Set(int x, int y, int z, int id)
        {
            pos.Set(x, y, z);
            if (blocks.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) blocks.SetBlock(0, pos, BlockLayersAccess.Fluid);
            if (id != 0 || blocks.GetBlock(pos, BlockLayersAccess.Solid).Id != 0) blocks.SetBlock(id, pos);
        }

        /// <summary>Puts something on the crater floor.</summary>
        private void Stand(Scar scar, int ground, double r, double angle, int id, int height = 1)
        {
            int dx = (int)Math.Round(Math.Cos(angle) * r), dz = (int)Math.Round(Math.Sin(angle) * r);
            int floor = Floor(ground, Math.Min(CraterRadius, Math.Sqrt(dx * dx + dz * dz)));
            for (int i = 1; i <= height; i++) Set(scar.X + dx, floor + i, scar.Z + dz, id);
        }

        /// <summary>Six pylons that once held the device together, some of them snapped, and its wreckage.</summary>
        private void BuildDevice(Scar scar, int ground, Random rand)
        {
            double turn = rand.NextDouble() * GameMath.TWOPI;
            for (int i = 0; i < 6; i++)
            {
                double a = turn + i * GameMath.TWOPI / 6;
                int height = rand.NextDouble() < 0.4 ? 2 + rand.Next(3) : 9 + rand.Next(5);
                Stand(scar, ground, 11, a, types.Plating, height);
                Stand(scar, ground, 12, a, types.Plating, Math.Min(height, 4));
                Stand(scar, ground, 10, a, types.Wreck);
            }
            for (int i = 0; i < 16; i++) Stand(scar, ground, 3 + rand.NextDouble() * 10, rand.NextDouble() * GameMath.TWOPI, types.Wreck);
            for (int i = 0; i < 4; i++) Stand(scar, ground, 3 + rand.NextDouble() * 10, rand.NextDouble() * GameMath.TWOPI, types.Relic);
        }

        /// <summary>A broken ring wall with arms and armour rusting inside it.</summary>
        private void BuildBattlefield(Scar scar, int ground, Random rand)
        {
            pos.Set(scar.X, Math.Max(2, ground - 30), scar.Z);
            string rock = blocks.GetBlock(pos, BlockLayersAccess.Solid).Variant?["rock"] ?? "granite";
            var wall = sapi.World.GetBlock(new AssetLocation("cobblestone-" + rock)) ?? sapi.World.GetBlock(new AssetLocation("cobblestone-granite"));
            int id = wall?.Id ?? types.Plating;
            double height = 3;
            for (int step = 0; step < 90; step++)
            {
                height = GameMath.Clamp(height + rand.NextDouble() * 2.4 - 1.25, -2, 6);
                if (height >= 1) Stand(scar, ground, 13, step * GameMath.TWOPI / 90, id, (int)height);
            }
            for (int i = 0; i < 26; i++) Stand(scar, ground, 2 + rand.NextDouble() * 10, rand.NextDouble() * GameMath.TWOPI, rand.Next(3) == 0 ? types.Wreck : types.Relic);
        }

        /// <summary>Nothing was built here. Spikes of frozen time point at the wound.</summary>
        private void BuildWound(Scar scar, int ground, Random rand)
        {
            for (int i = 0; i < 13; i++)
            {
                double a = i * GameMath.TWOPI / 13 + rand.NextDouble() * 0.3, r = 8 + rand.NextDouble() * 5;
                int height = 3 + rand.Next(8);
                for (int k = 0; k < height; k++)
                {
                    // Leaning inwards, but staying clear of where a cage goes.
                    double at = Math.Max(7, r - k * 0.35);
                    int x = scar.X + (int)Math.Round(Math.Cos(a) * at), z = scar.Z + (int)Math.Round(Math.Sin(a) * at);
                    int y = Floor(ground, r) + 1 + k;
                    Set(x, y, z, types.CrystalBlock);
                    if (k < height / 2) Set(x + 1, y, z, types.CrystalBlock);
                }
            }
            for (int i = 0; i < 10; i++) Stand(scar, ground, 3 + rand.NextDouble() * 9, rand.NextDouble() * GameMath.TWOPI, types.Crystal);
        }
    }
}

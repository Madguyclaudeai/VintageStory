using System;
using System.Diagnostics;
using System.Threading;
using OverhaulCore.Planet;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using WorldLayout.Plan;

namespace WorldLayout.Worldgen
{
    /// <summary>
    /// The ends of the world: a thick dome of ice over the polar land that breaks off in cliffs at the sea, a wall of ice up
    /// to the top of the world along both poles, and floes and pack ice on the sea in front of the wall.
    /// </summary>
    public class PolarIce : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        /// <summary>Blocks from the edge of the map that nobody can build in or break: the wall and a little in front of it.</summary>
        public const int Protected = 80;
        const int PackFrom = 1200, FloesTo = 3200;

        ICoreServerAPI sapi;
        WorldLayoutSystem layout;
        PlanNoise surface, edge;
        int packed, clear, snow;

        public long StatChunks, StatMs, StatErrors;

        // After the soil layers (0.4), so they stay under the ice; before plants.
        public override double ExecuteOrder() => 0.45;
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            layout = api.ModLoader.GetModSystem<WorldLayoutSystem>();
            if (!layout.Active) return;
            api.Event.InitWorldGenerator(InitWorldGen, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
            api.Event.CanPlaceOrBreakBlock += CanPlaceOrBreak;
            api.ModLoader.GetModSystem<GenStructures>().OnPreventSchematicPlaceAt += OnIce;
        }

        /// <summary>No ruins standing on the ice. Those deep under it stay.</summary>
        bool OnIce(IBlockAccessor blockAccessor, BlockPos pos, Cuboidi location, string locationCode)
        {
            var plan = layout.Plan;
            if (plan == null || locationCode != null || location == null || location.Y2 < sapi.World.SeaLevel - 6) return false;
            int x = (location.X1 + location.X2) / 2, z = (location.Z1 + location.Z2) / 2;
            var p = plan.At(x, z);
            return p.IsLand ? IsPolar(plan, p) : FromEdge(z) < FloesTo;
        }

        static bool IsPolar(PlanetPlan plan, in PlanetSpot p) => p.Landmass > 0 && plan.Landmasses[p.Landmass - 1].Type == LandType.Polar;

        bool CanPlaceOrBreak(IServerPlayer player, BlockSelection sel, out string claimant)
        {
            claimant = null;
            if (sel?.Position == null || sel.Position.dimension != 0 || FromEdge(sel.Position.Z) >= Protected) return true;
            if (player?.WorldData.CurrentGameMode == EnumGameMode.Creative) return true;
            claimant = "custommessage-icewall";
            return false;
        }

        int FromEdge(int z) => Math.Min(z, sapi.WorldManager.MapSizeZ - 1 - z);

        void InitWorldGen()
        {
            surface = new PlanNoise(layout.Plan.Seed, 50);
            edge = new PlanNoise(layout.Plan.Seed, 51);
            packed = Id("packedglacierice");
            clear = Id("glacierice");
            snow = Id("snowblock");
        }

        int Id(string code) => sapi.World.GetBlock(new AssetLocation(code))?.Id ?? 0;

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            int nearest = Math.Min(FromEdge(request.ChunkZ * Cs), FromEdge(request.ChunkZ * Cs + Cs - 1));
            var plan = layout.Plan;
            // The polar land never reaches further than this.
            if (plan == null || nearest > Math.Max(FloesTo, plan.SizeZ * 0.17)) return;
            var watch = Stopwatch.StartNew();
            try { Generate(request, plan); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                Mod.Logger.Error("Polar ice failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Increment(ref StatChunks);
            Interlocked.Add(ref StatMs, watch.ElapsedMilliseconds);
        }

        void Generate(IChunkColumnGenerateRequest request, PlanetPlan plan)
        {
            var chunks = request.Chunks;
            var mapChunk = chunks[0].MapChunk;
            ushort[] terrainH = mapChunk.WorldGenTerrainHeightMap, rainH = mapChunk.RainHeightMap;
            int sea = sapi.World.SeaLevel, height = sapi.WorldManager.MapSizeY;
            float tall = (height - sea) / 146f;   // 1 in a world of the usual height
            int ymax = mapChunk.YMax;

            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz, i = lz * Cs + lx;
                    int fromEdge = FromEdge(z), ground = terrainH[i];

                    float wall = WallDepth(plan, x, z < plan.SizeZ / 2);
                    if (fromEdge < wall)
                    {
                        // Clear, faintly glowing ice on the face, solid ice behind it.
                        int top = height - 2;
                        Fill(chunks, lx, lz, ground + 1, top, fromEdge > wall - 2 ? clear : packed);
                        terrainH[i] = rainH[i] = (ushort)top;
                        ymax = Math.Max(ymax, top);
                        continue;
                    }

                    var p = plan.At(x, z);
                    if (p.IsLand)
                    {
                        if (!IsPolar(plan, p)) continue;
                        // Cliffs at the coast, then a long, flattening rise.
                        float cliff = 13 + 6 * surface.Fbm(x / 60.0, z / 60.0, 3);
                        float rise = 78 * tall * (1 - (float)Math.Exp(-p.Shore / (plan.SizeZ * 0.02))) + Math.Min(8, p.Shore / 25);
                        int top = Math.Min(height - 12, sea + (int)(cliff + rise + 3 * surface.Fbm(x / 180.0 + 90, z / 180.0, 3)));
                        if (ground >= top) continue;   // a peak standing out of the ice
                        bool face = p.Shore < 6;
                        Fill(chunks, lx, lz, ground + 1, face ? top : top - 2, face ? clear : packed);
                        if (!face) Fill(chunks, lx, lz, top - 1, top, snow);
                        terrainH[i] = rainH[i] = (ushort)top;
                        ymax = Math.Max(ymax, top);
                    }
                    else if (fromEdge < FloesTo && ground < sea - 3)
                    {
                        int thick = Floe(plan.Seed, x, z, fromEdge, out bool snowy);
                        if (thick == 0) continue;
                        // The sea's surface is the block under sea level. Most of a floe is under water.
                        int top = sea - 1 + (thick > 2 ? 1 : 0);
                        Fill(chunks, lx, lz, Math.Max(ground + 1, sea - thick), top, packed);
                        if (snowy) Fill(chunks, lx, lz, ++top, top, snow);
                        terrainH[i] = rainH[i] = (ushort)top;
                        ymax = Math.Max(ymax, top);
                    }
                }
            mapChunk.YMax = (ushort)ymax;
        }

        /// <summary>How thick the wall is here. Goes round in x, so it matches where the east side meets the west.</summary>
        float WallDepth(PlanetPlan plan, int x, bool north)
        {
            double around = 2 * Math.PI * x / plan.SizeX, r = plan.SizeX / (2 * Math.PI) / 40;
            return 56 + 14 * edge.Fbm(r * Math.Cos(around) + (north ? 0 : 5000), r * Math.Sin(around), 3);
        }

        /// <summary>
        /// Thickness of the drifting ice at a spot of sea, 0 for open water. Plates are cells around random points; the gaps
        /// between them widen away from the wall, and more and more plates are missing.
        /// </summary>
        static int Floe(long seed, int x, int z, int fromEdge, out bool snowy)
        {
            const int cell = 26;
            float open = Math.Clamp((fromEdge - PackFrom) / (float)(FloesTo - PackFrom), 0, 1);
            int cx = x / cell, cz = z / cell;
            float first = float.MaxValue, second = float.MaxValue;
            int bx = 0, bz = 0;
            for (int j = cz - 1; j <= cz + 1; j++)
                for (int i = cx - 1; i <= cx + 1; i++)
                {
                    float px = (i + PlanHash.Float(seed + 21, i, j)) * cell - x, pz = (j + PlanHash.Float(seed + 22, i, j)) * cell - z;
                    float d = (float)Math.Sqrt(px * px + pz * pz);
                    if (d < first) { second = first; first = d; bx = i; bz = j; }
                    else if (d < second) second = d;
                }
            float kind = PlanHash.Float(seed + 23, bx, bz);
            snowy = kind * 7 % 1 < 0.6f && second - first > 4 + 12 * open;
            if (kind < open * 1.05f || second - first < 1.2f + 11 * open) return 0;
            return 2 + (int)(kind * 31 % 1 * 4 * (1 - 0.5f * open));
        }

        static void Fill(IServerChunk[] chunks, int lx, int lz, int from, int to, int block)
        {
            for (int y = from; y <= to; y++)
            {
                var data = chunks[y / Cs].Data;
                int index = (y % Cs * Cs + lz) * Cs + lx;
                data.SetFluid(index, 0);
                data[index] = block;
            }
        }
    }
}

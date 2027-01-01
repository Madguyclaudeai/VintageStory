using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace GeologyProspecting.Worldgen
{
    /// <summary>
    /// Places ore from the plan instead of the game's scattered discs. Runs right after the game's own deposits, so
    /// marble, salt domes and other rock are already there for ore to lie in. The game keeps placing everything this mod
    /// doesn't handle: clay, peat, flint, salt, saltpeter and the small copper and tin finds near the surface.
    /// </summary>
    public class OreWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        ICoreServerAPI sapi;
        GeologyConfig config;
        IBlockAccessor blockAccessor;
        Dictionary<string, OreSettings> settings;
        readonly List<OreSpec> specs = new List<OreSpec>();
        readonly Dictionary<string, Block> signs = new Dictionary<string, Block>();
        int kimberliteId;
        bool[] isRock, isGround, isSoil;

        public long StatChunks, StatWithOre, StatBlocks, StatSigns, StatErrors, StatTicks;
        public string LastError;

        /// <summary>Null when the game places its own ore.</summary>
        public OrePlanner Planner { get; private set; }

        /// <summary>The ores that a surface sign can stand for.</summary>
        public HashSet<string> OresWithSign(AssetLocation sign)
            => settings == null ? new HashSet<string>() : settings.Where(kv => kv.Value.Sign == sign.ToString()).Select(kv => kv.Key).ToHashSet();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After GenDeposits (0.2), before ponds (0.4) and structures (0.5).
        public override double ExecuteOrder() => 0.21;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<GeologyModSystem>().Config;
            if (!config.OreGeneration || !TerraGenConfig.DoDecorationPass) return;
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = p.GetBlockAccessor(true));
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.TerrainFeatures, "standard");
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            // GenDeposits has read and set up its deposits by now (it runs at 0.2). Take over the ores: with no tries the game skips them.
            config = api.ModLoader.GetModSystem<GeologyModSystem>().Config;
            if (!config.OreGeneration || !(api is ICoreServerAPI server)) return;
            settings = new Dictionary<string, OreSettings>();
            foreach (var asset in api.Assets.GetMany<Dictionary<string, OreSettings>>(Mod.Logger, "config/orebodies.json"))
                foreach (var kv in asset.Value) settings[kv.Key] = kv.Value;

            var deposits = api.ModLoader.GetModSystem<GenDeposits>()?.Deposits;
            if (deposits == null) { Mod.Logger.Warning("The game's deposit generator isn't there; no ore will be placed by this mod."); return; }
            for (int i = 0; i < deposits.Length; i++)
            {
                var v = deposits[i];
                if (!OreSpec.Handles(v, settings)) continue;
                if (!settings.TryGetValue(v.Code, out var s)) s = new OreSettings();   // another mod's ore: a vein
                var spec = new OreSpec(v, s, i, config, server.WorldManager.MapSizeY);
                if (spec.Place.Count == 0 || spec.BlocksPerChunk <= 0) continue;
                specs.Add(spec);
                v.TriesPerChunk = 0;
            }
            Mod.Logger.Notification("Placing {0} ores as deposits: {1}", specs.Count, string.Join(", ", specs.Select(s => s.Code + " (" + s.Settings.Shape.ToString().ToLowerInvariant() + ")")));
        }

        void Init()
        {
            if (specs.Count == 0) return;
            var blocks = sapi.World.Blocks;
            isRock = new bool[blocks.Count];
            isGround = new bool[blocks.Count];
            isSoil = new bool[blocks.Count];
            foreach (var b in blocks)
            {
                if (b?.Code == null || b.Id == 0) continue;
                bool rock = b.Code.Path.StartsWith("rock-", StringComparison.Ordinal);
                isRock[b.Id] = rock && b.Code.Domain == "game";
                isSoil[b.Id] = b.BlockMaterial == EnumBlockMaterial.Soil && b.Fertility > 0 && b.SideSolid[BlockFacing.UP.Index];
                isGround[b.Id] = isSoil[b.Id] || rock || b.BlockMaterial == EnumBlockMaterial.Gravel && b.SideSolid[BlockFacing.UP.Index];
            }
            kimberliteId = sapi.World.GetBlock(new AssetLocation("rock-kimberlite"))?.Id ?? 0;
            foreach (var s in specs)
            {
                if (string.IsNullOrEmpty(s.Settings.Sign) || signs.ContainsKey(s.Settings.Sign)) continue;
                var block = sapi.World.GetBlock(new AssetLocation(s.Settings.Sign));
                if (block == null) Mod.Logger.Warning("No block '{0}' to show above {1}", s.Settings.Sign, s.Code);
                else signs[s.Settings.Sign] = block;
            }
            Planner = new OrePlanner(sapi, specs.ToArray(), config);
        }

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            var planner = Planner;
            if (planner == null) return;
            Interlocked.Increment(ref StatChunks);
            long start = Stopwatch.GetTimestamp();
            try { Generate(planner, request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Placing ore failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        void Generate(OrePlanner planner, IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs, placed = 0;
            if (blockAccessor is IWorldGenBlockAccessor wgba) wgba.BeginColumn();
            for (int dx = -OrePlanner.Range; dx <= OrePlanner.Range; dx++)
                for (int dz = -OrePlanner.Range; dz <= OrePlanner.Range; dz++)
                {
                    int cx = request.ChunkX + dx, cz = request.ChunkZ + dz;
                    if (cx < 0 || cz < 0) continue;
                    foreach (var body in planner.PlanChunk(cx, cz))
                    {
                        if (body.Cx + body.Reach < x0 || body.Cx - body.Reach > x0 + Cs || body.Cz + body.Reach < z0 || body.Cz - body.Reach > z0 + Cs) continue;
                        placed += Stamp(planner, body, request.Chunks, request.ChunkX, request.ChunkZ);
                    }
                }
            if (placed == 0) return;
            Interlocked.Increment(ref StatWithOre);
            Interlocked.Add(ref StatBlocks, placed);
        }

        int Stamp(OrePlanner planner, OreBody body, IServerChunk[] chunks, int chunkX, int chunkZ)
        {
            int x0 = chunkX * Cs, z0 = chunkZ * Cs;
            int minX = Math.Max(0, (int)Math.Floor(body.Cx - body.Reach) - x0), maxX = Math.Min(Cs - 1, (int)Math.Ceiling(body.Cx + body.Reach) - x0);
            int minZ = Math.Max(0, (int)Math.Floor(body.Cz - body.Reach) - z0), maxZ = Math.Min(Cs - 1, (int)Math.Ceiling(body.Cz + body.Reach) - z0);
            var spec = body.Spec;
            var mapChunk = chunks[0].MapChunk;
            ushort[] terrain = mapChunk.WorldGenTerrainHeightMap, rain = mapChunk.RainHeightMap;
            int worldHeight = chunks.Length * Cs, placed = 0;
            float sea = TerraGenConfig.seaLevel;
            List<(int x, int y, int z)> forChildren = spec.Children.Length > 0 ? new List<(int, int, int)>() : null;
            var pos = new BlockPos(Dimensions.NormalWorld);
            var rand = new LCGRandom(body.Seed);
            rand.InitPositionSeed(chunkX, chunkZ);

            for (int lz = minZ; lz <= maxZ; lz++)
                for (int lx = minX; lx <= maxX; lx++)
                {
                    double x = x0 + lx + 0.5, z = z0 + lz + 0.5;
                    if (!body.Column(x, z, planner.ShapeNoise, out double from, out double to, out double state)) continue;
                    int ground = terrain[lz * Cs + lx];
                    double stretch = spec.FollowsSurface ? Math.Max(0.2, ground / (double)sea) : 1;
                    // Level layers and lumps move with the ground but keep their thickness; steep veins stretch with it.
                    bool rigid = body.Shape != BodyShape.Vein && body.Shape != BodyShape.Pipe;
                    double shift = rigid ? body.Cy * (stretch - 1) : 0;
                    if (rigid) stretch = 1;
                    int y1 = Math.Max(2, (int)Math.Floor(from * stretch + shift)), y2 = Math.Min(Math.Min(worldHeight - 1, ground), (int)Math.Ceiling(to * stretch + shift));
                    int top = -1;
                    Block topOre = null;
                    int topHost = 0;
                    for (int y = y1; y <= y2; y++)
                    {
                        double edge = body.Edge(x, (y + 0.5 - shift) / stretch, z, from, to, state, planner.ShapeNoise);
                        if (edge > 1) continue;
                        var data = chunks[y / Cs].Data;
                        int index = ((y % Cs) * Cs + lz) * Cs + lx;
                        int host = data.GetBlockIdUnsafe(index);
                        double roll = Hash.At(body.Seed, x0 + lx, y, z0 + lz);
                        if (body.Shape == BodyShape.Pipe)
                        {
                            if (!isRock[host] || kimberliteId == 0) continue;
                            if (roll > 0.02) { if (host != kimberliteId) data.SetBlockUnsafe(index, kimberliteId); continue; }
                            host = kimberliteId;
                            roll *= 50;
                        }
                        if (!spec.Place.TryGetValue(host, out var ores)) continue;

                        var ore = ores[Math.Min(ores.Length - 1, Grade(body, edge, roll, chunks, lx, y, lz, host))];
                        if (spec.WithCallback)
                        {
                            pos.Set(x0 + lx, y, z0 + lz);
                            ore.TryPlaceBlockForWorldGen(blockAccessor, pos, BlockFacing.UP, rand);
                        }
                        else
                        {
                            data.SetBlockUnsafe(index, ore.BlockId);
                            data.SetFluid(index, 0);
                        }
                        placed++;
                        top = y; topOre = ore; topHost = host;
                        forChildren?.Add((lx, y, lz));
                    }
                    if (top >= 0) Surface(body, chunks, rain, lx, lz, x0, z0, top, topHost, worldHeight);
                }

            if (forChildren != null)
                foreach (var child in spec.Children) PlaceChildren(planner, body, child, forChildren, chunks, rain, chunkX, chunkZ, worldHeight);
            return placed;
        }

        /// <summary>Richer in the core of a deposit and where two kinds of rock meet, poorer at its edge.</summary>
        static int Grade(OreBody body, double edge, double roll, IServerChunk[] chunks, int lx, int y, int lz, int host)
        {
            if (body.Spec.Grades <= 1) return 0;
            int grade = body.BaseGrade;
            if (edge < 0.3 && roll < 0.5) grade++;
            else if (edge > 0.6 && roll < 0.35) grade--;
            for (int d = -3; d <= 3; d += 6)
            {
                int y2 = y + d;
                if (y2 < 1 || y2 >= chunks.Length * Cs) continue;
                int other = chunks[y2 / Cs].Data.GetBlockIdUnsafe(((y2 % Cs) * Cs + lz) * Cs + lx);
                if (other != host && other != 0 && body.Spec.Place.ContainsKey(other)) { if (roll > 0.35) grade++; break; }
            }
            return Math.Max(0, grade);
        }

        void PlaceChildren(OrePlanner planner, OreBody body, OreSpec.Child child, List<(int x, int y, int z)> parents, IServerChunk[] chunks, ushort[] rain, int chunkX, int chunkZ, int worldHeight)
        {
            double chance = child.Variant.TriesPerChunk / (Cs * Cs) * planner.OreMap(child.Variant, chunkX, chunkZ) * child.Calibration;
            if (chance <= 0) return;
            var rand = new LCGRandom(body.Seed + child.Variant.Code.Length);
            rand.InitPositionSeed(chunkX, chunkZ);
            foreach (var (px, py, pz) in parents)
            {
                if (rand.NextDouble() >= chance) continue;
                int radius = Math.Max(1, (int)child.Radius.nextFloat(1, rand)) + 1;
                int grade = rand.NextInt(Math.Max(1, child.Grades));
                float tries = child.Tries.nextFloat(1, rand);
                for (int i = 0; i < tries; i++)
                {
                    int lx = px + rand.NextInt(2 * radius + 1) - radius, y = py + rand.NextInt(2 * radius + 1) - radius, lz = pz + rand.NextInt(2 * radius + 1) - radius;
                    if (lx < 0 || lz < 0 || lx >= Cs || lz >= Cs || y < 2 || y >= worldHeight) continue;
                    var data = chunks[y / Cs].Data;
                    int index = ((y % Cs) * Cs + lz) * Cs + lx, host = data.GetBlockIdUnsafe(index);
                    if (!child.Place.TryGetValue(host, out var ores)) continue;
                    data.SetBlockUnsafe(index, ores[Math.Min(ores.Length - 1, grade)].BlockId);
                    int surface = rain[lz * Cs + lx], depth = surface - y;
                    if (child.Surface.TryGetValue(host, out var loose) && rand.NextFloat() < child.SurfaceChance * Math.Max(0, 1 - depth / 8f)) PutOnGround(chunks, lx, surface, lz, loose, false);
                }
            }
        }

        /// <summary>Loose ore above shallow deposits, as in the game, and signs above deeper ones.</summary>
        void Surface(OreBody body, IServerChunk[] chunks, ushort[] rain, int lx, int lz, int x0, int z0, int top, int host, int worldHeight)
        {
            int surface = rain[lz * Cs + lx], depth = surface - top;
            if (surface >= worldHeight - 2) return;
            var spec = body.Spec;
            var rand = new Hash(body.Seed + 17, x0 + lx, z0 + lz, 0);

            if (spec.Surface.TryGetValue(host, out var loose) && (body.Seed & 0xff) / 255f <= spec.SurfaceShare)
            {
                float chance = spec.SurfaceChance * Math.Max(0, 1.11f - depth / (9f * TerraGenConfig.seaLevel / 110f));
                if (rand.Next() < chance) PutOnGround(chunks, lx, surface, lz, loose, false);
            }

            const int signDepth = 45;
            if (!config.SurfaceSigns || !body.Signs || depth > signDepth || string.IsNullOrEmpty(spec.Settings.Sign) || !signs.TryGetValue(spec.Settings.Sign, out var sign)) return;
            // About 14 signs over a shallow deposit of any size, fewer over a deep one.
            double columns = body.Shape == BodyShape.Vein ? 2 * body.A * Math.Min(6, 2 * body.T + 2) : Math.PI * body.A * body.B * 0.8;
            double p = 14 / Math.Max(14, columns) * (1.1 - depth / (double)signDepth);
            if (rand.Next() >= p) return;
            int n = spec.Settings.SignInGround ? 3 + rand.Int(4) : 1;
            for (int i = 0; i < n; i++)
            {
                int sx = lx + (i == 0 ? 0 : rand.Int(3) - 1), sz = lz + (i == 0 ? 0 : rand.Int(3) - 1);
                if (sx < 0 || sz < 0 || sx >= Cs || sz >= Cs) continue;
                PutOnGround(chunks, sx, rain[sz * Cs + sx], sz, sign, spec.Settings.SignInGround);
            }
        }

        void PutOnGround(IServerChunk[] chunks, int lx, int surface, int lz, Block block, bool inGround)
        {
            if (surface < 1 || surface >= chunks.Length * Cs - 1) return;
            int below = ((surface % Cs) * Cs + lz) * Cs + lx, above = (((surface + 1) % Cs) * Cs + lz) * Cs + lx;
            var belowData = chunks[surface / Cs].Data;
            var aboveData = chunks[(surface + 1) / Cs].Data;
            int ground = belowData.GetBlockIdUnsafe(below);
            if (aboveData.GetBlockIdUnsafe(above) != 0 || aboveData.GetFluid(above) != 0 || belowData.GetFluid(below) != 0) return;
            if (inGround)
            {
                if (!isGround[ground]) return;
                belowData.SetBlockUnsafe(below, block.BlockId);
            }
            else
            {
                bool plant = block.BlockMaterial == EnumBlockMaterial.Plant;
                if (plant ? !isSoil[ground] : !sapi.World.Blocks[ground].SideSolid[BlockFacing.UP.Index]) return;
                aboveData[above] = block.BlockId;
            }
            Interlocked.Increment(ref StatSigns);
        }
    }
}

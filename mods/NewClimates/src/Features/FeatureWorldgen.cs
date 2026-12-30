using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NewClimates.Regions;
using NewClimates.Terrain;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace NewClimates.Features
{
    /// <summary>
    /// Everything that stands on the ground of a region: big trees, bones, mushrooms, vents, pools and plants. Runs in the
    /// Vegetation pass before the game's own plants (0.5). Neighbouring chunks are there by then, so a feature may reach
    /// up to 30 blocks from its middle.
    /// </summary>
    public class FeatureWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        class Entry
        {
            public FeatureDef Def;
            public FeatureBlocks Blocks;
            public Action<Brush, FeatureDef, FeatureBlocks, int, int, int> Build;
            public NormalizedSimplexNoise Noise;
            public string Name;
        }

        ICoreServerAPI sapi;
        ClimateWorldgen gen;
        Dictionary<ClimateDef, Entry[]> entries;
        Entry giantTree, vent, meteorite;
        LCGRandom rand;

        public long StatTicks, StatChunks;
        public readonly Dictionary<string, int> StatPlaced = new Dictionary<string, int>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.45;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ClimateWorldgen>();
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.ChunkColumnGeneration(OnChunk, EnumWorldGenPass.Vegetation, "standard");
        }

        void Init()
        {
            rand = new LCGRandom(sapi.WorldManager.SeedWorldgen + 71400);
            entries = new Dictionary<ClimateDef, Entry[]>();
            foreach (var def in gen.Climates) entries[def] = def.Features.Select((f, i) => Make(f, def.Code, i)).Where(e => e != null).ToArray();
            giantTree = Make(new FeatureDef
            {
                Type = "gianttree", Blocks = new[] { "log-grown-redwood-ud" }, Leaves = new[] { "leaves-grown-redwood", "leavesbranchy-grown-redwood" },
                Radius = new[] { 4.5f, 5.5f }, Height = new[] { 58f, 72f }
            }, "lone giant tree", 0);
            vent = Make(new FeatureDef
            {
                Type = "vent", Blocks = new[] { "rock-tuff", "rock-basalt" }, Extra = new[] { "newclimates:vent-fumarole" }, Leaves = new[] { "newclimates:sulfurcrust" },
                Radius = new[] { 1.5f, 3f }, Height = new[] { 1f, 2.5f }
            }, "volcano", 0);
            meteorite = Make(new FeatureDef { Type = "boulder", Blocks = new[] { "meteorite-iron" }, Radius = new[] { 1.2f, 2.4f } }, "crater", 0);
        }

        Entry Make(FeatureDef f, string climate, int index)
        {
            if (!Builders.ByName.TryGetValue(f.Type, out var build)) { Mod.Logger.Warning("Climate {0} asks for an unknown feature '{1}'", climate, f.Type); return null; }
            return new Entry
            {
                Def = f, Build = build, Name = climate + "/" + f.Type,
                Blocks = new FeatureBlocks(f, sapi, Mod.Logger, climate),
                Noise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1.0 / f.Scale, 0.5, sapi.WorldManager.SeedWorldgen + climate.GetHashCodeStable() + index * 17)
            };
        }

        void OnChunk(IChunkColumnGenerateRequest request)
        {
            Interlocked.Increment(ref StatChunks);
            long start = Stopwatch.GetTimestamp();
            try { Generate(request); }
            catch (Exception e) { gen.Report("Placing features", request, e); }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        void Generate(IChunkColumnGenerateRequest request)
        {
            var cc = gen.For(request.ChunkX, request.ChunkZ);
            if (cc == null || cc.Empty) return;
            var ba = gen.BlockAccessor;
            ba.BeginColumn();
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var terrainH = request.Chunks[0].MapChunk.WorldGenTerrainHeightMap;
            var brush = new Brush(sapi, ba, rand);

            foreach (var l in cc.Landmarks)
            {
                if (l.Kind == LandmarkKind.Volcano)
                {
                    // Sulphur vents scattered over the upper flanks.
                    int count = 3 + l.Seed % 5;
                    for (int i = 0; i < count; i++)
                    {
                        double angle = i * 2.4 + l.Seed, d = l.CraterRadius + 8 + (l.Radius * 0.6 - l.CraterRadius) * gen.Regions.Hash(l.Seed, i, 61);
                        Single(vent, brush, request, cc, terrainH, l.X + Math.Cos(angle) * d, l.Z + Math.Sin(angle) * d, i);
                    }
                }
                else Single(l.Kind == LandmarkKind.Crater ? meteorite : giantTree, brush, request, cc, terrainH, l.X, l.Z, 0);
            }

            foreach (var def in cc.Defs)
            {
                var list = entries[def];
                for (int k = 0; k < list.Length; k++)
                {
                    var e = list[k];
                    var f = e.Def;
                    rand.InitPositionSeed(request.ChunkX, request.ChunkZ, k + 1);
                    int tries = (int)f.PerChunk + (rand.NextFloat() < f.PerChunk % 1 ? 1 : 0);
                    for (; tries > 0; tries--)
                    {
                        int lx = rand.NextInt(Cs), lz = rand.NextInt(Cs), at = lz * Cs + lx, x = x0 + lx, z = z0 + lz;
                        var hit = cc.Hits[at];
                        if (hit.Def != def || hit.Strength < 0.35f + 0.6f * rand.NextFloat()) continue;
                        if (cc.Dry[at] < 0.5f && f.Type != "plants") continue;
                        if (f.NoiseMin > 0 || f.NoiseMax < 1)
                        {
                            double n = e.Noise.Noise(x, z);
                            if (n < f.NoiseMin || n > f.NoiseMax) continue;
                        }
                        int y = terrainH[at];
                        if (y > ba.MapSizeY - 30 || !Suits(ba, f, x, y, z, terrainH, lx, lz)) continue;
                        Run(e, brush, x, y, z);
                    }
                }
            }
        }

        /// <summary>Places a landmark's feature if its middle lies in this chunk.</summary>
        void Single(Entry e, Brush brush, IChunkColumnGenerateRequest request, ChunkClimates cc, ushort[] terrainH, double x, double z, int salt)
        {
            int lx = (int)Math.Floor(x) - request.ChunkX * Cs, lz = (int)Math.Floor(z) - request.ChunkZ * Cs;
            if (lx < 0 || lz < 0 || lx >= Cs || lz >= Cs) return;
            int y = terrainH[lz * Cs + lx];
            if (y < gen.SeaLevel - 1 || cc.Dry[lz * Cs + lx] < 0.3f) return;
            rand.InitPositionSeed(request.ChunkX, request.ChunkZ, 999 + salt);
            Run(e, brush, (int)Math.Floor(x), y, (int)Math.Floor(z));
        }

        bool Suits(IBlockAccessor ba, FeatureDef f, int x, int y, int z, ushort[] h, int lx, int lz)
        {
            var pos = new BlockPos(x, y + 1, z, Dimensions.NormalWorld);
            int depth = 0;
            while (depth <= f.MaxDepth && ba.GetBlock(pos, BlockLayersAccess.Fluid).IsLiquid()) { depth++; pos.Y++; }
            bool wet = depth > 0;
            if (f.On == "land" && wet || f.On == "water" && !wet) return false;
            if (wet && f.On != "any" && (depth < f.MinDepth || depth > f.MaxDepth)) return false;
            if (!wet && ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Solid).Id == 0) return false;
            int near = h[Math.Min(Cs - 1, lz + 2) * Cs + Math.Min(Cs - 1, lx + 2)], back = h[Math.Max(0, lz - 2) * Cs + Math.Max(0, lx - 2)];
            return Math.Abs(near - y) <= f.MaxSlope && Math.Abs(back - y) <= f.MaxSlope;
        }

        void Run(Entry e, Brush brush, int x, int y, int z)
        {
            brush.Placed = 0;
            e.Build(brush, e.Def, e.Blocks, x, y, z);
            if (brush.Placed == 0) return;
            StatPlaced.TryGetValue(e.Name, out int n);
            StatPlaced[e.Name] = n + 1;
        }
    }

    /// <summary>The blocks a feature names, looked up once.</summary>
    public class FeatureBlocks
    {
        public readonly Block[] Main, Extra, Leaves;
        public readonly Block Liquid;
        /// <summary>Looked up on first use: the game loads its trees after this mod sets up.</summary>
        public ITreeGenerator[] Trees => trees.Value;
        readonly System.Lazy<ITreeGenerator[]> trees;

        public FeatureBlocks(FeatureDef f, ICoreServerAPI api, ILogger log, string climate)
        {
            Block[] Get(string[] codes) => (codes ?? new string[0]).Select(c => One(c)).Where(b => b != null).ToArray();
            Block One(string c)
            {
                var b = api.World.GetBlock(new AssetLocation(c));
                if (b == null) log.Warning("Climate {0}: the {1} feature uses the block '{2}', which doesn't exist", climate, f.Type, c);
                return b;
            }
            Main = Get(f.Blocks);
            Extra = Get(f.Extra);
            Leaves = Get(f.Leaves);
            Liquid = f.Liquid == null ? null : One(f.Liquid);
            trees = new System.Lazy<ITreeGenerator[]>(() => (f.Trees ?? new string[0]).Select(t =>
            {
                if (api.World.TreeGenerators.TryGetValue(new AssetLocation(t), out var g)) return g;
                log.Warning("Climate {0} uses the tree '{1}', which doesn't exist", climate, t);
                return null;
            }).Where(t => t != null).ToArray());
        }
    }

    /// <summary>Places blocks for features: into air and plants only, unless told to dig.</summary>
    public class Brush
    {
        public readonly ICoreServerAPI Api;
        public readonly IWorldGenBlockAccessor Ba;
        public readonly LCGRandom Rand;
        public int Placed;
        readonly BlockPos pos = new BlockPos(Dimensions.NormalWorld);

        public Brush(ICoreServerAPI api, IWorldGenBlockAccessor ba, LCGRandom rand) { Api = api; Ba = ba; Rand = rand; }

        public float Range(float[] r) => r[0] + (r[1] - r[0]) * Rand.NextFloat();
        public Block Any(Block[] blocks) => blocks.Length == 0 ? null : blocks[Rand.NextInt(blocks.Length)];
        public Block At(int x, int y, int z) => Ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Solid);
        public Block FluidAt(int x, int y, int z) => Ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Fluid);

        public bool Open(int x, int y, int z)
        {
            var b = At(x, y, z);
            return b.Id == 0 || b.Replaceable >= 5000 || b.BlockMaterial is EnumBlockMaterial.Leaves or EnumBlockMaterial.Plant;
        }

        /// <summary>Solid blocks push water out; others leave it.</summary>
        public void Put(int x, int y, int z, Block block, bool dig = false)
        {
            if (block == null || y < 2 || y >= Ba.MapSizeY - 2) return;
            if (!dig && !Open(x, y, z)) return;
            Ba.SetBlock(block.Id, pos.Set(x, y, z), BlockLayersAccess.Solid);
            if (block.SideSolid[BlockFacing.UP.Index] && Ba.GetBlock(pos, BlockLayersAccess.Fluid).Id != 0) Ba.SetBlock(0, pos, BlockLayersAccess.Fluid);
            Placed++;
        }

        public void Clear(int x, int y, int z, Block fluid = null)
        {
            Ba.SetBlock(0, pos.Set(x, y, z), BlockLayersAccess.Solid);
            Ba.SetBlock(fluid?.Id ?? 0, pos, BlockLayersAccess.Fluid);
        }

        /// <summary>The top solid ground near a height, or -1.</summary>
        public int Ground(int x, int y, int z, int reach = 8)
        {
            for (int k = y + reach; k >= y - reach && k > 1; k--) if (!Open(x, k, z)) return k;
            return -1;
        }

        public void Ball(double cx, double cy, double cz, double r, Block block, double squash = 1, bool dig = false, float gaps = 0)
        {
            int n = (int)Math.Ceiling(r);
            for (int dy = -n; dy <= n; dy++)
                for (int dx = -n; dx <= n; dx++)
                    for (int dz = -n; dz <= n; dz++)
                    {
                        if (dx * dx + dy * dy * squash * squash + dz * dz > r * r + 0.3) continue;
                        if (gaps > 0 && Rand.NextFloat() < gaps) continue;
                        Put((int)Math.Floor(cx) + dx, (int)Math.Floor(cy) + dy, (int)Math.Floor(cz) + dz, block, dig);
                    }
        }

        /// <summary>A thick line. Blocks are lying variants when the line is more level than steep: {upright, north-south, west-east}.</summary>
        public void Line(double x0, double y0, double z0, double x1, double y1, double z1, double r0, double r1, Block[] log)
        {
            double dx = x1 - x0, dy = y1 - y0, dz = z1 - z0, len = Math.Sqrt(dx * dx + dy * dy + dz * dz);
            Block block = log[0];
            if (log.Length >= 3 && Math.Abs(dy) < Math.Max(Math.Abs(dx), Math.Abs(dz))) block = Math.Abs(dx) > Math.Abs(dz) ? log[2] : log[1];
            int steps = Math.Max(1, (int)(len * 1.6));
            for (int i = 0; i <= steps; i++)
            {
                double t = i / (double)steps, r = r0 + (r1 - r0) * t, x = x0 + dx * t, y = y0 + dy * t, z = z0 + dz * t;
                if (r < 0.8) Put((int)Math.Floor(x), (int)Math.Floor(y), (int)Math.Floor(z), block);
                else Ball(x, y, z, r, block);
            }
        }
    }
}

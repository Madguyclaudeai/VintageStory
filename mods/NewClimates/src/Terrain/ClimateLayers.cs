using System;
using System.Collections.Generic;
using System.Linq;
using NewClimates.Regions;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace NewClimates.Terrain
{
    /// <summary>A run of blocks written as "code*thickness" in the climate files.</summary>
    public class LayerList
    {
        public readonly int[] Ids;
        /// <summary>Whether the top block feeds plants.</summary>
        public readonly bool Fertile;

        LayerList(int[] ids, bool fertile) { Ids = ids; Fertile = fertile; }

        public static LayerList Read(string[] texts, IWorldAccessor world, ILogger log, string where)
        {
            var ids = new List<int>();
            foreach (string text in texts ?? new string[0])
            {
                int star = text.LastIndexOf('*');
                string code = star > 0 ? text.Substring(0, star) : text;
                int count = star > 0 && int.TryParse(text.Substring(star + 1), out int c) ? c : 1;
                var block = world.GetBlock(new AssetLocation(code));
                if (block == null) { log.Warning("Climate {0} uses the block '{1}', which doesn't exist", where, code); continue; }
                for (int k = 0; k < count; k++) ids.Add(block.Id);
            }
            return ids.Count == 0 ? null : new LayerList(ids.ToArray(), world.Blocks[ids[0]].Fertility > 0);
        }
    }

    /// <summary>Gives regions and volcanoes their own rock, right after the game's rock layers (0.1) and before caves and ores.</summary>
    public class ClimateRock : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        ClimateWorldgen gen;
        Dictionary<ClimateDef, LayerList> bands;
        SimplexNoise bendNoise;
        int basalt, scoria, tuff, obsidian, suevite;
        bool[] stone;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.11;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ClimateWorldgen>();
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.ChunkColumnGeneration(OnChunk, EnumWorldGenPass.Terrain, "standard");
        }

        void Init()
        {
            int Id(string code) => sapi.World.GetBlock(new AssetLocation(code))?.Id ?? 0;
            basalt = Id("rock-basalt"); scoria = Id("rock-scoria"); tuff = Id("rock-tuff"); obsidian = Id("rock-obsidian"); suevite = Id("rock-suevite");
            stone = new bool[sapi.World.Blocks.Count];
            foreach (var b in sapi.World.Blocks) if (b?.Code != null) stone[b.Id] = b.BlockMaterial == EnumBlockMaterial.Stone && b.Id != 0;
            bendNoise = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 90.0, 1 / 30.0 }, sapi.WorldManager.SeedWorldgen + 71301);
            bands = new Dictionary<ClimateDef, LayerList>();
            foreach (var def in gen.Climates.Where(d => d.Rock != null))
            {
                var list = LayerList.Read(def.Rock.Bands, sapi.World, Mod.Logger, def.Code);
                if (list != null) bands[def] = list;
            }
        }

        void OnChunk(IChunkColumnGenerateRequest request)
        {
            try
            {
                var cc = gen.For(request.ChunkX, request.ChunkZ);
                if (cc == null || cc.Empty) return;
                var chunks = request.Chunks;
                var terrainH = chunks[0].MapChunk.WorldGenTerrainHeightMap;
                for (int lz = 0; lz < Cs; lz++)
                    for (int lx = 0; lx < Cs; lx++)
                    {
                        int at = lz * Cs + lx, x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz, ground = terrainH[at];
                        var def = cc.Hits[at].Def;
                        double roll = Roll(x, z);
                        if (def != null && bands.TryGetValue(def, out var list) && cc.Hits[at].Strength > 0.25 + 0.5 * roll)
                        {
                            int shift = (int)Math.Round(def.Rock.Bend * bendNoise.Noise(x, z));
                            for (int y = Math.Max(2, ground - def.Rock.Depth); y <= ground; y++)
                                Swap(chunks, lx, y, lz, list.Ids[GameMath.Mod(y + shift, list.Ids.Length)]);
                        }
                        foreach (var l in cc.Landmarks) Stand(l, chunks, lx, lz, x, z, ground, roll);
                    }
            }
            catch (Exception e) { gen.Report("Placing rock", request, e); }
        }

        void Stand(Landmark l, IServerChunk[] chunks, int lx, int lz, int x, int z, int ground, double roll)
        {
            if (l.Kind == LandmarkKind.GiantTree) return;
            float d = l.Distance(x, z, gen.Bend);
            if (l.Kind == LandmarkKind.Crater)
            {
                if (d > l.CraterRadius * (1.05f + 0.15f * (float)roll)) return;
                for (int y = ground - 7; y <= ground; y++) Swap(chunks, lx, y, lz, suevite);
                return;
            }
            float t = d / l.Radius;
            if (t >= 0.85f + 0.12f * (float)roll) return;
            // The cone itself, and a throat of hard rock below the crater.
            int bottom = d < l.CraterRadius * 0.7f ? Math.Max(4, (int)l.Ground - 70) : (int)l.Ground - 6;
            double flow = bendNoise.Noise(l.X + (x - l.X) / Math.Max(1, d) * 60, l.Z + (z - l.Z) / Math.Max(1, d) * 60);
            for (int y = Math.Max(2, bottom); y <= ground; y++)
            {
                int depth = ground - y, id = basalt;
                if (d < l.CraterRadius) id = l.Top == VolcanoTop.Lava && depth < 2 ? obsidian : basalt;
                else if (depth < 3) id = flow > 0.15 ? basalt : t < 0.35f ? scoria : tuff;
                else if ((y + (int)(t * 40)) % 11 < 3) id = tuff;
                Swap(chunks, lx, y, lz, id);
            }
        }

        void Swap(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            if (y < 2 || id == 0) return;
            var data = chunks[y / Cs].Data;
            int idx = ClimateWorldgen.Index(lx, y, lz);
            if (stone[data.GetBlockIdUnsafe(idx)]) data.SetBlockUnsafe(idx, id);
        }

        public static double Roll(int x, int z) => (GameMath.MurmurHash3(x, 77, z) & 0xffff) / 65536.0;
    }

    /// <summary>The top of the ground: mud, salt, ash and so on. Runs after the game's soil and sand (0.4) and Terrain Overhaul's repair of it (0.401).</summary>
    public class ClimateGround : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        class Entry
        {
            public GroundDef Def;
            public LayerList Layers;
            public NormalizedSimplexNoise Noise;
        }

        ICoreServerAPI sapi;
        ClimateWorldgen gen;
        Dictionary<ClimateDef, Entry[]> entries;
        int lava, water, soil, ash, cinder;
        bool[] plant, loose;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.42;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<ClimateWorldgen>();
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.MapRegionGeneration(gen.OnMapRegion, "standard");
            api.Event.ChunkColumnGeneration(OnChunk, EnumWorldGenPass.Terrain, "standard");
        }

        void Init()
        {
            int Id(string code) => sapi.World.GetBlock(new AssetLocation(code))?.Id ?? 0;
            lava = Id("lava-still-7"); water = Id("water-still-7"); soil = Id("soil-high-normal"); ash = Id("newclimates:volcanicash"); cinder = Id("newclimates:pumice");
            plant = new bool[sapi.World.Blocks.Count];
            loose = new bool[sapi.World.Blocks.Count];
            foreach (var b in sapi.World.Blocks)
            {
                if (b?.Code == null) continue;
                plant[b.Id] = b.BlockMaterial == EnumBlockMaterial.Plant;
                loose[b.Id] = b.BlockMaterial is EnumBlockMaterial.Soil or EnumBlockMaterial.Gravel or EnumBlockMaterial.Sand;
            }
            entries = new Dictionary<ClimateDef, Entry[]>();
            foreach (var def in gen.Climates)
                entries[def] = def.Ground.Select((g, i) => new Entry
                {
                    Def = g,
                    Layers = LayerList.Read(g.Layers, sapi.World, Mod.Logger, def.Code),
                    Noise = NormalizedSimplexNoise.FromDefaultOctaves(3, 1.0 / g.Scale, 0.55, sapi.WorldManager.SeedWorldgen + def.Code.GetHashCodeStable() + 40)
                }).Where(e => e.Layers != null).ToArray();
        }

        void OnChunk(IChunkColumnGenerateRequest request)
        {
            try
            {
                var cc = gen.For(request.ChunkX, request.ChunkZ);
                if (cc == null || cc.Empty) return;
                var chunks = request.Chunks;
                var mapChunk = chunks[0].MapChunk;
                ushort[] terrainH = mapChunk.WorldGenTerrainHeightMap, rainH = mapChunk.RainHeightMap;
                for (int lz = 0; lz < Cs; lz++)
                    for (int lx = 0; lx < Cs; lx++)
                    {
                        int at = lz * Cs + lx, x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz;
                        int ground = terrainH[at];
                        var hit = cc.Hits[at];
                        double roll = ClimateRock.Roll(x, z);
                        if (hit.Def != null && hit.Strength > 0.3 + 0.4 * roll) Cover(hit.Def, chunks, terrainH, lx, lz, x, z, ground);
                        foreach (var l in cc.Landmarks) CoverLandmark(l, chunks, terrainH, rainH, lx, lz, x, z, ground, roll);
                    }
            }
            catch (Exception e) { gen.Report("Covering the ground", request, e); }
        }

        static int Slope(ushort[] h, int lx, int lz)
        {
            int c = h[lz * Cs + lx], s = 0;
            if (lx > 0) s = Math.Max(s, Math.Abs(c - h[lz * Cs + lx - 1]));
            if (lx < Cs - 1) s = Math.Max(s, Math.Abs(c - h[lz * Cs + lx + 1]));
            if (lz > 0) s = Math.Max(s, Math.Abs(c - h[(lz - 1) * Cs + lx]));
            if (lz < Cs - 1) s = Math.Max(s, Math.Abs(c - h[(lz + 1) * Cs + lx]));
            return s;
        }

        void Cover(ClimateDef def, IServerChunk[] chunks, ushort[] terrainH, int lx, int lz, int x, int z, int ground)
        {
            var above = chunks[(ground + 1) / Cs].Data;
            int aboveIdx = ClimateWorldgen.Index(lx, ground + 1, lz), fluid = above.GetFluid(aboveIdx);
            if (fluid != 0 && sapi.World.Blocks[fluid].Code.Domain != "game") return;   // a river's bed is its own
            var here = chunks[ground / Cs].Data;
            if (here.GetBlockIdUnsafe(ClimateWorldgen.Index(lx, ground, lz)) == 0) return;   // a cave mouth
            bool wet = fluid != 0;
            int slope = Slope(terrainH, lx, lz);

            if (def.BareCliffs && !wet && slope >= 3)
            {
                Bare(chunks, lx, lz, ground);
                return;
            }
            foreach (var e in entries[def])
            {
                var g = e.Def;
                if (g.On == "land" && wet || g.On == "water" && !wet || slope < g.MinSlope || slope > g.MaxSlope) continue;
                if (g.NoiseMin > 0 || g.NoiseMax < 1)
                {
                    double n = e.Noise.Noise(x, z);
                    if (n < g.NoiseMin || n > g.NoiseMax) continue;
                }
                for (int k = 0; k < e.Layers.Ids.Length && ground - k > 1; k++) Put(chunks, lx, ground - k, lz, e.Layers.Ids[k]);
                if (g.Clear && !wet && plant[above.GetBlockIdUnsafe(aboveIdx)]) above.SetBlockUnsafe(aboveIdx, 0);
                return;
            }
        }

        /// <summary>Takes soil, sand and gravel off a cliff and shows the rock under it.</summary>
        void Bare(IServerChunk[] chunks, int lx, int lz, int ground)
        {
            int rock = 0;
            for (int y = ground; y > ground - 8 && y > 1; y--)
            {
                int id = chunks[y / Cs].Data.GetBlockIdUnsafe(ClimateWorldgen.Index(lx, y, lz));
                if (id != 0 && !loose[id]) { rock = id; break; }
            }
            if (rock == 0) return;
            for (int y = ground; y > ground - 8 && y > 1; y--)
            {
                var data = chunks[y / Cs].Data;
                int idx = ClimateWorldgen.Index(lx, y, lz);
                if (loose[data.GetBlockIdUnsafe(idx)]) data.SetBlockUnsafe(idx, rock);
            }
            var above = chunks[(ground + 1) / Cs].Data;
            int a = ClimateWorldgen.Index(lx, ground + 1, lz);
            if (plant[above.GetBlockIdUnsafe(a)]) above.SetBlockUnsafe(a, 0);
        }

        void CoverLandmark(Landmark l, IServerChunk[] chunks, ushort[] terrainH, ushort[] rainH, int lx, int lz, int x, int z, int ground, double roll)
        {
            if (l.Kind == LandmarkKind.GiantTree) return;
            float d = l.Distance(x, z, gen.Bend);
            if (l.Kind == LandmarkKind.Crater)
            {
                if (d < l.CraterRadius * (0.9f + 0.2f * (float)roll)) Bare(chunks, lx, lz, ground);
                return;
            }
            float t = d / l.Radius;
            if (t >= 1) return;
            int liquid = l.Top == VolcanoTop.Lava ? lava : l.Top == VolcanoTop.Lake ? water : 0;
            if (d <= l.CraterRadius)
            {
                // Solid crater floor, whatever caves did below it, and its lake.
                int bed = sapi.World.GetBlock(new AssetLocation(l.Top == VolcanoTop.Lava ? "rock-obsidian" : "rock-basalt")).Id;
                for (int y = l.Floor - 3; y <= l.Floor; y++) Put(chunks, lx, y, lz, bed);
                for (int y = l.Floor + 1; y < l.Floor + 40 && y < chunks.Length * Cs; y++)
                {
                    var data = chunks[y / Cs].Data;
                    int idx = ClimateWorldgen.Index(lx, y, lz);
                    data.SetBlockUnsafe(idx, 0);
                    data.SetFluid(idx, liquid != 0 && y <= l.Fill ? liquid : 0);
                }
                terrainH[lz * Cs + lx] = (ushort)l.Floor;
                rainH[lz * Cs + lx] = (ushort)l.Fill;
                return;
            }
            // Keep the ring around the lake whole.
            if (d < l.CraterRadius + 5)
                for (int y = l.Floor - 3; y <= Math.Min(ground, l.Fill + 2); y++) Put(chunks, lx, y, lz, RockOr(chunks, lx, y, lz));

            // The lowest part of the crater wall lies under the lake too.
            if (liquid != 0 && ground < l.Fill && ground >= l.Floor && d < l.CraterRadius + 14)
            {
                for (int y = ground + 1; y <= l.Fill; y++)
                {
                    var data = chunks[y / Cs].Data;
                    int idx = ClimateWorldgen.Index(lx, y, lz);
                    data.SetBlockUnsafe(idx, 0);
                    data.SetFluid(idx, liquid);
                }
                rainH[lz * Cs + lx] = (ushort)l.Fill;
                Bare(chunks, lx, lz, ground);
                return;
            }

            // Bare rock at the top, ash and cinders lower down, then deep fertile soil on the old flows at the foot.
            if (t < 0.32f + 0.1f * roll) { Bare(chunks, lx, lz, ground); return; }
            int slope = Slope(terrainH, lx, lz);
            if (slope >= 4) { Bare(chunks, lx, lz, ground); return; }
            if (ground < gen.SeaLevel - 1) return;
            int cover = t < 0.62f + 0.12f * roll ? (roll < 0.12 ? cinder : ash) : t < 0.85f ? soil : 0;
            if (cover == 0) return;
            Put(chunks, lx, ground, lz, cover);
            if (cover != soil)
            {
                Put(chunks, lx, ground - 1, lz, ash);
                var above = chunks[(ground + 1) / Cs].Data;
                int a = ClimateWorldgen.Index(lx, ground + 1, lz);
                if (plant[above.GetBlockIdUnsafe(a)]) above.SetBlockUnsafe(a, 0);
            }
        }

        int RockOr(IServerChunk[] chunks, int lx, int y, int lz)
        {
            int id = chunks[y / Cs].Data.GetBlockIdUnsafe(ClimateWorldgen.Index(lx, y, lz));
            return id != 0 && !loose[id] && !plant[id] ? id : sapi.World.GetBlock(new AssetLocation("rock-basalt")).Id;
        }

        static void Put(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            if (id == 0 || y < 1) return;
            var data = chunks[y / Cs].Data;
            int idx = ClimateWorldgen.Index(lx, y, lz);
            data.SetBlockUnsafe(idx, id);
            data.SetFluid(idx, 0);
        }
    }
}

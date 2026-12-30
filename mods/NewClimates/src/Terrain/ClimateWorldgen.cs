using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using NewClimates.Regions;
using Newtonsoft.Json;
using OverhaulCore.Routing;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace NewClimates.Terrain
{
    /// <summary>The climates of one chunk column, worked out once and shared by all steps.</summary>
    public class ChunkClimates
    {
        public const int Cs = GlobalConstants.ChunkSize;
        public readonly RegionMap.Hit[] Hits = new RegionMap.Hit[Cs * Cs];
        /// <summary>0 next to a planned river, 1 away from it.</summary>
        public readonly float[] Dry = new float[Cs * Cs];
        public List<Landmark> Landmarks;
        /// <summary>The climates here, in a fixed order.</summary>
        public List<ClimateDef> Defs = new List<ClimateDef>();
        public bool Empty => Defs.Count == 0 && Landmarks.Count == 0;
    }

    /// <summary>
    /// Sets up the region map and reshapes new chunks right after the game's own terrain (0) and Terrain Overhaul's
    /// valleys (0.02), before River Currents digs its beds (0.05) and rock layers, caves, ores and soil are made.
    /// </summary>
    public class ClimateWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        const string SaveKey = "newclimates:layout";

        class SavedLayout
        {
            public NewClimatesConfig Layout;
            public string[] Climates;
        }

        ICoreServerAPI sapi;
        RiverRouting routing;
        ModSystemWorldGenStructures structures;
        List<ClimateDef> allDefs = new List<ClimateDef>();
        readonly Dictionary<ClimateDef, Shape> shapes = new Dictionary<ClimateDef, Shape>();
        readonly ConcurrentDictionary<long, ChunkClimates> cache = new ConcurrentDictionary<long, ChunkClimates>();
        readonly ConcurrentDictionary<long, bool> storyChunks = new ConcurrentDictionary<long, bool>();
        readonly object initLock = new object();
        SimplexNoise bend;
        RiverDistance rivers;
        int rockId, waterId, sea;
        IWorldGenBlockAccessor blockAccessor;

        public long StatChunks, StatChanged, StatErrors, StatTicks;
        public string LastError;

        /// <summary>Null until the game's world generator is ready.</summary>
        public RegionMap Regions { get; private set; }
        public LandmarkMap Landmarks { get; private set; }
        public NewClimatesConfig Layout { get; private set; }
        public int SeaLevel => sea;
        public SimplexNoise Bend => bend;
        public IWorldGenBlockAccessor BlockAccessor => blockAccessor;
        public IEnumerable<ClimateDef> Climates => allDefs;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.03;

        public override void AssetsFinalize(ICoreAPI api)
        {
            foreach (var asset in api.Assets.GetMany("config/climates/"))
            {
                try
                {
                    var def = asset.ToObject<ClimateDef>();
                    if (def.Code == null) throw new Exception("it has no code");
                    allDefs.Add(def);
                }
                catch (Exception e) { Mod.Logger.Error("Climate file {0} can't be used: {1}", asset.Location, e.Message); }
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            routing = api.ModLoader.GetModSystem<RiverRouting>();
            structures = api.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            LoadLayout();
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = p.GetBlockAccessor(true));
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
        }

        /// <summary>A world keeps the layout it was started with: other settings or new climates would cut seams through it.</summary>
        void LoadLayout()
        {
            var config = sapi.ModLoader.GetModSystem<NewClimatesModSystem>().Config;
            SavedLayout saved = null;
            try
            {
                var data = sapi.WorldManager.SaveGame.GetData(SaveKey);
                if (data != null) saved = JsonConvert.DeserializeObject<SavedLayout>(SerializerUtil.Deserialize<string>(data));
            }
            catch (Exception e) { Mod.Logger.Warning("This world's climate layout can't be read, using the current settings: {0}", e.Message); }

            if (saved?.Layout == null || saved.Climates == null)
            {
                var disabled = config.Disabled ?? new string[0];
                saved = new SavedLayout { Layout = config, Climates = allDefs.Select(d => d.Code).Where(c => !disabled.Contains(c)).ToArray() };
                sapi.WorldManager.SaveGame.StoreData(SaveKey, SerializerUtil.Serialize(JsonConvert.SerializeObject(saved)));
            }
            Layout = saved.Layout;
            allDefs = allDefs.Where(d => saved.Climates.Contains(d.Code)).ToList();
            foreach (string gone in saved.Climates.Where(c => allDefs.All(d => d.Code != c)))
                Mod.Logger.Warning("This world was started with the climate '{0}', which isn't installed any more. New land may not line up.", gone);
        }

        public bool EnsureReady()
        {
            if (Regions != null) return true;
            lock (initLock)
            {
                if (Regions != null) return true;
                if (!routing.EnsureReady()) return false;
                long seed = sapi.WorldManager.SeedWorldgen;
                var terrain = routing.Terrain;
                sea = terrain.SeaLevel;
                rockId = GlobalConfig.GetInstance(sapi).defaultRockId;
                waterId = GlobalConfig.GetInstance(sapi).waterBlockId;
                bend = new SimplexNoise(new[] { 0.7, 0.3 }, new[] { 1 / 28.0, 1 / 11.0 }, seed + 71200);
                bool useRivers = sapi.ModLoader.IsModEnabled("rivercurrents") || sapi.ModLoader.IsModEnabled("terrainoverhaul");
                rivers = useRivers ? new RiverDistance(routing.Planner) : null;
                foreach (var def in allDefs)
                    if (def.Shape != null) shapes[def] = Shape.Create(def.Shape, sea, seed + def.Code.GetHashCodeStable());
                var regions = new RegionMap(terrain, Layout, allDefs, seed, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeZ);
                Landmarks = new LandmarkMap(regions, terrain, rivers, Layout, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeZ, sapi.WorldManager.MapSizeY,
                    (x, z) => structures?.GetIntersectingStructure((int)x, (int)z, -1) != null);
                Regions = regions;
                return true;
            }
        }

        /// <summary>The climates of a chunk; null when the generator isn't ready.</summary>
        public ChunkClimates For(int chunkX, int chunkZ)
        {
            if (!EnsureReady()) return null;
            long key = RiverPlanner.Key(chunkX, chunkZ);
            if (cache.TryGetValue(key, out var cc)) return cc;
            cc = Build(chunkX, chunkZ);
            if (cache.Count > 3000) cache.Clear();
            cache[key] = cc;
            return cc;
        }

        ChunkClimates Build(int chunkX, int chunkZ)
        {
            int x0 = chunkX * Cs, z0 = chunkZ * Cs;
            var cc = new ChunkClimates { Landmarks = Landmarks.Near(x0, z0, x0 + Cs, z0 + Cs) };
            float s00 = StoryFade(chunkX, chunkZ), s10 = StoryFade(chunkX + 1, chunkZ), s01 = StoryFade(chunkX, chunkZ + 1), s11 = StoryFade(chunkX + 1, chunkZ + 1);
            const int step = 8, n = Cs / step + 1;
            var river = new float[n * n];
            for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++) river[j * n + i] = rivers?.At(x0 + i * step, z0 + j * step) ?? RiverDistance.Far;

            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int at = lz * Cs + lx;
                    var hit = Regions.At(x0 + lx + 0.5, z0 + lz + 0.5);
                    hit.Strength *= GameMath.BiLerp(s00, s10, s01, s11, lx / (float)Cs, lz / (float)Cs);
                    cc.Hits[at] = hit;
                    int i = lx / step, j = lz / step;
                    float d = GameMath.BiLerp(river[j * n + i], river[j * n + i + 1], river[(j + 1) * n + i], river[(j + 1) * n + i + 1], lx % step / (float)step, lz % step / (float)step);
                    cc.Dry[at] = RegionMap.Smooth(20, 75, d);
                    if (hit.Def != null && !cc.Defs.Contains(hit.Def)) cc.Defs.Add(hit.Def);
                }
            cc.Defs.Sort((a, b) => string.CompareOrdinal(a.Code, b.Code));
            return cc;
        }

        /// <summary>0 at chunk corners close to a story location. Corners are shared, which keeps the fade seamless.</summary>
        float StoryFade(int cx, int cz)
        {
            if (structures == null) return 1;
            long key = RiverPlanner.Key(cx, cz);
            if (!storyChunks.TryGetValue(key, out bool near))
            {
                for (int dx = -48; dx <= 48 && !near; dx += 16)
                    for (int dz = -48; dz <= 48 && !near; dz += 16)
                        near = structures.GetIntersectingStructure(cx * Cs + dx, cz * Cs + dz, -1) != null;
                if (storyChunks.Count > 100000) storyChunks.Clear();
                storyChunks[key] = near;
            }
            return near ? 0 : 1;
        }

        /// <summary>Adjusts the game's own climate and forest maps, so its grass, plants, trees, springs and animals fit the region.
        /// Hooked up by ClimateGround: the game makes these maps at order 0.1, after this system starts.</summary>
        public void OnMapRegion(IMapRegion region, int regionX, int regionZ, ITreeAttribute chunkGenParams = null)
        {
            if (!EnsureReady()) { Mod.Logger.Error("Map region {0},{1} came before the world generator was ready; its climate maps stay as they are.", regionX, regionZ); return; }
            int size = sapi.WorldManager.RegionSize;
            Adjust(region.ClimateMap, regionX, regionZ, size, (value, hit) =>
            {
                var m = hit.Def.Maps;
                int temp = (value >> 16) & 0xff, rain = (value >> 8) & 0xff, geo = value & 0xff;
                rain = Mix(rain, m.Rain, hit.Strength);
                geo = Mix(geo, m.GeologicActivity, hit.Strength);
                return (value & unchecked((int)0xff000000)) | (temp << 16) | (rain << 8) | geo;
            });
            Adjust(region.ForestMap, regionX, regionZ, size, (value, hit) => Mix(value, hit.Def.Maps.Forest, hit.Strength));
            Adjust(region.ShrubMap, regionX, regionZ, size, (value, hit) => Mix(value, hit.Def.Maps.Shrubs, hit.Strength));
            region.DirtyForSaving = true;
        }

        static int Mix(int value, float? to, float strength) => to == null ? value : GameMath.Clamp((int)Math.Round(value + (to.Value * 255 - value) * strength), 0, 255);

        void Adjust(IntDataMap2D map, int regionX, int regionZ, int size, System.Func<int, RegionMap.Hit, int> change)
        {
            double pixel = (double)size / map.InnerSize;
            for (int j = 0; j < map.Size; j++)
                for (int i = 0; i < map.Size; i++)
                {
                    double x = regionX * (double)size + (i - map.TopLeftPadding) * pixel, z = regionZ * (double)size + (j - map.TopLeftPadding) * pixel;
                    var hit = Regions.At(x, z);
                    if (hit.Def != null) map.Data[j * map.Size + i] = change(map.Data[j * map.Size + i], hit);
                }
        }

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            Interlocked.Increment(ref StatChunks);
            long start = Stopwatch.GetTimestamp();
            try { Generate(request); }
            catch (Exception e) { Report("Shaping the land", request, e); }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        public void Report(string what, IChunkColumnGenerateRequest request, Exception e)
        {
            Interlocked.Increment(ref StatErrors);
            LastError = e.ToString();
            Mod.Logger.Error("{0} failed in chunk {1},{2}: {3}", what, request.ChunkX, request.ChunkZ, e);
        }

        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        public static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        void Generate(IChunkColumnGenerateRequest request)
        {
            var cc = For(request.ChunkX, request.ChunkZ);
            if (cc == null || cc.Empty) return;
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var chunks = request.Chunks;
            int top = chunks.Length * Cs - 12;
            var mapChunk = chunks[0].MapChunk;
            ushort[] terrainH = mapChunk.WorldGenTerrainHeightMap, rainH = mapChunk.RainHeightMap;
            bool changed = false;

            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int at = lz * Cs + lx, ground = terrainH[at], x = x0 + lx, z = z0 + lz;
                    float h = ground;
                    var hit = cc.Hits[at];
                    Shape shape = null;
                    float strength = hit.Strength * cc.Dry[at];
                    if (hit.Def != null && strength > 0 && shapes.TryGetValue(hit.Def, out shape))
                        h = ground + (shape.Height(x, z, ground, hit.Cell) - ground) * strength;
                    foreach (var l in cc.Landmarks) h = Apply(l, x, z, h, cc.Dry[at]);

                    int target = GameMath.Clamp((int)Math.Round(h), 3, top);
                    int fluid = ground < sea - 1 ? chunks[(sea - 1) / Cs].Data.GetFluid(Index(lx, sea - 1, lz)) : 0;
                    bool dryHole = ground < sea - 1 && fluid == 0;
                    int fill = 0;
                    if (target < sea - 1)
                    {
                        if (fluid != 0) fill = fluid;
                        else if (shape != null && shape.Fills)
                        {
                            // Where dry low ground starts just outside, the shore stands above the water.
                            if (strength > 0.5f) fill = sapi.World.GetBlock(new AssetLocation(hit.Def.Shape.Water))?.Id ?? waterId;
                            else if (strength > 0.2f || !dryHole) target = sea;
                        }
                        else if (!dryHole) target = Math.Min(ground, sea);
                    }
                    if (target == ground && (fill == 0 || fill == fluid)) continue;

                    for (int y = ground + 1; y <= target; y++) SetRock(chunks, lx, y, lz, rockId);
                    for (int y = target + 1; y <= ground; y++) SetRock(chunks, lx, y, lz, 0);
                    if (target < ground) SetRock(chunks, lx, target, lz, rockId);   // there may be a hollow just there
                    if (fill != 0)
                    {
                        int water = fill == GlobalConfig.GetInstance(sapi).lakeIceBlockId ? waterId : fill;
                        for (int y = target + 1; y < sea; y++) chunks[y / Cs].Data.SetFluid(Index(lx, y, lz), y == sea - 1 ? fill : water);
                    }
                    terrainH[at] = (ushort)target;
                    rainH[at] = (ushort)(fill != 0 ? sea - 1 : target);
                    changed = true;
                }
            if (!changed) return;
            Interlocked.Increment(ref StatChanged);
            ushort ymax = 0;
            for (int i = 0; i < rainH.Length; i++) ymax = Math.Max(ymax, rainH[i]);
            mapChunk.YMax = ymax;
        }

        static void SetRock(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            var data = chunks[y / Cs].Data;
            int idx = Index(lx, y, lz);
            data.SetFluid(idx, 0);
            data[idx] = id;
        }

        float Apply(Landmark l, int x, int z, float h, float dry)
        {
            if (l.Kind == LandmarkKind.GiantTree) return h;
            float d = l.Distance(x, z, bend);
            if (l.Kind == LandmarkKind.Volcano)
            {
                float t = d / l.Radius;
                if (t >= 1) return h;
                if (d <= l.CraterRadius) return l.Floor;
                float cone = l.Ground + l.Height * LandmarkMap.VolcanoProfile(t) + (float)bend.Noise(x * 2, z * 2) * 1.5f * Math.Min(1, (d - l.CraterRadius) / 12);
                float inner = l.Floor + (d - l.CraterRadius) * 2.2f;   // crater wall
                if (inner < cone && d < l.CraterRadius + 14) return inner;
                float w = 1 - RegionMap.Smooth(0.55f, 1, t);
                if (t > 0.6f) w *= dry;
                return Math.Max(h, h + (cone - h) * w);
            }
            float u = d / l.CraterRadius;
            if (u >= 1.5f) return h;
            if (u < 1)
            {
                float bowl = l.Floor + (l.Ground - l.Floor + l.Height * 0.3f) * u * u * u;
                if (u < 0.16f) bowl += l.Height * 0.25f * (1 - u / 0.16f);
                return bowl;
            }
            float rim = l.Ground + l.Height * 0.3f * (float)Math.Exp(-(u - 1) * (u - 1) / 0.03f);
            return h + (Math.Max(h, rim) - h) * (1 - RegionMap.Smooth(1.05f, 1.5f, u));
        }
    }
}

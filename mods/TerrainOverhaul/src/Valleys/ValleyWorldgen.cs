using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using OverhaulCore.Routing;
using TerrainOverhaul.Land;
using TerrainOverhaul.Water;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace TerrainOverhaul.Valleys
{
    /// <summary>
    /// Raises each new chunk column into its mountains and cuts its valleys right after GenTerra, while the ground is still
    /// plain rock. Rock
    /// layers, caves, ores, soil and plants are all made afterwards, so they follow the valley as if it had always been
    /// there. Runs before River Currents (0.05), which then only has to dig the river bed.
    /// </summary>
    public class ValleyWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;

        ICoreServerAPI sapi;
        TerrainOverhaulConfig config;
        RiverRouting routing;
        ModSystemWorldGenStructures structures;
        LandSystem land;
        ValleyField field;
        int rockId, waterId, saltWaterId;
        readonly object initLock = new object();
        readonly ConcurrentDictionary<long, float> cornerStrength = new ConcurrentDictionary<long, float>(PlaceKeys.Comparer);

        public long StatChunks, StatNotReady, StatWithValleys, StatColumns, StatLowered, StatRaised, StatErrors, StatMs, StatDried, StatLowGround;
        public string LastError;

        public ValleyField Field => this.field;
        public ValleyClimate Climate { get; private set; }
        /// <summary>Null until the first chunk, or when the game's own lakes are kept.</summary>
        public Hydrology Hydro { get; private set; }
        public RiverRouting Routing => routing;
        public WaterTable Groundwater { get; private set; }
        /// <summary>Null in worlds made before there were springs.</summary>
        public Springs Springs { get; private set; }

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After GenTerra (0), before River Currents (0.05) and the rock layers (0.1).
        public override double ExecuteOrder() => 0.02;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = TerrainOverhaulConfig.Load(api);
            land = api.ModLoader.GetModSystem<LandSystem>();
            routing = api.ModLoader.GetModSystem<RiverRouting>();
            structures = api.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            Climate = new ValleyClimate(config, () => routing.Terrain, api.WorldManager.SeedWorldgen, api.WorldManager.MapSizeY);
            if (config.Valleys) routing.Profile = Climate;

            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.Terrain, "standard");
            ValleyCommands.Register(api, this);
        }

        public bool EnsureReady()
        {
            if (field != null) return true;
            lock (initLock)
            {
                if (field != null) return true;
                if (!routing.EnsureReady()) return false;
                var blocks = GlobalConfig.GetInstance(sapi);
                rockId = blocks.defaultRockId;
                waterId = blocks.waterBlockId;
                saltWaterId = blocks.saltWaterBlockId;
                bool rivers = sapi.ModLoader.IsModEnabled("rivercurrents");
                long seed = sapi.WorldManager.SeedWorldgen;
                Groundwater = new WaterTable(routing.Terrain, config, seed);
                if (config.FedLakes) Hydro = new Hydrology(routing.Planner, routing.Terrain, config, seed, land.HasGroundwater && config.GroundwaterLakes ? Groundwater : null);
                var made = new ValleyField(routing.Planner, routing.Terrain, Climate, Hydro, config, seed, rivers);
                if (land.HasGroundwater && config.SpringShare > 0)
                    Springs = new Springs(Groundwater, made, (List<ValleyField.Segment> s, int x, int z, out bool lake, out Springs.Bed bed) => PlannedHeight(made, s, x, z, rivers, out lake, out bed),
                        (x, z) => CornerStrength(x / Cs, z / Cs) < 1 || CornerStrength(x / Cs + 1, z / Cs + 1) < 1, routing.Terrain.SeaLevel, seed, config.SpringShare);
                field = made;
                return true;
            }
        }

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            if (!config.Valleys && !config.FedLakes && land.Land == null) return;
            Interlocked.Increment(ref StatChunks);
            if (!EnsureReady()) { Interlocked.Increment(ref StatNotReady); return; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { Generate(request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                sapi.Logger.Error("[terrainoverhaul] Valley generation failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatMs, watch.ElapsedMilliseconds);
        }

        void Generate(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            var segments = config.Valleys ? field.Collect(x0, z0, x0 + Cs - 1, z0 + Cs - 1) : new List<ValleyField.Segment>();
            var shaper = land.Land;
            if (segments.Count == 0 && Hydro == null && shaper == null) return;
            if (segments.Count > 0) Interlocked.Increment(ref StatWithValleys);
            int sea = routing.Terrain.SeaLevel;

            float s00 = CornerStrength(request.ChunkX, request.ChunkZ), s10 = CornerStrength(request.ChunkX + 1, request.ChunkZ);
            float s01 = CornerStrength(request.ChunkX, request.ChunkZ + 1), s11 = CornerStrength(request.ChunkX + 1, request.ChunkZ + 1);

            var chunks = request.Chunks;
            var mapChunk = chunks[0].MapChunk;
            ushort[] terrainH = mapChunk.WorldGenTerrainHeightMap, rainH = mapChunk.RainHeightMap;
            int changed = 0;
            // The game's ground between whole blocks, only there when a mod wants to lay layers on it. Ours is stored in its place.
            var fine = PlannedGround.Read(mapChunk);
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int mapIndex = lz * Cs + lx;
                    int ground = terrainH[mapIndex];
                    float border = BorderStrength(request, lx, lz);
                    float strength = GameMath.BiLerp(s00, s10, s01, s11, lx / (float)Cs, lz / (float)Cs) * border;
                    bool isFine = fine != null && Math.Abs(fine[mapIndex] - ground) <= 0.51f;
                    float before = isFine ? fine[mapIndex] : ground;
                    float risen = shaper == null ? before : before + (shaper.Shape(x0 + lx, z0 + lz, before) - before) * border;
                    if (!isFine) risen = (float)Math.Round(risen);
                    float wetness = field.Wetness(x0 + lx, z0 + lz, strength);
                    float planned = field.FineHeight(segments, x0 + lx, z0 + lz, risen, wetness, strength);
                    int target = (int)Math.Round(planned);
                    if (fine != null) fine[mapIndex] = isFine ? planned : float.NaN;
                    if (wetness < Hydrology.RimHalfWidth) SealOrDry(chunks, lx, lz, ground, sea, wetness > -Hydrology.RimHalfWidth);
                    bool dry = wetness < 0;
                    if (dry && ground < sea - 1) { StatDried++; rainH[mapIndex] = (ushort)ground; changed++; }
                    if (dry && target < sea - 1) StatLowGround++;
                    if (target == ground) continue;

                    if (target > ground) { Raise(chunks, lx, lz, ground, target); StatRaised++; }
                    else { Lower(chunks, lx, lz, ground, target); StatLowered++; }
                    // Low ground between mountains that belongs to a lake: it was land before, so it has no water yet.
                    if (!dry && target < Math.Min(ground, sea - 1)) Flood(chunks, lx, lz, target, sea, routing.Terrain.Exact.Oceanicity(x0 + lx, z0 + lz) > 1 || land.SaltLakes?.IsSalty(x0 + lx, z0 + lz) == true ? saltWaterId : waterId);
                    terrainH[mapIndex] = (ushort)target;
                    // Lake beds stay under water.
                    rainH[mapIndex] = (ushort)(dry ? target : Math.Max(target, sea - 1));
                    changed++;
                }
            if (fine != null) PlannedGround.Write(mapChunk, fine);
            if (changed == 0) return;
            Interlocked.Add(ref StatColumns, changed);

            ushort ymax = 0;
            for (int i = 0; i < rainH.Length; i++) ymax = Math.Max(ymax, rainH[i]);
            mapChunk.YMax = ymax;
        }

        /// <summary>
        /// Groundwater at a column: the natural level, raised close to lakes, rivers at sea level and the sea, which soak the
        /// ground beside them.
        /// </summary>
        public float GroundwaterLevel(int x, int z)
        {
            float level = Groundwater.Natural(x, z);
            if (Hydro == null) return level;
            float steps = Hydro.StepsToWater(x, z);
            return steps >= 8 ? level : Math.Max(level, routing.Terrain.SeaLevel - 2 - 1.5f * steps);
        }

        /// <summary>Finished ground as planned, for laying out springs.</summary>
        int PlannedHeight(ValleyField field, List<ValleyField.Segment> segments, int x, int z, bool rivers, out bool lake, out Springs.Bed bed)
        {
            float wetness = field.Wetness(x, z);
            int h = field.NewHeight(segments, x, z, GroundBeforeValleys(x, z), wetness);
            lake = wetness >= 0 && h < routing.Terrain.SeaLevel - 1;
            // Only River Currents digs beds.
            bed = rivers ? ValleyField.BedAt(segments, x, z) : Springs.Bed.None;
            return h;
        }

        /// <summary>Planned ground with the mountains and plateaus on it, before valleys are cut.</summary>
        internal int GroundBeforeValleys(int x, int z)
        {
            int ground = routing.Terrain.Exact.Height(x, z);
            return land.Land == null ? ground : (int)Math.Round(land.Land.Shape(x, z, ground));
        }

        /// <summary>
        /// 0 at chunk corners close to a story location, 1 elsewhere, so valleys fade out before they reach one. Corners are
        /// shared by neighbouring chunks, which keeps the fade seamless.
        /// </summary>
        float CornerStrength(int cx, int cz)
        {
            if (structures == null) return 1;
            long key = RiverPlanner.Key(cx, cz);
            if (cornerStrength.TryGetValue(key, out float s)) return s;
            s = 1;
            for (int dx = -48; dx <= 48 && s > 0; dx += 16)
                for (int dz = -48; dz <= 48; dz += 16)
                    if (structures.GetIntersectingStructure(cx * Cs + dx, cz * Cs + dz, -1) != null) { s = 0; break; }
            if (cornerStrength.Count > 100000) cornerStrength.Clear();
            cornerStrength[key] = s;
            return s;
        }

        /// <summary>
        /// Next to chunks made by another game version the game blends its own terrain toward them; valleys fade out toward
        /// that side too.
        /// </summary>
        static float BorderStrength(IChunkColumnGenerateRequest request, int lx, int lz)
        {
            if (!request.RequiresChunkBorderSmoothing) return 1;
            var neighbours = request.NeighbourTerrainHeight;
            float s = 1;
            for (int i = 0; i < Cardinal.ALL.Length; i++)
            {
                if (neighbours[i] == null) continue;
                var n = Cardinal.ALL[i].Normali;
                float dx = n.X == 0 ? 0 : n.X > 0 ? Cs - 1 - lx : lx, dz = n.Z == 0 ? 0 : n.Z > 0 ? Cs - 1 - lz : lz;
                s = Math.Min(s, Math.Max(dx, dz) / (Cs - 1));
            }
            return s;
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        static bool IsSolid(IServerChunk[] chunks, int lx, int y, int lz) => chunks[y / Cs].Data.GetBlockId(Index(lx, y, lz), BlockLayersAccess.Solid) != 0;

        /// <summary>
        /// Takes the water out of a dry column, also from hollows under its surface. On the rim between wet and dry the
        /// hollows are filled with rock instead, so no water stands beside a drop.
        /// </summary>
        void SealOrDry(IServerChunk[] chunks, int lx, int lz, int ground, int sea, bool rim)
        {
            for (int y = sea - 1; y > 0; y--)
            {
                var data = chunks[y / Cs].Data;
                int idx = Index(lx, y, lz);
                if (data.GetFluid(idx) == 0) continue;
                data.SetFluid(idx, 0);
                if (rim && y < ground) data[idx] = rockId;
            }
        }

        /// <summary>Fills a lowered column with still water up to sea level.</summary>
        void Flood(IServerChunk[] chunks, int lx, int lz, int target, int sea, int water)
        {
            for (int y = target + 1; y < sea; y++)
            {
                var data = chunks[y / Cs].Data;
                int idx = Index(lx, y, lz);
                data[idx] = 0;
                data.SetFluid(idx, water);
            }
        }

        void Raise(IServerChunk[] chunks, int lx, int lz, int ground, int target)
        {
            // Under new mountains the game's overhangs would stay behind as long low hollows, so they are filled.
            if (target > ground + 6)
                for (int y = routing.Terrain.SeaLevel; y < ground; y++)
                    if (!IsSolid(chunks, lx, y, lz)) chunks[y / Cs].Data[Index(lx, y, lz)] = rockId;
            for (int y = ground + 1; y <= target; y++)
            {
                var data = chunks[y / Cs].Data;
                int idx = Index(lx, y, lz);
                data.SetFluid(idx, 0);
                data[idx] = rockId;
            }
        }

        /// <summary>
        /// Lowers the ground from <paramref name="ground"/> to <paramref name="target"/>.
        /// Overhangs and arches the game made are kept but squeezed into the lower height; close to the floor they are filled.
        /// </summary>
        void Lower(IServerChunk[] chunks, int lx, int lz, int ground, int target)
        {
            // The lowest gap in the ground above sea level, or above the new ground if that is lower.
            int gap = -1;
            for (int y = Math.Min(routing.Terrain.SeaLevel, target); y < ground; y++)
                if (!IsSolid(chunks, lx, y, lz)) { gap = y; break; }

            if (gap >= 0 && gap < target)
            {
                bool squeeze = target - gap >= 6;
                var keep = new bool[target - gap + 1];
                for (int y = gap; y <= target; y++)
                {
                    int from = gap + (int)Math.Round((y - gap) * (ground - gap) / (double)(target - gap));
                    keep[y - gap] = !squeeze || y == target || IsSolid(chunks, lx, from, lz);
                }
                for (int y = gap; y <= target; y++) chunks[y / Cs].Data[Index(lx, y, lz)] = keep[y - gap] ? rockId : 0;
            }
            else if (gap >= 0) chunks[target / Cs].Data[Index(lx, target, lz)] = rockId;

            for (int y = target + 1; y <= ground; y++) chunks[y / Cs].Data[Index(lx, y, lz)] = 0;
        }
    }
}

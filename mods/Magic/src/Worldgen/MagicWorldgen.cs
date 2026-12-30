using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Magic.Ley;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace Magic.Worldgen
{
    /// <summary>What was settled about a nexus when the first piece of its land was made. Kept with the save, so the rest fits on.</summary>
    [ProtoContract]
    public class NexusSite
    {
        /// <summary>Height of the ground the landmark stands on.</summary>
        [ProtoMember(1)] public int BaseY;
        [ProtoMember(2)] public string Palette;
        /// <summary>A story location is in the way: the nexus is there, but without a landmark.</summary>
        [ProtoMember(3)] public bool Blocked;
    }

    /// <summary>
    /// Puts leylines and nexuses into new land, in two steps. The shape of a nexus's ground is made right after the game's own
    /// terrain, so rock layers, caves and soil follow it. Crystal veins, landmarks and glowing plants come after caves, ores and
    /// ponds, and before trees, which don't take root in the nexus's own soil.
    /// </summary>
    public class MagicWorldgen : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        const string SitesKey = "magic:nexussites";

        ICoreServerAPI sapi;
        MagicConfig config;
        ModSystemWorldGenStructures structures;
        IWorldGenBlockAccessor blockAccessor;
        Dictionary<long, NexusSite> sites = new Dictionary<long, NexusSite>();
        readonly ConcurrentDictionary<long, Landmark> landmarks = new ConcurrentDictionary<long, Landmark>();
        MagicBlocks blocks;
        /// <summary>The blocks of leylines and nexuses. Null until land can be made.</summary>
        internal MagicBlocks Blocks => blocks;
        int rockId, worldHeight, sea;

        public long StatChunks, StatWithLines, StatVein, StatLandmark, StatPlants, StatLights, StatErrors, StatTicks;
        public string LastError;
        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        public LeyPlanner Planner { get; private set; }
        public NexusThemes Themes { get; private set; }

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        // After Terrain Overhaul's valleys (0.02), before River Currents (0.05) and the rock layers (0.1).
        public override double ExecuteOrder() => 0.03;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<MagicModSystem>().Config;
            structures = api.ModLoader.GetModSystem<ModSystemWorldGenStructures>();
            structures?.RegisterProvider(new NexusGuard(this));
            api.Event.SaveGameLoaded += () =>
            {
                Planner = new LeyPlanner(api.WorldManager.SeedWorldgen, config);
                var data = api.WorldManager.SaveGame.GetData(SitesKey);
                if (data != null) lock (sites) sites = SerializerUtil.Deserialize<Dictionary<long, NexusSite>>(data);
            };
            api.Event.GameWorldSave += () => { lock (sites) api.WorldManager.SaveGame.StoreData(SitesKey, SerializerUtil.Serialize(sites)); };
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = p.GetBlockAccessor(true) as IWorldGenBlockAccessor);
            api.Event.InitWorldGenerator(Init, "standard");
            if (config.ShapeTerrain) api.Event.ChunkColumnGeneration(r => Run(r, ShapeGround), EnumWorldGenPass.Terrain, "standard");
        }

        /// <summary>Called by <see cref="MagicFeatures"/>, whose place in the load order puts the second step where it belongs.</summary>
        internal void RegisterFeatures()
        {
            sapi.Event.ChunkColumnGeneration(r => { Interlocked.Increment(ref StatChunks); Run(r, Features); }, EnumWorldGenPass.TerrainFeatures, "standard");
        }

        void Init()
        {
            Themes ??= new NexusThemes(sapi, Mod.Logger);
            blocks = new MagicBlocks(sapi, Themes, Mod.Logger);
            rockId = GlobalConfig.GetInstance(sapi).defaultRockId;
            worldHeight = sapi.WorldManager.MapSizeY;
            sea = TerraGenConfig.seaLevel;
        }

        void Run(IChunkColumnGenerateRequest request, Action<IChunkColumnGenerateRequest> step)
        {
            if (Planner == null || blocks == null) return;
            long start = Stopwatch.GetTimestamp();
            try { step(request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Leyline generation failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        static int Index(int lx, int y, int lz) => ((y % Cs) * Cs + lz) * Cs + lx;

        IEnumerable<Nexus> NexusesNear(int x0, int z0, double reachInRadii)
        {
            const double widest = 72 * 2;
            foreach (var n in Planner.NexusesBetween(x0 - widest, z0 - widest, x0 + Cs + widest, z0 + Cs + widest))
            {
                double r = n.Radius * reachInRadii;
                if (n.X + r >= x0 && n.X - r <= x0 + Cs && n.Z + r >= z0 && n.Z - r <= z0 + Cs) yield return n;
            }
        }

        public NexusSite FindSite(Nexus n) { lock (sites) return sites.TryGetValue(n.Id, out var s) ? s : null; }

        /// <summary>Keeps the generator from building a landmark here, because the land is older than the nexus.</summary>
        internal void NoLandmark(Nexus n) { lock (sites) sites[n.Id] = new NexusSite { Blocked = true, Palette = "teal" }; }

        NexusSite SiteOf(Nexus n, IChunkColumnGenerateRequest request)
        {
            lock (sites)
            {
                if (sites.TryGetValue(n.Id, out var site)) return site;
                var mapChunk = request.Chunks[0].MapChunk;
                int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
                // The ground at the centre, or as close to it as this chunk gets.
                int cx = GameMath.Clamp((int)n.X - x0, 0, Cs - 1), cz = GameMath.Clamp((int)n.Z - z0, 0, Cs - 1);
                int sum = 0, count = 0;
                for (int dx = -6; dx <= 6; dx += 3)
                    for (int dz = -6; dz <= 6; dz += 3)
                    {
                        int lx = cx + dx, lz = cz + dz;
                        if (lx < 0 || lz < 0 || lx >= Cs || lz >= Cs) continue;
                        sum += mapChunk.WorldGenTerrainHeightMap[lz * Cs + lx];
                        count++;
                    }
                site = new NexusSite { BaseY = GameMath.Clamp(sum / count, sea + 1, worldHeight - 75) };
                Climate(mapChunk, request, cx, cz, site.BaseY, out float temp, out float rain);
                var theme = Themes.For(n);
                site.Palette = Palettes.For(temp, rain, theme.Terrain == TerrainShape.Basin);
                for (int i = 0; i < 9 && !site.Blocked; i++)
                    site.Blocked = structures?.GetIntersectingStructure((int)(n.X + (i % 3 - 1) * n.Radius), (int)(n.Z + (i / 3 - 1) * n.Radius), -1) != null;
                return sites[n.Id] = site;
            }
        }

        void Climate(IMapChunk mapChunk, IChunkColumnGenerateRequest request, int lx, int lz, int y, out float temp, out float rain)
        {
            var map = mapChunk.MapRegion.ClimateMap;
            int chunksPerRegion = sapi.WorldManager.RegionSize / Cs;
            float scale = (float)map.InnerSize / chunksPerRegion;
            int climate = map.GetUnpaddedColorLerped((request.ChunkX % chunksPerRegion + lx / (float)Cs) * scale, (request.ChunkZ % chunksPerRegion + lz / (float)Cs) * scale);
            temp = Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat((climate >> 16) & 0xff, y - sea);
            rain = Vintagestory.API.Common.Climate.GetRainFall((climate >> 8) & 0xff, y) / 255f;
        }

        // ---- Step 1: the shape of the ground ----

        void ShapeGround(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            foreach (var n in NexusesNear(x0, z0, 1.15))
            {
                var site = SiteOf(n, request);
                if (site.Blocked) continue;
                var theme = Themes.For(n);
                var chunks = request.Chunks;
                var mapChunk = chunks[0].MapChunk;
                ushort[] terrain = mapChunk.WorldGenTerrainHeightMap, rain = mapChunk.RainHeightMap;
                for (int lz = 0; lz < Cs; lz++)
                    for (int lx = 0; lx < Cs; lx++)
                    {
                        double dx = x0 + lx + 0.5 - n.X, dz = z0 + lz + 0.5 - n.Z;
                        double t = Math.Sqrt(dx * dx + dz * dz) / n.Radius;
                        if (t >= 1.15) continue;
                        int i = lz * Cs + lx, ground = terrain[i];
                        double keep = GameMath.Clamp((t - 0.76) / (1.15 - 0.76), 0, 1);
                        keep = keep * keep * (3 - 2 * keep);
                        int target = GameMath.Clamp((int)Math.Round(site.BaseY + theme.Profile(t, n.Size) + keep * (ground - site.BaseY)), 5, worldHeight - 10);
                        if (keep < 0.5) FillHollows(chunks, lx, lz, Math.Min(ground, target));
                        for (int y = ground + 1; y <= target; y++) Set(chunks, lx, y, lz, rockId);
                        for (int y = target + 1; y <= ground; y++) Set(chunks, lx, y, lz, 0);
                        terrain[i] = (ushort)target;
                        // Water of a lake stays where the new ground is still below it.
                        bool lake = target < sea - 1 && chunks[(sea - 1) / Cs].Data.GetFluid(Index(lx, sea - 1, lz)) != 0;
                        rain[i] = (ushort)(lake ? sea - 1 : target);
                    }
                UpdateTop(mapChunk);
            }
        }

        /// <summary>Overhangs near the surface would leave a landmark standing on air.</summary>
        void FillHollows(IServerChunk[] chunks, int lx, int lz, int top)
        {
            for (int y = Math.Max(2, top - 14); y <= top; y++)
                if (chunks[y / Cs].Data.GetBlockIdUnsafe(Index(lx, y, lz)) == 0) Set(chunks, lx, y, lz, rockId);
        }

        static void Set(IServerChunk[] chunks, int lx, int y, int lz, int id)
        {
            var data = chunks[y / Cs].Data;
            int index = Index(lx, y, lz);
            data[index] = id;
            if (id != 0 && data.GetFluid(index) != 0) data.SetFluid(index, 0);
        }

        static void UpdateTop(IMapChunk mapChunk)
        {
            ushort top = 0;
            foreach (var h in mapChunk.RainHeightMap) top = Math.Max(top, h);
            mapChunk.YMax = Math.Max(mapChunk.YMax, top);
        }

        // ---- Step 2: crystal, landmarks and plants ----

        void Features(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            const int margin = 16;
            var lines = Planner.LinesTouching(x0 - margin, z0 - margin, x0 + Cs + margin, z0 + Cs + margin);
            var near = NexusesNear(x0, z0, 1.6).ToList();
            if (lines.Count == 0 && near.Count == 0) return;
            if (structures?.GetIntersectingStructure(x0 + Cs / 2, z0 + Cs / 2, -1) != null) return;
            Interlocked.Increment(ref StatWithLines);
            blockAccessor?.BeginColumn();

            var mapChunk = request.Chunks[0].MapChunk;
            Climate(mapChunk, request, Cs / 2, Cs / 2, Math.Max(sea, (int)mapChunk.WorldGenTerrainHeightMap[Cs * Cs / 2 + Cs / 2]), out float temp, out float rain);
            string palette = Palettes.For(temp, rain, false);

            foreach (var line in lines) Vein(line, request, palette);
            foreach (var n in near)
            {
                var site = SiteOf(n, request);
                if (site.Blocked) continue;
                var theme = Themes.For(n);
                var mark = landmarks.GetOrAdd(n.Id, _ => Landmark.Build(n, theme));
                Dress(n, site, theme, request);
                Stamp(n, site, theme, mark, request);
                Grow(n, site, request);
            }
            UpdateTop(mapChunk);
        }

        internal static double VeinRadius(double strength) => 1.1 + 1.6 * strength;

        /// <summary>The lowest and highest crystal of a vein in one column. <paramref name="half"/> is half its thickness there.</summary>
        internal static void VeinSpan(ushort[] terrain, int lx, int lz, double depth, double half, ref Hash rand, int worldHeight, out int y1, out int y2)
        {
            int i = lz * Cs + lx, ground = terrain[i];
            // On a slope the vein reaches down to the next column's, so it stays in one piece.
            int lowest = ground;
            if (lx > 0) lowest = Math.Min(lowest, terrain[i - 1]);
            if (lx < Cs - 1) lowest = Math.Min(lowest, terrain[i + 1]);
            if (lz > 0) lowest = Math.Min(lowest, terrain[i - Cs]);
            if (lz < Cs - 1) lowest = Math.Min(lowest, terrain[i + Cs]);
            double top = ground - depth + half;
            if (top > ground) top -= 1.6 * rand.Next();   // uneven outcrops
            y1 = Math.Max(2, (int)Math.Ceiling(Math.Max(lowest, ground - 24) - depth - half));
            y2 = Math.Min(worldHeight - 4, (int)Math.Floor(top));
        }

        /// <summary>The crystal vein of one line, and faint plants above it.</summary>
        void Vein(LeyLine line, IChunkColumnGenerateRequest request, string palette)
        {
            var chunks = request.Chunks;
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs;
            ushort[] terrain = chunks[0].MapChunk.WorldGenTerrainHeightMap, rain = chunks[0].MapChunk.RainHeightMap;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = x0 + lx, z = z0 + lz;
                    if (!line.Closest(x + 0.5, z + 0.5, 14, out double d, out double at)) continue;
                    double strength = line.Strength(at);
                    if (strength < 0.06) continue;
                    int i = lz * Cs + lx, ground = terrain[i];
                    double depth = line.Depth(at), radius = VeinRadius(strength);
                    var rand = new Hash(line.Id, x, z);

                    if (d > radius)
                    {
                        bool outcrop = depth < 2.5 && d < radius + 3;
                        if (outcrop && rand.Next() < 0.1 * strength) PutPlant(chunks, lx, rain[i], lz, x, z, blocks.Cluster(line.Aspect, rand.Int(3)), false);
                        else if (rand.Next() < config.PlantsAlongLines * strength * (1 - d / 14)) PutPlant(chunks, lx, rain[i], lz, x, z, blocks.Plant(palette, rand.Int(MagicBlocks.PlantKinds)), true);
                        continue;
                    }

                    VeinSpan(terrain, lx, lz, depth, Math.Sqrt(radius * radius - d * d), ref rand, worldHeight, out int y1, out int y2);
                    int placed = 0;
                    for (int y = y1; y <= y2; y++)
                    {
                        int here = chunks[y / Cs].Data.GetBlockIdUnsafe(Index(lx, y, lz));
                        if (y <= ground ? !blocks.IsNatural[here] : here != 0) continue;
                        bool open = y >= ground || chunks[(y + 1) / Cs].Data.GetBlockIdUnsafe(Index(lx, y + 1, lz)) == 0;
                        bool bright = open && Hash.At(line.Id, x, y, z) < 0.09;
                        Put(chunks, lx, y, lz, x, z, blocks.Crystal(line.Aspect, bright), bright);
                        placed++;
                        // Crystals grow on the vein where it shows in a cave.
                        if (open && !bright && y < ground - 1 && Hash.At(line.Id + 1, x, y, z) < 0.12) PutPlant(chunks, lx, y, lz, x, z, blocks.Cluster(line.Aspect, rand.Int(3)), false);
                    }
                    if (placed == 0) continue;
                    Interlocked.Add(ref StatVein, placed);
                    if (y2 > rain[i]) rain[i] = (ushort)y2;
                }
        }

        /// <summary>The nexus's own ground, and the liquid in its hollow.</summary>
        void Dress(Nexus n, NexusSite site, NexusTheme theme, IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks;
            var mapChunk = chunks[0].MapChunk;
            ushort[] terrain = mapChunk.WorldGenTerrainHeightMap, rain = mapChunk.RainHeightMap;
            int[] ground = blocks.Ground(theme, site.Palette);
            int fluid = blocks.Fluid(theme);
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz;
                    double dx = x + 0.5 - n.X, dz = z + 0.5 - n.Z, t = Math.Sqrt(dx * dx + dz * dz) / n.Radius;
                    if (t >= 1.1) continue;
                    int i = lz * Cs + lx, top = terrain[i];
                    // Patches some blocks across, thinning out toward the rim.
                    double patch = Hash.Patch(n.Id + 9, x, z, 5), edge = Hash.At(n.Id, x, 2, z);
                    if (edge > (1.1 - t) / 0.45) continue;
                    int id = ground[(int)(patch * ground.Length)];
                    for (int y = top; y > top - 3 && y > 2; y--)
                        if (blocks.IsNatural[chunks[y / Cs].Data.GetBlockIdUnsafe(Index(lx, y, lz))]) Set(chunks, lx, y, lz, id);

                    if (!config.ShapeTerrain || fluid == 0 || !theme.FluidAt(t, n.Size, out int level)) continue;
                    int surface = site.BaseY + level;
                    for (int y = top + 1; y <= surface; y++)
                    {
                        var data = chunks[y / Cs].Data;
                        int index = Index(lx, y, lz);
                        if (data.GetBlockIdUnsafe(index) != 0) continue;
                        data.SetFluid(index, fluid);
                        if (y == surface && sapi.World.Blocks[fluid].LightHsv[2] > 0) Light(x, y, z, fluid);
                    }
                    if (surface > rain[i]) rain[i] = (ushort)surface;
                }
        }

        void Stamp(Nexus n, NexusSite site, NexusTheme theme, Landmark mark, IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks;
            ushort[] terrain = chunks[0].MapChunk.WorldGenTerrainHeightMap, rain = chunks[0].MapChunk.RainHeightMap;
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs, cx = (int)Math.Floor(n.X), cz = (int)Math.Floor(n.Z), placed = 0;
            int stone = blocks.Stone(theme, site.Palette);
            for (int p = 0; p < mark.Parts.Count; p++)
            {
                var part = mark.Parts[p];
                int x1 = Math.Max(0, (int)Math.Floor(part.X1) + cx - x0), x2 = Math.Min(Cs - 1, (int)Math.Ceiling(part.X2) + cx - x0);
                int z1 = Math.Max(0, (int)Math.Floor(part.Z1) + cz - z0), z2 = Math.Min(Cs - 1, (int)Math.Ceiling(part.Z2) + cz - z0);
                int y1 = Math.Max(2, (int)Math.Floor(part.Y1) + site.BaseY), y2 = Math.Min(worldHeight - 3, (int)Math.Ceiling(part.Y2) + site.BaseY);
                for (int lz = z1; lz <= z2; lz++)
                    for (int lx = x1; lx <= x2; lx++)
                    {
                        int x = x0 + lx, z = z0 + lz, i = lz * Cs + lx;
                        for (int y = y1; y <= y2; y++)
                        {
                            if (part.At(x + 0.5 - cx, y + 0.5 - site.BaseY, z + 0.5 - cz) > 1) continue;
                            double roll = Hash.At(n.Id + p, x, y, z);
                            if (roll > part.Density) continue;
                            int here = chunks[y / Cs].Data.GetBlockIdUnsafe(Index(lx, y, lz));
                            if (part.Material == Material.Air)
                            {
                                if (here == 0 || y <= site.BaseY) continue;
                                Set(chunks, lx, y, lz, 0);
                                continue;
                            }
                            if (part.Material == Material.Leaves && here != 0) continue;
                            int id = BlockFor(part.Material, n, theme, site, stone, roll / part.Density, x, y, z, out bool light);
                            Put(chunks, lx, y, lz, x, z, id, light);
                            if (y > rain[i]) rain[i] = (ushort)y;
                            placed++;
                        }
                    }
            }

            int hx = cx + mark.HeartX - x0, hz = cz + mark.HeartZ - z0, hy = site.BaseY + mark.HeartY;
            if (hx >= 0 && hz >= 0 && hx < Cs && hz < Cs && hy < worldHeight - 3)
            {
                Set(chunks, hx, hy + 1, hz, 0);
                Put(chunks, hx, hy, hz, x0 + hx, z0 + hz, blocks.Heart(n.Tier), true);
                rain[hz * Cs + hx] = (ushort)Math.Max(rain[hz * Cs + hx], hy);
                placed++;
            }
            Interlocked.Add(ref StatLandmark, placed);
        }

        int BlockFor(Material material, Nexus n, NexusTheme theme, NexusSite site, int stone, double roll, int x, int y, int z, out bool light)
        {
            light = false;
            int aspect;
            switch (material)
            {
                case Material.CrystalA: aspect = n.Aspects[0]; break;
                case Material.CrystalB: aspect = n.Aspects[1]; break;
                // Bands a few blocks wide, so each colour can be told apart.
                case Material.CrystalAny: aspect = n.Aspects[(int)(Hash.At(n.Id, x >> 2, y >> 2, z >> 2) * n.Aspects.Length)]; break;
                case Material.Trunk: return blocks.Trunk;
                case Material.Leaves: light = roll < 0.02; return blocks.Leaves(site.Palette, light);
                case Material.Ground: return blocks.Soil(site.Palette);
                default:
                    if (stone != 0) return stone;
                    aspect = n.Aspects[(x + y + z & 4) == 0 ? 0 : 1];
                    break;
            }
            light = roll < 0.05;
            return blocks.Crystal(aspect, light);
        }

        /// <summary>Plants and small crystals all over the nexus, thickest in the middle, a few beyond its rim.</summary>
        void Grow(Nexus n, NexusSite site, IChunkColumnGenerateRequest request)
        {
            var chunks = request.Chunks;
            ushort[] rain = chunks[0].MapChunk.RainHeightMap;
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int x = request.ChunkX * Cs + lx, z = request.ChunkZ * Cs + lz;
                    double dx = x + 0.5 - n.X, dz = z + 0.5 - n.Z, t = Math.Sqrt(dx * dx + dz * dz) / n.Radius;
                    if (t >= 1.6) continue;
                    var rand = new Hash(n.Id + 3, x, z);
                    double chance = 0.22 * (1 - t / 1.6), roll = rand.Next();
                    if (roll >= chance) continue;
                    // One crystal for about ten plants.
                    bool crystal = roll < chance * 0.1 && t < 1;
                    // Kinds grow in groups.
                    int kind = (int)(Hash.At(n.Id + 4, x >> 2, 0, z >> 2) * MagicBlocks.PlantKinds);
                    var block = crystal ? blocks.Cluster(n.Aspects[rand.Int(n.Aspects.Length)], rand.Int(3)) : blocks.Plant(site.Palette, kind);
                    PutPlant(chunks, lx, rain[lz * Cs + lx], lz, x, z, block, !crystal);
                }
        }

        void Put(IServerChunk[] chunks, int lx, int y, int lz, int x, int z, int id, bool light)
        {
            Set(chunks, lx, y, lz, id);
            if (light) Light(x, y, z, id);
        }

        void Light(int x, int y, int z, int id)
        {
            blockAccessor?.ScheduleBlockLightUpdate(new BlockPos(x, y, z, Dimensions.NormalWorld), 0, id);
            Interlocked.Increment(ref StatLights);
        }

        /// <summary>Puts something on top of a block, if it can stand there.</summary>
        void PutPlant(IServerChunk[] chunks, int lx, int below, int lz, int x, int z, Block block, bool needsSoil)
        {
            if (below < 2 || below >= worldHeight - 3) return;
            int under = chunks[below / Cs].Data.GetBlockIdUnsafe(Index(lx, below, lz));
            if (needsSoil ? !blocks.IsSoil[under] : !blocks.IsNatural[under] && !blocks.IsCrystal[under]) return;
            var data = chunks[(below + 1) / Cs].Data;
            int index = Index(lx, below + 1, lz);
            if (data.GetBlockIdUnsafe(index) != 0 || data.GetFluid(index) != 0) return;
            data[index] = block.Id;
            if (block.LightHsv[2] > 0) Light(x, below + 1, z, block.Id);
            Interlocked.Increment(ref StatPlants);
        }
    }

    /// <summary>Starts the second step of <see cref="MagicWorldgen"/>: after ponds (0.4) and before surface structures (0.5).</summary>
    public class MagicFeatures : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.45;
        public override void StartServerSide(ICoreServerAPI api) => api.ModLoader.GetModSystem<MagicWorldgen>().RegisterFeatures();
    }

    /// <summary>
    /// Magic as one more value of the climate. Every map region gets density maps named "magic" and "magic-fire", "magic-water"
    /// and so on, which any mod's block patches can use with mapCode, as with the game's own density maps.
    /// </summary>
    public class MagicMaps : ModSystem
    {
        public const string Code = "magic";
        ICoreServerAPI sapi;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        // After GenVegetationAndPatches (0.5), which fills a map of random noise for every mapCode it meets.
        public override double ExecuteOrder() => 0.51;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.Event.MapRegionGeneration(OnMapRegion, "standard");
        }

        void OnMapRegion(IMapRegion region, int regionX, int regionZ, ITreeAttribute chunkGenParams)
        {
            var planner = sapi.ModLoader.GetModSystem<MagicWorldgen>().Planner;
            if (planner == null) return;
            int size = sapi.WorldManager.RegionSize, scale = TerraGenConfig.blockPatchesMapScale, n = size / scale + 1;
            int x0 = regionX * size, z0 = regionZ * size;
            var maps = new IntDataMap2D[Aspects.Count + 1];
            for (int m = 0; m < maps.Length; m++) maps[m] = new IntDataMap2D { Size = n, BottomRightPadding = 1, Data = new int[n * n] };

            const double reach = 150;
            var lines = planner.LinesTouching(x0 - reach, z0 - reach, x0 + size + reach, z0 + size + reach);
            var near = planner.NexusesBetween(x0 - reach, z0 - reach, x0 + size + reach, z0 + size + reach).ToList();
            if (lines.Count > 0 || near.Count > 0)
                for (int j = 0; j < n; j++)
                    for (int i = 0; i < n; i++)
                    {
                        var reading = planner.Read(x0 + i * scale, z0 + j * scale, lines, near);
                        int value = (int)(reading.Magic * 255);
                        if (value == 0) continue;
                        maps[Aspects.Count].Data[j * n + i] = value;
                        if (reading.Nexus != null) foreach (int a in reading.Nexus.Aspects) maps[a].Data[j * n + i] = value;
                        if (reading.Line != null) maps[reading.Line.Aspect].Data[j * n + i] = value;
                    }
            for (int m = 0; m < maps.Length; m++) region.BlockPatchMaps[m == Aspects.Count ? Code : Code + "-" + Aspects.Codes[m]] = maps[m];
        }
    }
}

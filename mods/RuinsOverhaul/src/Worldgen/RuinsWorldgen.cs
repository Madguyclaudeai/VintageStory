using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Threading;
using RuinsOverhaul.Building;
using RuinsOverhaul.Planning;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace RuinsOverhaul.Worldgen
{
    /// <summary>
    /// Writes the planned towns into the land. Runs after ore is in the ground (0.2) and before the game's own structures
    /// (0.3), which then keep clear of the towns.
    /// </summary>
    public class RuinsWorldgen : ModSystem, IStructureProvider
    {
        const int Cs = GlobalConstants.ChunkSize;
        /// <summary>No town, mine included, changes land further than this from its middle.</summary>
        const int FarReach = 320;
        public const string Group = "ruinsoverhaul";

        ICoreServerAPI sapi;
        RuinsConfig config;
        IWorldGenBlockAccessor blockAccessor;
        readonly ConcurrentDictionary<string, BlockSource> sources = new ConcurrentDictionary<string, BlockSource>();
        readonly HashSet<string> missing = new HashSet<string>();
        readonly Dictionary<WorldGenStructure, float> vanillaChances = new Dictionary<WorldGenStructure, float>();
        int[] keptOut;
        const string StartsKey = "ruinsoverhaul:starts";
        WorldMaps maps;
        Style[] styles;
        /// <summary>x and z of every start the world has had, one after the other.</summary>
        int[] starts;
        PlayerSpawnPos lastStart;
        readonly object startGate = new object();

        public TownPlanner Towns { get; private set; }
        public RoadPlanner Roads { get; private set; }

        public long StatChunks, StatTouched, StatBuildings, StatWet, StatSteep, StatErrors, StatTicks;
        public string LastError;
        public double MsPerChunk => StatTicks * 1000.0 / Stopwatch.Frequency / Math.Max(1, StatChunks);

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.25;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = api.ModLoader.GetModSystem<RuinsModSystem>().Config;
            if (!TerraGenConfig.DoDecorationPass) return;
            api.Event.GetWorldgenBlockAccessor(p => blockAccessor = (IWorldGenBlockAccessor)p.GetBlockAccessor(true));
            api.Event.InitWorldGenerator(Init, "standard");
            api.Event.ChunkColumnGeneration(OnChunkColumnGen, EnumWorldGenPass.TerrainFeatures, "standard");
            api.ModLoader.GetModSystem<ModSystemWorldGenStructures>().RegisterProvider(this);
            api.ModLoader.GetModSystem<GenStructures>().OnPreventSchematicPlaceAt += (_, _, box, _) => TakesSpace(box);
        }

        void Init()
        {
            keptOut = new[] { ModStdWorldGen.PondsHashCode, ModStdWorldGen.HotSpringsHashCode, ModStdWorldGen.RivuletsHashCode, ModStdWorldGen.StalagHashCode };
            var styles = new List<Style>();
            foreach (var asset in sapi.Assets.GetMany<Style[]>(Mod.Logger, "config/ruinstyles.json")) styles.AddRange(asset.Value);
            this.styles = styles.ToArray();
            maps = new WorldMaps(sapi);
            starts = sapi.WorldManager.SaveGame.GetData<int[]>(StartsKey);
            lastStart = null;
            if (starts == null)
            {
                var start = sapi.WorldManager.SaveGame.DefaultSpawn;
                starts = start != null ? new[] { start.x, start.z } : new[] { sapi.WorldManager.MapSizeX / 2, sapi.WorldManager.MapSizeZ / 2 };
                sapi.WorldManager.SaveGame.StoreData(StartsKey, starts);
            }
            Plan();
            FollowStart();
        }

        void Plan()
        {
            var size = new Vec3i(sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeY, sapi.WorldManager.MapSizeZ);
            var towns = new TownPlanner(sapi.WorldManager.SeedWorldgen, size, Enumerable.Range(0, starts.Length / 2).Select(i => new Vec2i(starts[i * 2], starts[i * 2 + 1])).ToArray(), maps, styles, config, StoryNear);
            Roads = new RoadPlanner(towns);
            Towns = towns;
        }

        /// <summary>
        /// The start of a world can move after the first towns are planned: World Layout lets the first player pick it on a map.
        /// All starts are remembered, so that every restart plans the same towns.
        /// </summary>
        void FollowStart()
        {
            var start = sapi.WorldManager.SaveGame.DefaultSpawn;
            if (start == null || ReferenceEquals(start, lastStart)) return;
            lock (startGate)
            {
                if (ReferenceEquals(start, lastStart)) return;
                lastStart = start;
                for (int i = 0; i < starts.Length; i += 2)
                    if (Math.Abs(starts[i] - start.x) <= 64 && Math.Abs(starts[i + 1] - start.z) <= 64) return;
                // Someone moved the start next to a town that is already there: it stays.
                if (Towns.Near(start.x, start.z, config.MinSpawnDistance + 150).Any(Stands)) return;
                starts = starts.Append(start.x).Append(start.z).ToArray();
                sapi.WorldManager.SaveGame.StoreData(StartsKey, starts);
                Plan();
            }
        }

        bool StoryNear(int x, int z, int radius)
        {
            var story = sapi.ModLoader.GetModSystem<GenStoryStructures>()?.Structures;
            if (story == null) return false;
            foreach (var (_, place) in story)
            {
                if (place?.CenterPos == null) continue;
                int keep = Math.Max(place.LandformRadius, place.GenerationRadius) + radius + 40;
                if (Math.Abs(place.CenterPos.X - x) < keep && Math.Abs(place.CenterPos.Z - z) < keep) return true;
            }
            return false;
        }

        /// <summary>The game's ruined villages are replaced by towns, its lone ruins made rarer. Lore ruins, traders, translocators and geodes stay.</summary>
        internal void ThinOutVanilla()
        {
            var gen = sapi.ModLoader.GetModSystem<GenStructures>();
            if (config.ReplaceVanillaVillages && gen.vcfg?.VillageTypes != null)
                foreach (var village in gen.vcfg.VillageTypes) village.Chance = 0;
            var all = (typeof(GenStructures).GetField("scfg", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(gen) as WorldGenStructuresConfig)?.Structures;
            if (all == null) return;
            foreach (var s in all)
            {
                float keep = s.Code switch
                {
                    "surrfaceruins" or "raresurfaceruins" => config.LoneSurfaceRuins,
                    _ => s.Code.StartsWith("undergroundruin", StringComparison.Ordinal) ? config.LoneUndergroundRuins : 1
                };
                if (keep >= 1) continue;
                if (!vanillaChances.TryGetValue(s, out float usual)) vanillaChances[s] = usual = s.Chance;
                s.Chance = usual * keep;
            }
        }

        /// <summary>Whether a planned town was really built. Not in land made before the mod was added, or where it all fell into water.</summary>
        public bool Stands(TownPlan plan)
        {
            int size = sapi.WorldManager.RegionSize, r = plan.Radius;
            for (int rx = (plan.X - r) / size; rx <= (plan.X + r) / size; rx++)
                for (int rz = (plan.Z - r) / size; rz <= (plan.Z + r) / size; rz++)
                {
                    var structures = sapi.World.BlockAccessor.GetMapRegion(rx, rz)?.GeneratedStructures;
                    if (structures != null && structures.ToArray().Any(s => s.Group == Group && Math.Abs(s.Location.CenterX - plan.X) <= r && Math.Abs(s.Location.CenterZ - plan.Z) <= r)) return true;
                }
            return false;
        }

        // ---------------------------------------------------------------- keeping others out

        /// <summary>No ponds, hot springs or little waterfalls inside towns: they would fill every cellar. No dripstones: they block the stairs.</summary>
        public IStructureLocation GetBlockingStructureAt(int x, int z, int category)
        {
            if (Towns == null || keptOut == null || Array.IndexOf(keptOut, category) < 0) return null;
            const int margin = 40;   // ponds are asked about per chunk and can spread
            foreach (var plan in Towns.Near(x, z, FarReach))
            {
                bool near = Math.Abs(plan.X - x) < plan.Radius + margin && Math.Abs(plan.Z - z) < plan.Radius + margin
                    || plan.Rooms.Exists(r => x > r.X1 - margin && x < r.X2 + margin && z > r.Z1 - margin && z < r.Z2 + margin);
                if (near) return new GeneratedStructure { Code = Group, Group = Group, Location = new Cuboidi(plan.X, 0, plan.Z, plan.X, 0, plan.Z) };
            }
            return null;
        }

        bool TakesSpace(Cuboidi box)
        {
            if (Towns == null) return false;
            foreach (var plan in Towns.Near((box.X1 + box.X2) / 2, (box.Z1 + box.Z2) / 2, FarReach))
            {
                int r = plan.Radius + 6;
                bool level = plan.Buried ? box.Y1 < plan.UnderY + 16 && box.Y2 > plan.UnderY - 4 : box.Y2 > plan.UnderY + 6;
                if (level && box.X1 < plan.X + r && box.X2 > plan.X - r && box.Z1 < plan.Z + r && box.Z2 > plan.Z - r) return true;
                foreach (var room in plan.Rooms)
                    if (box.X1 <= room.X2 + 2 && box.X2 >= room.X1 - 2 && box.Z1 <= room.Z2 + 2 && box.Z2 >= room.Z1 - 2 && box.Y1 <= room.Y2 + 2 && box.Y2 >= room.Y1 - 2) return true;
                foreach (var shaft in plan.Shafts)
                    if (box.X1 <= shaft.X + 3 && box.X2 >= shaft.X - 3 && box.Z1 <= shaft.Z + 3 && box.Z2 >= shaft.Z - 3 && box.Y2 >= shaft.Bottom - 2) return true;
            }
            return false;
        }

        // ---------------------------------------------------------------- making land

        void OnChunkColumnGen(IChunkColumnGenerateRequest request)
        {
            if (Towns == null || !TerraGenConfig.GenerateStructures) return;
            Interlocked.Increment(ref StatChunks);
            long start = Stopwatch.GetTimestamp();
            try { FollowStart(); Generate(request); }
            catch (Exception e)
            {
                Interlocked.Increment(ref StatErrors);
                LastError = e.ToString();
                Mod.Logger.Error("Building ruins failed in chunk {0},{1}: {2}", request.ChunkX, request.ChunkZ, e);
            }
            Interlocked.Add(ref StatTicks, Stopwatch.GetTimestamp() - start);
        }

        BlockSource Source(IServerChunk[] chunks, int lx, int lz)
        {
            int id = chunks[0].MapChunk.TopRockIdMap[lz * Cs + lx];
            string rock = sapi.World.Blocks[id]?.Variant["rock"] ?? "granite";
            return sources.GetOrAdd(rock, r => new BlockSource(sapi.World, Mod.Logger, r, missing));
        }

        void Generate(IChunkColumnGenerateRequest request)
        {
            int x0 = request.ChunkX * Cs, z0 = request.ChunkZ * Cs, midX = x0 + Cs / 2, midZ = z0 + Cs / 2;
            Stamper to = null;
            BlockSource blocks = null;
            void Ready()
            {
                if (to != null) return;
                blockAccessor.BeginColumn();
                to = new Stamper(blockAccessor, blockAccessor.WorldgenWorldAccessor);
                blocks = Source(request.Chunks, Cs / 2, Cs / 2);
            }

            foreach (var plan in Towns.Near(midX, midZ, FarReach))
            {
                if (Math.Abs(plan.X - midX) > plan.Reach + Cs || Math.Abs(plan.Z - midZ) > plan.Reach + Cs) continue;
                Ready();
                var pal = new Palette(plan, blocks, Towns.Maps.Climate(plan.X, plan.Z).rain > 110);
                var below = new BelowStamp(to, plan, pal, config, x0, z0);
                below.Place();
                below.FollowOre(new OreFinder(request.Chunks, x0, z0, sapi.World.Blocks));
                var ground = new GroundStamp(to, x0, z0);
                if (!plan.Buried) ground.Town(plan, pal);

                foreach (var lot in plan.Lots)
                {
                    if (lot.CenterX < x0 || lot.CenterZ < z0 || lot.CenterX >= x0 + Cs || lot.CenterZ >= z0 + Cs) continue;
                    var box = BuildingStamp.Place(to, plan, lot, pal, out bool wet);
                    if (box == null)
                    {
                        Interlocked.Increment(ref wet ? ref StatWet : ref StatSteep);
                        // The way down stays, even where nothing could stand over it.
                        if (lot.Shaft != null && !plan.Buried) Tower(request, to, plan, lot.Shaft, pal);
                        continue;
                    }
                    Interlocked.Increment(ref StatBuildings);
                    Record(request, lot.Kind.ToString().ToLowerInvariant(), box, plan.Age < 0.6 || plan.Buried);
                }
                foreach (var shaft in plan.Shafts)
                {
                    if (shaft.Tower && shaft.X >= x0 && shaft.Z >= z0 && shaft.X < x0 + Cs && shaft.Z < z0 + Cs) Tower(request, to, plan, shaft, pal);
                }
            }
            if (config.Roads)
                foreach (var road in Roads.Near(x0, z0, Cs)) { Ready(); new GroundStamp(to, x0, z0).Road(road, blocks); }
            if (to != null) Interlocked.Increment(ref StatTouched);
        }

        static void Tower(IChunkColumnGenerateRequest request, Stamper to, TownPlan plan, Shaft shaft, Palette pal)
        {
            int floor = ShaftStamp.TowerFloor(to, shaft);
            if (ShaftStamp.Place(to, plan, shaft, floor, pal, true)) Record(request, "tower", new Cuboidi(shaft.X - 2, shaft.Bottom - 1, shaft.Z - 2, shaft.X + 3, floor + 9, shaft.Z + 3), true);
        }

        static void Record(IChunkColumnGenerateRequest request, string kind, Cuboidi box, bool clear)
            => request.Chunks[0].MapChunk.MapRegion.AddGeneratedStructure(new GeneratedStructure { Code = Group + ":" + kind, Group = Group, Location = box, SuppressTreesAndShrubs = clear, SuppressRivulets = true });

        sealed class OreFinder : IServerChunkSource
        {
            readonly IServerChunk[] chunks;
            readonly int x0, z0;
            readonly IList<Block> blocks;
            public OreFinder(IServerChunk[] chunks, int x0, int z0, IList<Block> blocks) { this.chunks = chunks; this.x0 = x0; this.z0 = z0; this.blocks = blocks; }

            public bool IsOre(int x, int y, int z)
            {
                int id = chunks[y / Cs].Data.GetBlockIdUnsafe(((y % Cs) * Cs + z - z0) * Cs + x - x0);
                if (id == 0) return false;
                var b = blocks[id];
                // Quartz is everywhere and worth little by itself.
                return b.BlockMaterial == EnumBlockMaterial.Ore && b.Variant["type"] != "quartz";
            }
        }
    }

    /// <summary>Runs after the game has loaded its own structures, so there is something to thin out.</summary>
    public class VanillaRuins : ModSystem
    {
        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 0.9;
        public override void StartServerSide(ICoreServerAPI api)
        {
            if (TerraGenConfig.DoDecorationPass) api.Event.InitWorldGenerator(api.ModLoader.GetModSystem<RuinsWorldgen>().ThinOutVanilla, "standard");
        }
    }
}

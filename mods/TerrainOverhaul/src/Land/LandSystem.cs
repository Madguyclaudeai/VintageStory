using System;
using System.Collections.Generic;
using System.Reflection;
using OverhaulCore.Planet;
using OverhaulCore.Routing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Sets up the mountains: hands them to the shared planner, and takes the game's own mountain and water landforms out of
    /// the landform map. Worlds that already exist keep the land they were made with.
    /// </summary>
    public class LandSystem : ModSystem
    {
        const string SaveKey = "terrainoverhaul:land", SeaKey = "terrainoverhaul:seadrop", WaterKey = "terrainoverhaul:groundwater";
        /// <summary>Blocks below sea level in a world of the game's normal height. Taller worlds get the same, and the rest goes above.</summary>
        const int NormalSea = 110;
        int seaDrop;

        ICoreServerAPI sapi;
        TerrainOverhaulConfig config;
        GenMaps maps;
        PlanetSystem planets;
        List<(double x, double z, double r)> places;

        /// <summary>Null in worlds without our mountains.</summary>
        public MountainField Mountains { get; private set; }
        /// <summary>Null in worlds without our plateaus.</summary>
        public TableField Tables { get; private set; }
        /// <summary>Null in worlds without our badlands.</summary>
        public BadlandField Badlands { get; private set; }
        /// <summary>Null in worlds without our rift valleys.</summary>
        public RiftField Rifts { get; private set; }
        /// <summary>Null in worlds without our plains and hills.</summary>
        public LowlandField Lowlands { get; private set; }
        /// <summary>Null in worlds without our salt lakes.</summary>
        public SaltLakeField SaltLakes { get; private set; }
        /// <summary>The world was made with groundwater, so it may have springs and lakes fed by it.</summary>
        public bool HasGroundwater { get; private set; }
        /// <summary>All our land shapes together. Null in worlds without any.</summary>
        public IGroundShaper Land { get; private set; }

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // After World Layout (0.11) has put its own landform map in place, before the story places (0.2).
        public override double ExecuteOrder() => 0.12;

        /// <summary>
        /// A tall world puts its sea higher too, so much of the extra height ends up underground. This lowers the sea, and
        /// with it all land and sea floor, so that mountains get the room. Runs after GenTerra has set the sea level, and
        /// before anything reads it. The drop is stored, so a world never changes its sea.
        /// </summary>
        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api is not ICoreServerAPI server) return;
            var save = server.WorldManager.SaveGame;
            if (save.WorldType != "standard") return;
            var settings = TerrainOverhaulConfig.Load(server);
            if (save.IsNew) save.StoreData(SeaKey, settings.Mountains && settings.LowerSea ? Math.Max(0, TerraGenConfig.seaLevel - NormalSea) : 0);
            seaDrop = save.GetData(SeaKey, 0);
            if (seaDrop <= 0) return;
            TerraGenConfig.seaLevel -= seaDrop;
            server.WorldManager.SetSeaLevel(TerraGenConfig.seaLevel);
            Climate.Sealevel = TerraGenConfig.seaLevel;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            config = TerrainOverhaulConfig.Load(api);
            maps = api.ModLoader.GetModSystem<GenMaps>();
            planets = api.ModLoader.GetModSystem<PlanetSystem>();

            if (seaDrop > 0) api.Event.InitWorldGenerator(LowerLand, "standard");
            var save = api.WorldManager.SaveGame;
            if (save.IsNew) save.StoreData(SaveKey, !config.Mountains ? 0 : 1 | (config.Plateaus ? 2 : 0) | (config.Badlands ? 4 : 0) | (config.Rifts ? 8 : 0) | (config.Lowlands ? 16 : 0) | 32 | (config.SaltLakes ? 64 : 0));
            if (save.IsNew) save.StoreData(WaterKey, true);
            HasGroundwater = save.GetData(WaterKey, false);
            // Bits: 1 mountains, 2 plateaus (since 0.6.0, which stored 2 alone), 4 badlands (since 0.7.0), 8 rift valleys (since 0.8.0), 16 plains and hills, 32 mesas without thin fins (both since 0.9.0), 64 salt lakes (since 0.11.0).
            int made = save.GetData(SaveKey, 0);
            if (made < 1) return;

            var ranges = new RangeMap(() => planets.Planet, Quiet, api.WorldManager.SeedWorldgen) { HasRifts = (made & 8) != 0 };
            Mountains = new MountainField(ranges, api.WorldManager.SeedWorldgen, api.World.SeaLevel, api.WorldManager.MapSizeY, GameMath.Clamp(config.MountainHeight, 0.2f, 1.2f));
            if ((made & 2) != 0) Tables = new TableField(ranges, api.WorldManager.SeedWorldgen, api.World.SeaLevel, api.WorldManager.MapSizeY, (made & 32) != 0);
            if ((made & 4) != 0) Badlands = new BadlandField(ranges, api.WorldManager.SeedWorldgen, api.World.SeaLevel, api.WorldManager.MapSizeY);
            Land = Mountains;
            if ((made & 8) != 0) Rifts = new RiftField(ranges, api.WorldManager.SeedWorldgen, api.World.SeaLevel, api.WorldManager.MapSizeY);
            if (Rifts != null) Land = new Both(Rifts, Land);
            if (Badlands != null) Land = new Both(Badlands, Land);
            if (Tables != null) Land = new Both(Tables, Land);
            if ((made & 16) != 0) Lowlands = new LowlandField(ranges, api.WorldManager.SeedWorldgen, api.World.SeaLevel, api.WorldManager.MapSizeY);
            if (Lowlands != null) Land = new Both(Lowlands, Land);
            var routing = api.ModLoader.GetModSystem<RiverRouting>();
            if ((made & 64) != 0)
            {
                SaltLakes = new SaltLakeField(ranges, () => planets.Planet, api.WorldManager.SeedWorldgen, api.World.SeaLevel);
                Land = new Both(Land, SaltLakes);
                routing.EndLakes = SaltLakes.IsLake;
            }
            routing.Shaper = Land;
            api.Event.InitWorldGenerator(InitWorldGen, "standard");
        }

        /// <summary>One shape on top of the land that another made. They hardly meet: plateaus and badlands end where a range begins.</summary>
        class Both : IGroundShaper
        {
            readonly IGroundShaper first, second;

            public Both(IGroundShaper first, IGroundShaper second) { this.first = first; this.second = second; }

            public float Shape(int x, int z, float ground) => second.Shape(x, z, first.Shape(x, z, ground));
        }

        void LowerLand()
        {
            // The landforms are read anew each time world generation is set up, so this never lowers them twice.
            var forms = NoiseLandforms.landforms.LandFormsByIndex;
            if (ReferenceEquals(forms, lowered)) return;
            lowered = forms;
            foreach (var form in forms)
            {
                var solid = form.TerrainYThresholds;
                for (int y = 0; y < solid.Length; y++) solid[y] = y + seaDrop < solid.Length ? solid[y + seaDrop] : 1;
            }
        }

        LandformVariant[] lowered;

        void InitWorldGen()
        {
            if (maps.landformsGen is LandformFilter) return;
            maps.landformsGen = new LandformFilter(maps.landformsGen, sapi.WorldManager.SeedWorldgen);
        }

        /// <summary>0 at places the story needs flat, 1 well away from them.</summary>
        float Quiet(double x, double z)
        {
            if (places == null)
            {
                var list = new List<(double, double, double)>();
                // The game keeps the list to itself. Without it the mountains would only be less polite.
                if (typeof(GenMaps).GetField("forceLandforms", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(maps) is List<ForceLandform> forced)
                    foreach (var f in forced) list.Add((f.CenterPos.X, f.CenterPos.Z, f.Radius));
                places = list;
            }
            float quiet = 1;
            foreach (var (px, pz, r) in places)
            {
                double d = Math.Sqrt((px - x) * (px - x) + (pz - z) * (pz - z));
                quiet = Math.Min(quiet, RangeMap.Smooth((float)r + 200, (float)r + 1100, (float)d));
            }
            return quiet;
        }
    }

    /// <summary>
    /// The landform map without the game's own mountains, which ours replace, and without its island and lake shapes, which
    /// put water anywhere. Their patches become hills and flats of the same outline.
    /// </summary>
    public class LandformFilter : MapLayerBase
    {
        static readonly string[] Mountains =
        {
            "realisticmountains-ledged", "realisticmountains-quintupleledged", "Realistic mountains", "shallowmillionstepmountains",
            "mediummillionstepmountains", "tallmillionstepmountains", "cold mountain range", "humongous mountain, cavernless", "step mountains"
        };
        static readonly string[] Waters =
        {
            "largeislands", "islandchess", "largelake", "smallshallowislands", "shallowislands", "cliffislands", "smallcliffislands",
            "hillsflatsandislands", "mediumseapillars", "deep water step mountains", "cold glaciers"
        };
        static readonly string[] Hills = { "rollinghills", "lowrollinghills", "supersmoothills", "flathillvalley" };
        static readonly string[] Flats = { "veryflat", "realisticflatlands", "flathillvalley", "superflatrarebumps" };

        readonly MapLayerBase inner;
        readonly int[] swap;

        public LandformFilter(MapLayerBase inner, long seed) : base(seed)
        {
            this.inner = inner;
            var forms = NoiseLandforms.landforms.LandFormsByIndex;
            var byCode = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var form in NoiseLandforms.landforms.Variants) byCode[form.Code.Path] = form.index;
            swap = new int[forms.Length];
            for (int i = 0; i < swap.Length; i++) swap[i] = i;
            int n = 0;
            void Replace(string[] codes, string[] with)
            {
                foreach (string code in codes)
                {
                    n++;
                    if (!byCode.TryGetValue(code, out int from) || !byCode.TryGetValue(with[n % with.Length], out int to)) continue;
                    swap[from] = to;
                    foreach (var form in NoiseLandforms.landforms.Variants)
                        if (form.index == from && form.Mutations != null)
                            foreach (var m in form.Mutations) swap[m.index] = to;
                }
            }
            Replace(Mountains, Hills);
            Replace(Waters, Flats);
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            var map = inner.GenLayer(xCoord, zCoord, sizeX, sizeZ);
            var result = new int[map.Length];
            for (int i = 0; i < map.Length; i++) result[i] = map[i] >= 0 && map[i] < swap.Length ? swap[map[i]] : map[i];
            return result;
        }
    }
}

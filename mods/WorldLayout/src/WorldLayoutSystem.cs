using System;
using System.Reflection;
using OverhaulCore.Planet;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;
using WorldLayout.Climate;
using WorldLayout.Plan;
using WorldLayout.Worldgen;

namespace WorldLayout
{
    /// <summary>
    /// Gives a new world its size and its planet, and puts the planet's maps in place of the game's own. Worlds made without
    /// the mod are left alone.
    /// </summary>
    public class WorldLayoutSystem : ModSystem
    {
        ICoreServerAPI sapi;

        /// <summary>Null in worlds without a planet.</summary>
        public WorldRecord Record { get; private set; }
        /// <summary>Null until the world generator starts, and in worlds without a planet.</summary>
        public PlanetPlan Plan { get; private set; }
        public Seasons Seasons { get; private set; }
        public bool Active => Record != null;

        // Right after GenMaps (0.1), so that its maps are replaced before anything uses them, and before the story places (0.2).
        // ModTemperature (0.1) must have added its climate handler before ours.
        public override double ExecuteOrder() => 0.11;

        public override void StartPre(ICoreAPI api)
        {
            if (api is not ICoreServerAPI server) return;
            sapi = server;
            var save = sapi.WorldManager.SaveGame;
            if (!save.IsNew) { Record = Load(save); return; }

            var config = save.WorldConfiguration;
            if (save.WorldType != "standard" || !config.GetAsBool("planetLayout", true)) return;
            Record = new WorldRecord { PlanVersion = PlanetPlan.Version, LandPercent = config.GetAsString("planetLand", "35").ToInt(35) };
            string drift = config.GetAsString("planetDrift", "any");
            if (Enum.TryParse<DriftPattern>(drift, true, out var pattern) && Enum.IsDefined(pattern)) Record.Drift = pattern.ToString();
            SetSize(config.GetAsString("planetSize", "800000x400000"));
            if (sapi.ModLoader.IsModEnabled("continentalworld") || sapi.ModLoader.IsModEnabled("iwantrealisticworlds"))
                Mod.Logger.Warning("Another mod that replaces the world's sea or climate maps is loaded. They will fight over the same maps; use only one of them.");
            Store();
        }

        WorldRecord Load(ISaveGame save)
        {
            var record = save.GetData<WorldRecord>(WorldRecord.Key);
            if (record == null) Mod.Logger.Notification("This world was made without World Layout, so it keeps the game's own maps.");
            else if (record.PlanVersion > PlanetPlan.Version)
                Mod.Logger.Warning("This world was planned by a newer version of World Layout ({0}, now {1}). New land may not line up with land that already exists.", record.PlanVersion, PlanetPlan.Version);
            return record;
        }

        public void Store() => sapi.WorldManager.SaveGame.StoreData(WorldRecord.Key, Record);

        /// <summary>
        /// The game's own size list belongs to another mod and has no size this large, so ours is a setting of its own. The
        /// game reads the size from its save object once more after mods have loaded.
        /// </summary>
        void SetSize(string size)
        {
            var parts = size.Split('x');
            if (parts.Length != 2) return;   // "custom": the game's width and length settings
            int x = parts[0].ToInt(), z = parts[1].ToInt();
            if (x < 1024 || z < 1024) return;
            try
            {
                object save = sapi.WorldManager.SaveGame;
                save.GetType().GetField("MapSizeX").SetValue(save, x);
                save.GetType().GetField("MapSizeZ").SetValue(save, z);
                sapi.WorldManager.SaveGame.WorldConfiguration.SetString("worldWidth", x.ToString());
                sapi.WorldManager.SaveGame.WorldConfiguration.SetString("worldLength", z.ToString());

                // Mods that look at the map size while they start should see the new one too.
                object server = sapi.World;
                object map = server.GetType().GetField("WorldMap", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(server);
                map?.GetType().GetMethod("Init", new[] { typeof(int), typeof(int), typeof(int) })?.Invoke(map, new object[] { x, sapi.WorldManager.MapSizeY, z });
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not set the world size to {0}; the size from the world settings is used. {1}", size, e);
            }
        }

        public override void Start(ICoreAPI api)
        {
            Seasons = new Seasons(api);
            api.Event.OnGetClimate += Seasons.OnGetClimate;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            if (!Active) return;
            // Nobody can walk or fall off the map.
            api.World.Config.SetString("worldEdge", "blocked");
            api.Event.InitWorldGenerator(InitWorldGen, "standard");
        }

        void InitWorldGen()
        {
            if (Plan == null)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Plan = new PlanetPlan(sapi.WorldManager.SeedWorldgen, sapi.WorldManager.MapSizeX, sapi.WorldManager.MapSizeZ, Record.LandPercent / 100f,
                    Record.PlanVersion >= PlanetPlan.DriftSince ? 1 : null, Enum.TryParse<DriftPattern>(Record.Drift, out var pattern) ? pattern : null, Record.PlanVersion);
                Seasons.Set(SeasonMap.From(Plan));
                Mod.Logger.Notification("Planet of {0:N0} by {1:N0} blocks planned in {2} ms: {3:P0} land, {4} continents, drift: {5}.", Plan.SizeX, Plan.SizeZ,
                    watch.ElapsedMilliseconds, Plan.LandShare(), Array.FindAll(Plan.Landmasses, l => l.Type >= LandType.Compact && l.Type <= LandType.Polar).Length, Record.PlanVersion >= PlanetPlan.DriftSince ? Plan.Pattern : "none");
            }
            sapi.ModLoader.GetModSystem<PlanetSystem>().Provide(Plan);

            var maps = sapi.ModLoader.GetModSystem<GenMaps>();
            var config = sapi.WorldManager.SaveGame.WorldConfiguration;
            // The game wants land in the middle of the map, where it would start. Story places add theirs after this.
            maps.requireLandAt.Clear();
            maps.oceanGen = new OceanLayer(Plan, maps.requireLandAt);
            maps.climateGen = new ClimateLayer(Plan, config);
            maps.landformsGen = new LandformLayer(Plan, sapi, config.GetString("landformScale", "1.0").ToFloat(1));
            maps.upheavelGen = new UpheavalLayer(Plan, maps.upheavelGen);
            Seasons.TakeLatitude(Mod.Logger);
        }
    }
}

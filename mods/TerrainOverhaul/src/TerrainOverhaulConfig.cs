using System;
using Vintagestory.API.Server;

namespace TerrainOverhaul
{
    /// <summary>ModConfig/terrainoverhaul.json. Changes only affect chunks generated afterwards.</summary>
    public class TerrainOverhaulConfig
    {
        /// <summary>Raise mountain ranges, in place of the game's own mountains and lake landforms. Fixed when a world is made.</summary>
        public bool Mountains = true;
        /// <summary>Raise plateaus, with mesas and buttes in dry land. Needs Mountains. Fixed when a world is made.</summary>
        public bool Plateaus = true;
        /// <summary>Shape badlands in dry land: banded ridges and gullies. Needs Mountains. Fixed when a world is made.</summary>
        public bool Badlands = true;
        /// <summary>Open a few long rift valleys inland. Needs Mountains. Fixed when a world is made.</summary>
        public bool Rifts = true;
        /// <summary>Make open plains and rolling hills in two thirds of the ordinary land. Needs Mountains. Fixed when a world is made.</summary>
        public bool Lowlands = true;
        /// <summary>Lay salt lakes in dry inland country, where rivers end. Needs Mountains. Fixed when a world is made.</summary>
        public bool SaltLakes = true;
        /// <summary>Scales how high mountains are (1 = the highest peaks reach a little under the world's ceiling).</summary>
        public float MountainHeight = 1f;
        /// <summary>In new worlds taller than 256: keep the sea at y=110, so that all the extra height goes to the mountains.</summary>
        public bool LowerSea = true;
        /// <summary>Shape valleys around rivers.</summary>
        public bool Valleys = true;
        /// <summary>Scales how wide valleys are (1 = default).</summary>
        public float ValleyWidth = 1f;
        /// <summary>Also shape valleys that have no river: side valleys in wet land, washes and canyons in dry land.</summary>
        public bool DryValleys = true;
        /// <summary>Share of dry, warm land that gets canyons, 0 to 1.</summary>
        public float CanyonShare = 0.5f;
        /// <summary>How deep canyons cut below the land around them, in blocks at world height 256.</summary>
        public int CanyonDepth = 28;
        /// <summary>Share of valley sides with river terraces, 0 to 1.</summary>
        public float TerraceShare = 0.35f;
        /// <summary>
        /// Inland ground below sea level only holds water where the sea, a river or a rainy climate supplies it. False: the
        /// game floods all of it, as it does without this mod.
        /// </summary>
        public bool FedLakes = true;
        /// <summary>Channels from snowy mountains keep a lake in low ground they reach, all year. Needs DryValleys.</summary>
        public bool SnowmeltLakes = true;
        /// <summary>How far below sea level dry land may go, in blocks. Canyons and side valleys may also cut down this far.</summary>
        public int DryDepth = 25;
        /// <summary>Rainfall (0 to 1) that keeps a lake filled without a river, in hot land. Colder land needs up to 45% less.</summary>
        public float LakeRainfall = 0.5f;

        /// <summary>Low ground that lies under the groundwater holds a lake without a river. Needs FedLakes. Fixed when a world is made.</summary>
        public bool GroundwaterLakes = true;
        /// <summary>How many places for a spring at the foot of a slope get one, 0 to 1.</summary>
        public float SpringShare = 0.6f;
        /// <summary>Narrow holes dug down to the groundwater fill with water.</summary>
        public bool Wells = true;

        static TerrainOverhaulConfig loaded;
        static ICoreServerAPI loadedFor;

        /// <summary>The settings file, read once per server start.</summary>
        public static TerrainOverhaulConfig Load(ICoreServerAPI api)
        {
            if (loadedFor == api) return loaded;
            const string file = "terrainoverhaul.json";
            TerrainOverhaulConfig cfg = null;
            bool broken = false;
            try { cfg = api.LoadModConfig<TerrainOverhaulConfig>(file); }
            catch (Exception e)
            {
                api.Logger.Error("[terrainoverhaul] ModConfig/{0} could not be read, using defaults: {1}", file, e.Message);
                broken = true;   // leave the broken file for its owner to fix
            }
            cfg ??= new TerrainOverhaulConfig();
            if (!broken) api.StoreModConfig(cfg, file);
            loadedFor = api;
            return loaded = cfg;
        }
    }
}

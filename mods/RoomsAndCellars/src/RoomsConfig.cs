using Newtonsoft.Json;
using Vintagestory.API.Common;

namespace RoomsAndCellars
{
    /// <summary>ModConfig/roomsandcellars.json on the server. Clients get the server's values through the world settings.</summary>
    public class RoomsConfig
    {
        private const string FileName = "roomsandcellars.json";
        private const string WorldKey = "roomsandcellars:config";

        /// <summary>Blocks of air a cellar cools fully, and how many more until nothing is left of the cooling.</summary>
        public int FullCoolingVolume = 343;
        public int FadeVolume = 1029;

        /// <summary>Share of the cooling a cellar keeps behind a drafty door.</summary>
        public float DraftyDoorCooling = 0.9f;

        public float ShelteredGlassBonus = 2f;
        public float ShelteredColdHunger = 0.5f;

        /// <summary>Drying and melting speed under a roof. The game uses 2 in a room and 0.5 outdoors.</summary>
        public float ShelteredDrying = 1.25f;

        public float VentCooling = 2f;
        public float IceCooling = 4f;
        public float ColdestCellar = 1f;

        /// <summary>FullCoolingVolume under a straw ceiling.</summary>
        public int StrawCoolingVolume = 600;
        public float WaterJarBonus = 2f;

        public static RoomsConfig Load(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Client)
            {
                string sent = api.World.Config.GetString(WorldKey);
                return sent == null ? new RoomsConfig() : JsonConvert.DeserializeObject<RoomsConfig>(sent);
            }

            RoomsConfig config = null;
            try
            {
                config = api.LoadModConfig<RoomsConfig>(FileName);
            }
            catch (JsonException e)
            {
                api.Logger.Error("[roomsandcellars] ModConfig/{0} can't be read, using the defaults: {1}", FileName, e.Message);
            }
            if (config == null)
            {
                config = new RoomsConfig();
                if (api.LoadModConfig(FileName) == null) api.StoreModConfig(config, FileName);
            }
            return config;
        }

        public void Share(ICoreAPI api) => api.World.Config.SetString(WorldKey, JsonConvert.SerializeObject(this));
    }
}

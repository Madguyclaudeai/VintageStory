using Vintagestory.API.Common;

namespace IndustryMachines
{
    /// <summary>ModConfig/industrymachines.json, read on the server.</summary>
    public class IndustryMachinesConfig
    {
        private const string FileName = "industrymachines.json";

        /// <summary>False takes away the machine's crafting recipe. Machines already placed keep working.</summary>
        public bool SpinningWheel = true;
        public bool Loom = true;
        /// <summary>False leaves sheep and goats as the game has them, without fleece.</summary>
        public bool Shearing = true;

        public static IndustryMachinesConfig Load(ICoreAPI api)
        {
            IndustryMachinesConfig config = null;
            try
            {
                config = api.LoadModConfig<IndustryMachinesConfig>(FileName);
            }
            catch (System.Exception e)
            {
                api.Logger.Error("[industrymachines] {0} can't be read, using the defaults: {1}", FileName, e.Message);
                return new IndustryMachinesConfig();
            }

            config ??= new IndustryMachinesConfig();
            api.StoreModConfig(config, FileName);
            return config;
        }
    }
}

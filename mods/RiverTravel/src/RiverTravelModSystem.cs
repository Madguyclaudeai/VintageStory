using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RiverTravel
{
    /// <summary>ModConfig/rivertravel.json on the server; the client gets the current strength through the world config.</summary>
    public class TravelConfig
    {
        /// <summary>How strongly currents carry boats. 1 = a calm river gives about 0.7 blocks a second.</summary>
        public float CurrentStrength = 1f;
        /// <summary>Rapids wear down boats that opt in with the riverTravel attribute (rafts and barges).</summary>
        public bool RapidsDamage = true;
        /// <summary>Rapids can tip riders out of those boats.</summary>
        public bool RapidsTipOver = true;
        /// <summary>An empty boat stays where you left it instead of drifting off.</summary>
        public bool EmptyBoatsStay = true;
    }

    public class RiverTravelModSystem : ModSystem
    {
        private const string StrengthKey = "rivertravelCurrentStrength";

        public static TravelConfig Config { get; private set; } = new TravelConfig();

        private Harmony harmony;

        public override void Start(ICoreAPI api)
        {
            // In single player both sides share this process, so the patches must go in once.
            if (!Harmony.HasAnyPatches(Mod.Info.ModID))
            {
                harmony = new Harmony(Mod.Info.ModID);
                harmony.PatchAll(typeof(RiverTravelModSystem).Assembly);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            const string file = "rivertravel.json";
            try
            {
                Config = api.LoadModConfig<TravelConfig>(file) ?? new TravelConfig();
                api.StoreModConfig(Config, file);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read " + file + ", using the defaults: " + e.Message);
                Config = new TravelConfig();
            }
            // The rider's own client moves the boat, so it has to use the server's number.
            api.World.Config.SetFloat(StrengthKey, Config.CurrentStrength);
            new TravelTestCommand(api).Register();
        }

        public static float CurrentStrength(IWorldAccessor world) => world.Config.GetFloat(StrengthKey, 1);

        public override void Dispose()
        {
            harmony?.UnpatchAll(Mod.Info.ModID);
            harmony = null;
        }
    }
}

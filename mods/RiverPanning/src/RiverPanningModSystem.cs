using System;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RiverPanning
{
    /// <summary>ModConfig/riverpanning.json</summary>
    public class PanningConfig
    {
        /// <summary>Chance per pan of an extra nugget where the ground upstream is as rich as it gets.</summary>
        public float UpstreamNuggetChance = 0.15f;
        /// <summary>Gravel from a river bar: chance of a second roll on the normal panning list.</summary>
        public float BarSecondRollChance = 0.5f;
        /// <summary>Gravel from a river bar: the upstream chance is multiplied by this.</summary>
        public float BarNuggetFactor = 2f;
        /// <summary>Game hours a sluice box needs for one block of gravel in calm river water.</summary>
        public double SluiceHoursPerBlock = 0.4;
        /// <summary>Make gravel bars on the inside of river bends (new chunks only).</summary>
        public bool GravelBars = true;
        /// <summary>Share of bends that get a bar.</summary>
        public float GravelBarChance = 0.75f;
    }

    public class RiverPanningModSystem : ModSystem
    {
        public const string Domain = "riverpanning";

        public static PanningConfig Config { get; private set; } = new PanningConfig();
        public UpstreamOres Upstream { get; private set; }

        private Harmony harmony;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("RiverPanning.BlockSluiceBox", typeof(BlockSluiceBox));
            api.RegisterBlockEntityClass("RiverPanning.SluiceBox", typeof(BlockEntitySluiceBox));

            // In single player both sides share this process, so the patches must go in once.
            if (!Harmony.HasAnyPatches(Mod.Info.ModID))
            {
                harmony = new Harmony(Mod.Info.ModID);
                harmony.PatchAll(typeof(RiverPanningModSystem).Assembly);
            }
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            LoadConfig(api);
            Upstream = new UpstreamOres(api);
            new PanningTestCommand(api, this).Register();
        }

        private void LoadConfig(ICoreServerAPI api)
        {
            const string file = "riverpanning.json";
            try
            {
                Config = api.LoadModConfig<PanningConfig>(file) ?? new PanningConfig();
                api.StoreModConfig(Config, file);
            }
            catch (Exception e)
            {
                Mod.Logger.Error("Could not read " + file + ", using the defaults: " + e.Message);
                Config = new PanningConfig();
            }
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(Mod.Info.ModID);
            harmony = null;
        }
    }
}

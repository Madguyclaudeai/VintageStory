using System;
using HarmonyLib;
using SmoothTerrain.Blocks;
using SmoothTerrain.Patches;
using Vintagestory.API.Common;

namespace SmoothTerrain
{
    /// <summary>Registers the blocks and patches that both the client and the server need.</summary>
    public class SmoothTerrainMod : ModSystem
    {
        private const string HarmonyId = "smoothterrain";
        // In single player the client and the server share one process, so the patches are counted.
        private static readonly object PatchLock = new object();
        private static Harmony shared;
        private static int users;
        private Harmony client;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("smoothterrain.SoilLayer", typeof(SoilLayer));
            api.RegisterBlockClass("smoothterrain.ForestFloorLayer", typeof(ForestFloorLayer));
            api.RegisterBlockClass("smoothterrain.LooseLayer", typeof(LooseLayer));
            api.RegisterBlockClass("smoothterrain.RockPiece", typeof(RockPiece));
            api.RegisterItemClass("smoothterrain.SoilClump", typeof(SoilClump));

            lock (PatchLock)
            {
                if (users++ == 0)
                {
                    shared = new Harmony(HarmonyId);
                    shared.CreateClassProcessor(typeof(CollisionBoxPatch)).Patch();
                    shared.CreateClassProcessor(typeof(SelectionBoxPatch)).Patch();
                    shared.CreateClassProcessor(typeof(LayerWear.BreakPatch)).Patch();
                    shared.CreateClassProcessor(typeof(LayerWear.DamagePatch)).Patch();
                    shared.CreateClassProcessor(typeof(LayerTilling.StartPatch)).Patch();
                    shared.CreateClassProcessor(typeof(LayerTilling.TillPatch)).Patch();
                }
            }

            if (api.Side == EnumAppSide.Client)
            {
                client = new Harmony(HarmonyId + ".client");
                try
                {
                    ClientPatches.Apply(client);
                }
                catch (Exception e)
                {
                    // The land still works without them, it only looks worse.
                    Mod.Logger.Error("Could not change how layers are drawn: {0}", e);
                }
            }
        }

        public override void AssetsFinalize(ICoreAPI api) => LayerTable.Build(api);

        public override void Dispose()
        {
            client?.UnpatchAll(HarmonyId + ".client");
            client = null;
            lock (PatchLock)
            {
                if (users > 0 && --users == 0)
                {
                    shared?.UnpatchAll(HarmonyId);
                    shared = null;
                }
            }
        }
    }
}

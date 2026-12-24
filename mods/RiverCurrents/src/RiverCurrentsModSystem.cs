using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace RiverCurrents
{
    public class RiverCurrentsModSystem : ModSystem
    {
        public const string HarmonyId = "rivercurrents";

        private Harmony harmony;

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("RiverCurrents.BlockRiverWater", typeof(BlockRiverWater));
            api.RegisterBlockClass("RiverCurrents.BlockRiverStill", typeof(BlockRiverStill));
            api.RegisterBlockClass("RiverCurrents.BlockRiverIce", typeof(BlockRiverIce));
            api.RegisterBlockClass("RiverCurrents.BlockSluiceGate", typeof(BlockSluiceGate));
            api.RegisterBlockClass("RiverCurrents.BlockFlume", typeof(BlockFlume));
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            // Water spreading only runs on the server, so the patch is only needed there.
            if (!Harmony.HasAnyPatches(HarmonyId))
            {
                harmony = new Harmony(HarmonyId);
                harmony.PatchAll(typeof(RiverCurrentsModSystem).Assembly);
            }

            TestRiverCommand.Register(sapi);
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(HarmonyId);
            harmony = null;
        }
    }
}

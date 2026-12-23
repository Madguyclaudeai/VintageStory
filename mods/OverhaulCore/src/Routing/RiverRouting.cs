using Vintagestory.API.Common;
using Vintagestory.API.Server;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// The one river plan of a world, shared by every mod that needs to know where rivers run. Nothing is planned, and
    /// nothing in the world changes, until a mod asks for it. Server side only.
    /// Set the options in StartServerSide; they are fixed once the first chunk has been planned.
    /// </summary>
    public class RiverRouting : ModSystem
    {
        ICoreServerAPI sapi;
        readonly object initLock = new object();
        RiverPlanner planner;
        TerrainEstimate terrain;

        public float SpringChance = 0.05f;
        public float DrySpringChance = 0.06f;
        public float HeightAdjust = 0f;
        public IRiverProfile Profile;
        public IGroundShaper Shaper;

        /// <summary>Null until <see cref="EnsureReady"/> has returned true.</summary>
        public RiverPlanner Planner => planner;
        /// <summary>Null until <see cref="EnsureReady"/> has returned true.</summary>
        public TerrainEstimate Terrain => terrain;

        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        // Before the mods that set options on it.
        public override double ExecuteOrder() => 0.01;

        public override void StartServerSide(ICoreServerAPI api) => sapi = api;

        /// <summary>True once the game's own world generator is set up and the planner can be used.</summary>
        public bool EnsureReady()
        {
            if (planner != null) return true;
            lock (initLock)
            {
                if (planner != null) return true;
                var est = new TerrainEstimate(sapi);
                if (!est.Ready || !est.Exact.Ready) return false;
                est.Offset = HeightAdjust;
                est.Shaper = Shaper;
                terrain = est;
                planner = new RiverPlanner(est, sapi.World.Seed)
                {
                    SpringChance = SpringChance, DrySpringChance = DrySpringChance, Profile = Profile
                };
                return true;
            }
        }
    }
}

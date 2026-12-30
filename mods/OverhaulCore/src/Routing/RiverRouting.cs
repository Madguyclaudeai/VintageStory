using System.Linq;
using OverhaulCore.Planet;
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
        const string GreatKey = "overhaulcore:greatrivers";
        ICoreServerAPI sapi;
        readonly object initLock = new object();
        RiverPlanner planner;
        TerrainEstimate terrain;

        public float SpringChance = 0.05f;
        public float DrySpringChance = 0.06f;
        public float HeightAdjust = 0f;
        public IRiverProfile Profile;
        public IGroundShaper Shaper;
        /// <summary>
        /// Lakes inland where rivers end instead of running on to the sea (salt lakes). The land there must lie below sea level.
        /// Like <see cref="Shaper"/>, it must depend only on position, and is called from several threads.
        /// </summary>
        public System.Func<int, int, bool> EndLakes;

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
                est.EndLakes = EndLakes;
                terrain = est;
                var planned = new RiverPlanner(est, sapi.World.SeedWorldgen)
                {
                    SpringChance = SpringChance, DrySpringChance = DrySpringChance, Profile = Profile
                };
                // A great river through land that is already there would end at a wall, so only new worlds get them.
                var save = sapi.WorldManager.SaveGame;
                if (save.IsNew) save.StoreData(GreatKey, true);
                if (save.GetData(GreatKey, false))
                {
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    planned.Great = new GreatRivers(sapi.ModLoader.GetModSystem<PlanetSystem>().Planet, sapi.World.SeedWorldgen, planned.IsSeaNode);
                    if (planned.Great.Rivers.Count > 0)
                        Mod.Logger.Notification("{0} great rivers planned in {1} ms, {2} to {3} blocks long.", planned.Great.Rivers.Count, watch.ElapsedMilliseconds,
                            planned.Great.Rivers.Min(r => r.Length), planned.Great.Rivers.Max(r => r.Length));
                }
                planner = planned;
                return true;
            }
        }
    }
}

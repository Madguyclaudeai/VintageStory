namespace OverhaulCore.Routing
{
    /// <summary>What the planner needs to know about the land before any chunk exists.</summary>
    public interface IRoutingTerrain
    {
        int SeaLevel { get; }
        /// <summary>
        /// Ground height as GenTerra makes it, with the land shaper's mountains on it, before valleys and river beds are cut.
        /// Routes are planned on this.
        /// </summary>
        float Height(int x, int z);
        bool IsSea(int x, int z, float height);
        /// <summary>Rainfall 0-255.</summary>
        int Rain(double x, double z);
        /// <summary>Yearly average temperature in degrees C at sea level.</summary>
        float Temperature(double x, double z);
    }

    /// <summary>
    /// Lets a mod raise or lower the land before rivers are planned on it (mountains, plateaus). Set it on the routing system
    /// at server start. The mod must give the finished chunks the same heights itself, and it must depend only on position and
    /// the game's own ground, so that every chunk and the planner agree. Called from several threads.
    /// </summary>
    public interface IGroundShaper
    {
        /// <summary>The height this column gets instead of <paramref name="ground"/>.</summary>
        float Shape(int x, int z, float ground);
    }

    /// <summary>
    /// Lets a mod cut rivers deeper than River Currents does on its own. Set it on the routing system at server start,
    /// before any chunk is planned. It must depend only on the node, so that every chunk agrees.
    /// </summary>
    public interface IRiverProfile
    {
        /// <summary>Blocks to lower the river's own level at this node by (0 = no change). It still never rises downstream.</summary>
        int ExtraDepth(RiverPlanner.NodeInfo node);

        /// <summary>
        /// The most the water may rise from the next node downstream to this one. Values under
        /// <see cref="RiverPlanner.MaxRisePerNode"/> are ignored.
        /// </summary>
        /// <param name="wanted">How far this node's own level lies above the water downstream.</param>
        int MaxRise(RiverPlanner.NodeInfo node, int wanted);
    }
}

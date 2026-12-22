namespace OverhaulCore.Routing
{
    /// <summary>What the planner needs to know about the land before any chunk exists.</summary>
    public interface IRoutingTerrain
    {
        int SeaLevel { get; }
        /// <summary>Ground height as GenTerra makes it, before any mod reshapes it. Routes are planned on this.</summary>
        float Height(int x, int z);
        bool IsSea(int x, int z, float height);
        /// <summary>Rainfall 0-255.</summary>
        int Rain(double x, double z);
        /// <summary>Yearly average temperature in degrees C at sea level.</summary>
        float Temperature(double x, double z);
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

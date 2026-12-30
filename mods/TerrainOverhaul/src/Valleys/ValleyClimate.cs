using System;
using OverhaulCore.Routing;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Valleys
{
    /// <summary>
    /// Where canyons and terraces occur, and how much deeper rivers cut because of it. Everything here depends only on
    /// position and seed, so all chunks (and River Currents, through the shared planner) agree.
    /// </summary>
    public class ValleyClimate : IRiverProfile
    {
        readonly TerrainOverhaulConfig config;
        readonly NormalizedSimplexNoise canyonNoise, terraceNoise;
        readonly Func<IRoutingTerrain> terrain;
        readonly float heightScale;

        /// <param name="terrain">Looked up on use: the terrain estimate only exists once world generation is set up.</param>
        public ValleyClimate(TerrainOverhaulConfig config, Func<IRoutingTerrain> terrain, long seed, int mapSizeY)
        {
            this.config = config;
            this.terrain = terrain;
            heightScale = Math.Max(1, mapSizeY / 256f);
            canyonNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 1800.0, 0.5, seed + 51203);
            terraceNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 260.0, 0.5, seed + 51204);
        }

        public static float Smooth(float from, float to, float x)
        {
            float t = GameMath.Clamp((x - from) / (to - from), 0, 1);
            return t * t * (3 - 2 * t);
        }

        /// <summary>
        /// 0 to 1: how much of a noise field lies in the chosen share, with a soft edge. The noise is roughly bell-shaped
        /// around 0.5 (sd about 0.15), so the share is turned into a cut-off with a logistic fit.
        /// </summary>
        static float ShareMask(double noise, float share, float edge)
        {
            if (share <= 0) return 0;
            if (share >= 1) return 1;
            float cut = 0.5f + 0.083f * (float)Math.Log((1 - share) / share);
            return Smooth(cut - edge, cut + edge, (float)noise);
        }

        /// <summary>0 to 1: canyon country (dry, warm, and one of the dry areas that has canyons).</summary>
        public float Canyon(int x, int z)
        {
            var t = terrain();
            float dry = Smooth(85, 60, t.Rain(x, z));
            if (dry <= 0) return 0;
            float warm = Smooth(6, 12, t.Temperature(x, z));
            if (warm <= 0) return 0;
            return dry * warm * ShareMask(canyonNoise.Noise(x, z), config.CanyonShare, 0.04f);
        }

        /// <summary>0 to 1: how strongly river terraces show at this column. It changes over a few hundred blocks, so often only one side of a valley has them.</summary>
        public float Terrace(double x, double z) => ShareMask(terraceNoise.Noise(x, z), config.TerraceShare, 0.05f);

        /// <summary>0 to 1: glacial (cold) valleys.</summary>
        public float Cold(int x, int z, float height)
        {
            var t = terrain();
            // The game cools by 1 degree C per about 6.4 blocks of height.
            float temp = t.Temperature(x, z) - Math.Max(0, height - t.SeaLevel) / 6.4f;
            return Smooth(1, -5, temp);
        }

        public int ExtraDepth(RiverPlanner.NodeInfo node)
        {
            float canyon = Canyon(node.X, node.Z);
            return canyon <= 0 ? 0 : (int)Math.Round(canyon * config.CanyonDepth * heightScale);
        }

        /// <summary>
        /// The further the land stands above the river, the steeper the river may climb, so rivers in mountains reach
        /// up into them in rapids and falls instead of ending in a pit deep inside the mountain.
        /// </summary>
        public int MaxRise(RiverPlanner.NodeInfo node, int wanted)
            => RiverPlanner.MaxRisePerNode + GameMath.Clamp((wanted - 16) / 5, 0, (int)(12 * heightScale));
    }
}

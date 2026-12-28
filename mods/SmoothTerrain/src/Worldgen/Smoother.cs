using System;
using System.Linq;
using SmoothTerrain.Blocks;
using Vintagestory.API.MathTools;

namespace SmoothTerrain.Worldgen
{
    /// <summary>
    /// Decides where layers go in one chunk column. Where Overhaul Core knows the slope the land was planned with, layers
    /// follow it. Everywhere else it only looks at how high the finished ground is, so it works on any land, whichever mods
    /// made it. The same land always gives the same result.
    /// </summary>
    public class Smoother
    {
        /// <summary>x, y and z from the chunk's corner, and the block id for the solid layer.</summary>
        public delegate void Place(int x, int y, int z, int blockId);

        private const int Margin = 8;
        private const int Size = 32 + 2 * Margin;
        /// <summary>A step of this many blocks is a wall. The ground is level up to its foot and its edge.</summary>
        private const int Wall = 3;
        private const int CraterRim = 3, CraterDepth = 8;
        /// <summary>Two steps closer together than this are a slope that is as steep as blocks can show.</summary>
        private const float Climb = 1.5f;

        /// <summary>Half a block, and a little for rounding.</summary>
        private const float PlanFits = 0.52f;

        private readonly LandBlocks blocks;
        private readonly SmoothTerrainConfig config;
        private readonly int reach;
        private readonly (int dx, int dz, float distance)[] around;
        private readonly int[] ground = new int[Size * Size];
        private readonly bool[] crater = new bool[Size * Size];

        public Smoother(LandBlocks blocks, SmoothTerrainConfig config)
        {
            this.blocks = blocks;
            this.config = config;
            reach = GameMath.Clamp(config.RampLength, 1, Margin);
            around = (from dx in Enumerable.Range(-reach, 2 * reach + 1)
                      from dz in Enumerable.Range(-reach, 2 * reach + 1)
                      let d = (float)Math.Sqrt(dx * dx + dz * dz)
                      where d > 0 && d <= reach
                      orderby d
                      select (dx, dz, d)).ToArray();
        }

        /// <summary>How far the planned ground is above the middle of the top block, NaN where there is no plan.</summary>
        private readonly float[] planned = new float[Size * Size];

        private int H(int x, int z) => ground[(z + Margin) * Size + x + Margin];

        /// <param name="blocked">Columns to leave alone, such as inside structures.</param>
        public void Smooth(ChunkWindow land, System.Func<int, int, int, bool> blocked, Place place)
        {
            for (int z = -Margin; z < 32 + Margin; z++)
                for (int x = -Margin; x < 32 + Margin; x++)
                {
                    int at = (z + Margin) * Size + x + Margin, h = GroundHeight(land, x, z);
                    ground[at] = h;
                    crater[at] = false;
                    // The plan only counts where the ground still is as planned, so not in caves, river beds and craters.
                    float plan = config.PlannedSlope ? land.Planned(x, z) - h : float.NaN;
                    planned[at] = Math.Abs(plan) <= PlanFits ? plan : float.NaN;
                    // Soil can lie over a meteorite, and the dip above it is what gives it away.
                    for (int y = h; y >= 0 && y > h - CraterDepth && !crater[at]; y--) crater[at] = blocks.Crater[land.Solid(x, y, z)];
                }

            for (int z = 0; z < 32; z++)
                for (int x = 0; x < 32; x++)
                {
                    int h = H(x, z);
                    if (h < 1 || h >= land.Height - 3 || blocked != null && blocked(x, h, z)) continue;
                    if (config.Layers && !NearCrater(x, z)) PlaceLayer(land, x, z, h, place);
                }
        }

        /// <summary>Meteorite craters keep their shape: no layers on or right around them.</summary>
        private bool NearCrater(int x, int z)
        {
            for (int dz = -CraterRim; dz <= CraterRim; dz++)
                for (int dx = -CraterRim; dx <= CraterRim; dx++)
                    if (crater[(z + dz + Margin) * Size + x + dx + Margin]) return true;
            return false;
        }

        /// <summary>The topmost full block of the ground, as it was before smoothing. Plants, trees and water don't count.</summary>
        public int GroundHeight(ChunkWindow land, int x, int z)
        {
            int y = Math.Min(land.TerrainHeight(x, z), land.Height - 2);
            if (y < 1) return 0;
            if (IsGround(land, x, y, z))
            {
                while (y < land.Height - 2 && IsGround(land, x, y + 1, z)) y++;
                return y;
            }
            while (y > 0 && !IsGround(land, x, y, z)) y--;
            return y;
        }

        private bool IsGround(ChunkWindow land, int x, int y, int z)
        {
            int id = land.Solid(x, y, z);
            return blocks.Ground[id] || land.IsCutLayer(x, z, LayerTable.Height(id));
        }

        // ---- Layers

        /// <summary>Layers up to this height are added on the ground. Higher ones are what is left of a cut block.</summary>
        public const int HighestAdded = 4;

        /// <summary>How far the ground should move, from half a block down to half a block up.</summary>
        public float Offset(int x, int z, int h)
        {
            float own = planned[(z + Margin) * Size + x + Margin];
            if (float.IsNaN(own)) return Guess(x, z, h);
            // On ground steeper than 45 degrees the plan makes some one block steps higher than a block. Both sides give way,
            // so they stay as easy to climb as they were.
            float raise = 0, lower = 0;
            foreach (var side in BlockFacing.HORIZONTALS)
            {
                int nx = x + side.Normali.X, nz = z + side.Normali.Z, step = H(nx, nz) - h;
                float other = planned[(nz + Margin) * Size + nx + Margin];
                if (float.IsNaN(other)) other = 0;
                if (step == 1) raise = Math.Max(raise, other - own);
                else if (step == -1) lower = Math.Max(lower, own - other);
            }
            return own + (raise - lower) / 2;
        }

        /// <summary>
        /// The offset without a plan. Steps are treated like contour lines
        /// on a map: the ground is at its old height halfway between two lines, and each line itself is a slope that is
        /// half cut from the upper block and half laid on the lower one. So the land keeps its height on the whole, and a
        /// dip or a bump stays one with a softer edge.
        /// </summary>
        private float Guess(int x, int z, int h)
        {
            float up = 0, down = 0, up2 = 0, down2 = 0;
            int sides = 0;
            foreach (var (dx, dz, distance) in around)
            {
                int d = H(x + dx, z + dz) - h;
                if (d <= -Wall || d >= Wall) continue;
                if (up == 0 && d > 0) up = distance;
                else if (down == 0 && d < 0) down = distance;
                if (up2 == 0 && d > 1) up2 = distance;
                else if (down2 == 0 && d < -1) down2 = distance;
                if (up > 0 && down > 0) break;
                if (d != 0 && (dx == 0 || dz == 0)) sides |= dx > 0 ? 1 : dx < 0 ? 2 : dz > 0 ? 4 : 8;
            }
            if (up == 0 && down == 0) return 0;
            bool enclosed = sides == 7 || sides == 11 || sides >= 13;
            if (up == 0) return -Ramp(down, down2, enclosed);
            if (down == 0) return Ramp(up, up2, enclosed);
            // The step itself is at the edge of the block, half a block before its middle.
            up -= 0.5f;
            down -= 0.5f;
            return down / (down + up) - 0.5f;
        }

        /// <summary>
        /// Flat ground on one side of a step. Before a single step it rises evenly. Where the ground goes on climbing, each
        /// block rises twice as much as the one before, 1/8, 1/4, 1/2, up to the slope of 1 or 2 itself.
        /// </summary>
        /// <param name="step">Distance to the step.</param>
        /// <param name="next">Distance to the step after it, or 0.</param>
        /// <param name="enclosed">Steps on three sides or more: the bottom of a dip or the top of a bump. Only its edge is softened.</param>
        private float Ramp(float step, float next, bool enclosed)
        {
            if (enclosed) return step >= 2.5f ? 0 : 0.5f * (1 - (step - 0.5f) / 2);
            if (next > 0 && next - step < Climb) return (float)Math.Pow(2, -step);
            return 0.5f * (1 - (step - 0.5f) / reach);
        }

        private void PlaceLayer(ChunkWindow land, int x, int z, int h, Place place)
        {
            int top = land.Solid(x, h, z);
            var layers = blocks.Layers[top];
            if (layers == null || land.Fluid(x, h, z) != 0) return;
            int plant = land.Solid(x, h + 1, z);
            if (plant != 0 && (!LayerTable.Rides(plant) || land.Solid(x, h + 2, z) != 0)) return;
            if (land.Fluid(x, h + 1, z) != 0 || land.Fluid(x, h + 2, z) != 0) return;

            int eighths = (int)Math.Round(Offset(x, z, h) * 8);
            if (eighths > 0)
            {
                if (WaterBeside(land, x, h + 1, z)) return;
                if (blocks.Under[top] != top) place(x, h, z, blocks.Under[top]);
                place(x, h + 1, z, layers[Math.Min(eighths, HighestAdded)]);
                if (plant != 0) place(x, h + 2, z, plant);
            }
            else if (eighths < 0)
            {
                // A cut block next to water would let it out, and one without ground below would fall.
                if (WaterBeside(land, x, h, z) || WaterBeside(land, x, h + 1, z) || !blocks.Ground[land.Solid(x, h - 1, z)]) return;
                place(x, h, z, layers[Math.Max(8 + eighths, HighestAdded + 1)]);
            }
        }

        private static bool WaterBeside(ChunkWindow land, int x, int y, int z) =>
            land.Fluid(x - 1, y, z) != 0 || land.Fluid(x + 1, y, z) != 0 || land.Fluid(x, y, z - 1) != 0 || land.Fluid(x, y, z + 1) != 0;
    }
}

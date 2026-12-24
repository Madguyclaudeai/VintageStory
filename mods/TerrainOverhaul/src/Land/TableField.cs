using System;
using OverhaulCore.Routing;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Plateaus, and the mesas and buttes left in front of them. A plateau is wherever a smooth field lies above zero, and its
    /// edge follows that field's zero line: near the heart it is all plateau, further out the field only surfaces in places,
    /// which leaves mesas and then buttes standing alone. In dry land the edge is a sheer cliff over a slope of rubble,
    /// mostly in two storeys. In wet land it is a steep green slope.
    /// It depends only on position and seed, so the river planner sees it too.
    /// </summary>
    public class TableField : IGroundShaper
    {
        readonly RangeMap ranges;
        readonly LandNoise outline, bend, inlets, blocks, edge, tall, storeys;
        readonly int sea;
        readonly float height;
        readonly bool noFins;

        /// <summary>What is left of the game's highest hills on top of a plateau and around it.</summary>
        const float LowHills = 9;
        /// <summary>A mesa needs the field to get this high somewhere near.</summary>
        const float Solid = 0.055f;
        /// <summary>Thickness of the rock layers that show as ledges in dry cliffs, in blocks.</summary>
        const float Layer = 9;
        /// <summary>How much further in than the first storey the second one starts, on the scale of <see cref="Field"/>.</summary>
        const float Setback = 0.2f;

        /// <param name="noFins">Leave out walls of rock only a few blocks thick. False in worlds made before 0.9.0, which have them.</param>
        public TableField(RangeMap ranges, long seed, int sea, int mapSizeY, bool noFins)
        {
            this.noFins = noFins;
            this.ranges = ranges;
            this.sea = sea;
            height = mapSizeY * 0.955f - sea;
            outline = new LandNoise(seed, 331); inlets = new LandNoise(seed, 332); blocks = new LandNoise(seed, 333);
            edge = new LandNoise(seed, 334); tall = new LandNoise(seed, 335); storeys = new LandNoise(seed, 336);
            bend = new LandNoise(seed, 337);
        }

        public float Shape(int x, int z, float ground)
        {
            var spot = ranges.At(x, z);
            float near = Smooth(0.03f, 0.25f, spot.Table);
            if (near <= 0) return ground;

            // Even ground, or the game's hills would hide the edges.
            float own = ground - (sea + 4);
            if (own > 0) own += (LowHills * (1 - (float)Math.Exp(-own / 45)) - own) * near;

            const float d = 6;
            float f = Field(x, z, spot.Table);
            float gx = (Field(x + d, z, spot.Table) - f) / d, gz = (Field(x, z + d, spot.Table) - f) / d;
            float slope = Math.Max(0.0009f, (float)Math.Sqrt(gx * gx + gz * gz));

            float full = height * (0.36f + 0.16f * tall.Fbm(x / 4200.0, z / 4200.0, 2)) * near;
            if (noFins && f < Solid && f / slope > -120)
            {
                // What the field reaches a little further up. Where that is hardly above zero there is no room for a mesa.
                float ahead = (22 + Math.Max(0, -f / slope)) / Math.Max(1e-6f, (float)Math.Sqrt(gx * gx + gz * gz));
                full *= Smooth(0.3f * Solid, Solid, Math.Max(f, Field(x + gx * ahead, z + gz * ahead, spot.Table)));
            }
            // Which part of the height the lower storey takes. Slow noise, so storeys run along a whole cliff.
            float lower = 0.5f + 0.35f * storeys.Fbm(x / 2600.0, z / 2600.0, 2);
            // Ribs and notches of the cliff, measured in blocks.
            float ragged = 9 * edge.Fbm(x / 62.0, z / 62.0, 2) + 3 * edge.Fbm(x / 17.0 + 50, z / 17.0, 2);
            // Layers of rock lie level through all mesas around, and dip a little over long distances.
            float layer = 5 * storeys.Fbm(x / 900.0 + 90, z / 900.0, 2);
            float h = Storey(f / slope + ragged, full * lower, spot.Dry, layer);
            h += Storey((f - Setback) / slope + ragged, full * (1 - lower), spot.Dry, layer + full * lower);
            return sea + 4 + own + h;
        }

        /// <summary>Above 0 on plateaus. Changes by about 1 over a thousand blocks.</summary>
        float Field(double x, double z, float table)
        {
            // The bend keeps outlines from looking like cut-out blobs.
            double bx = x + 55 * bend.Fbm(x / 210, z / 210, 2), bz = z + 55 * bend.Fbm(x / 210 + 80, z / 210 + 80, 2);
            float f = 2.2f * (table - 0.5f) + 0.6f * outline.Fbm(bx / 1300, bz / 1300, 3) + 0.24f * blocks.At(bx / 290, bz / 290);
            // Side canyons eat into the edge and fork on their way in, but leave the heart whole.
            float main = inlets.Ridge(bx / 700, bz / 700, 0.05f), fork = inlets.Ridge(bx / 260 + 40, bz / 260, 0.05f);
            return f - (0.5f * main * main * main + 0.3f * fork * fork * fork * (0.3f + main)) * Smooth(1.0f, 0.25f, f);
        }

        /// <summary>Height at <paramref name="d"/> blocks inside the rim (negative: in front of it).</summary>
        /// <param name="layer">Shifts the ledges up or down.</param>
        static float Storey(float d, float full, float dry, float layer)
        {
            if (full < 1) return 0;
            // Dry: rubble leans against the lower part, and the rest is a cliff of rock layers with narrow ledges between.
            float rubble = 0.3f * full, foot = rubble * 1.7f, wall = 3 + 0.09f * full, sheer = 0;
            if (d >= wall) sheer = full;
            else if (d >= 0)
            {
                float y = rubble + (full - rubble) * d / wall, k = (y + layer) / Layer, n = (float)Math.Floor(k);
                float ledges = (n + Smooth(0.38f, 0.62f, k - n)) * Layer - layer;
                // Rubble below and flat top above stay whole.
                sheer = Math.Clamp(ledges, rubble, full);
            }
            else if (d > -foot) sheer = rubble * (float)Math.Pow(1 + d / foot, 1.7);
            // Wet: one slope with a rounded shoulder and foot.
            float reach = full * 1.25f + 6;
            float green = full * Smooth(-reach, reach * 0.7f, d);
            return green + (sheer - green) * dry;
        }

        static float Smooth(float from, float to, float x) => RangeMap.Smooth(from, to, x);
    }
}

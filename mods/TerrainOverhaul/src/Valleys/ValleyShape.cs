using System;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Valleys
{
    /// <summary>
    /// The blend of valley kinds at a spot. The four weights add up to 1.
    /// </summary>
    public struct ValleyMix
    {
        public float V, U, Lowland, Canyon;

        public static ValleyMix Lerp(in ValleyMix a, in ValleyMix b, float t) => new ValleyMix
        {
            V = a.V + (b.V - a.V) * t, U = a.U + (b.U - a.U) * t,
            Lowland = a.Lowland + (b.Lowland - a.Lowland) * t, Canyon = a.Canyon + (b.Canyon - a.Canyon) * t
        };

        public void Add(in ValleyMix o, float w)
        {
            V += o.V * w; U += o.U * w; Lowland += o.Lowland * w; Canyon += o.Canyon * w;
        }
    }

    /// <summary>Cross-sections. Distances are in blocks, heights in blocks above the valley floor.</summary>
    public static class ValleyShape
    {
        public const float MaxHalfWidth = 300;
        /// <summary>The flat floor climbs one block over this many blocks from the river bank, so high water spreads step by step.</summary>
        public const float FloorRun = 15;
        const float LedgeStep = 7, TerraceStep = 4;

        /// <summary>Half width of the flat floor.</summary>
        public static float FloorHalfWidth(in ValleyMix m, float riverWidth)
        {
            float r = riverWidth / 2f;
            // Beside great rivers the plain grows more slowly than the river, or it would swallow the valley sides.
            float plain = 5 + 1.6f * Math.Min(riverWidth, 15) + 0.5f * Math.Max(0, riverWidth - 15);
            return r + 2.5f + m.V * 0.5f + m.U * (9 + r) + m.Lowland * plain + m.Canyon * 3;
        }

        /// <summary>Distance from the river to where the land is left alone, for land standing <paramref name="relief"/> blocks above the floor.</summary>
        public static float HalfWidth(in ValleyMix m, float floorHalf, float relief, float scale)
        {
            float side = m.V * (8 + 1.15f * relief) + m.U * (10 + 0.95f * relief) + m.Lowland * (16 + 3f * relief) + m.Canyon * (7 + 0.5f * relief);
            return Math.Min(MaxHalfWidth, floorHalf + side * scale);
        }

        /// <summary>Share of the original height above the floor that is kept, at u = 0 (edge of the floor) to 1 (rim).</summary>
        public static float Side(in ValleyMix m, float u)
        {
            u = GameMath.Clamp(u, 0, 1);
            float v = 1 - (float)Math.Pow(1 - u, 1.5);         // steep at the river, rounded shoulders
            float s = u * u * (3 - 2 * u);                     // gentle foot, steep middle
            float trough = u < 0.5f ? 2 * u * u : 1 - 2 * (1 - u) * (1 - u);
            return m.V * v + m.U * trough + (m.Lowland + m.Canyon) * s;
        }

        static float Steps(float h, float step, float sharp)
        {
            float k = (float)Math.Floor(h / step), f = h / step - k;
            float t = GameMath.Clamp((f - 0.5f) * sharp + 0.5f, 0, 1);
            return (k + t * t * (3 - 2 * t)) * step;
        }

        /// <summary>
        /// New ground height for a column.
        /// </summary>
        /// <param name="ground">Height the game gave it.</param>
        /// <param name="floor">Height of the valley floor here, its rise away from the river included.</param>
        /// <param name="bumps">Rolling ground on the floor, in blocks. Never raises land above what it was.</param>
        /// <param name="u">Position on the valley side: 0 floor edge, 1 rim.</param>
        /// <param name="terrace">0 to 1, strength of river terraces.</param>
        /// <param name="wobble">-1 to 1, small-scale noise that breaks up ledges.</param>
        public static float Height(float ground, float floor, float bumps, in ValleyMix m, float u, float terrace, float wobble)
        {
            float s = Side(m, u);
            float above = ground - floor;
            if (above <= 0)
            {
                // Low ground beside the river: raised toward the floor so the river isn't walled in by thin levees.
                // Deep holes are left alone.
                float lift = -above * (1 - s) * ValleyClimate.Smooth(28, 14, -above);
                return ground + lift;
            }

            float h = above * s;
            // Ledges and terraces fade out at the floor and the rim, where the ground must meet what is around it.
            float mid = GameMath.Clamp(5 * s, 0, 1) * GameMath.Clamp(5 * (1 - s), 0, 1);
            if (m.Canyon > 0)
            {
                // Rock ledges lie level across the canyon, so they follow the absolute height, not the floor.
                float y = floor + h + wobble * 1.5f;
                float ledge = Steps(y, LedgeStep, 2.6f) - wobble * 1.5f - floor;
                h += (ledge - h) * m.Canyon * mid;
            }
            float t = terrace * (1 - m.Canyon) * GameMath.Clamp((20 - h) / 6, 0, 1) * mid;
            if (t > 0) h += (Steps(h, TerraceStep, 2.2f) - h) * t;
            h = Math.Min(above, Math.Max(0, h) + bumps * (1 - s));
            return floor + h;
        }
    }
}

using System;

namespace SmoothTerrain.Worldgen
{
    /// <summary>What makes a flat rock face uneven: tall ribs and clefts, crossed by thin ledges. Depends only on the place.</summary>
    public static class CliffNoise
    {
        /// <summary>From -0.6 (the rock steps back) to 0.6 (it sticks out).</summary>
        public static float At(float x, float y, float z) =>
            0.6f * (0.6f * Smooth(x / 4, y / 11, z / 4, 1) + 0.4f * Smooth(x / 9, y / 2.5f, z / 9, 2));

        /// <summary>Random values on a grid, blended in between. -1 to 1.</summary>
        private static float Smooth(float x, float y, float z, int kind)
        {
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            float fx = Ease(x - ix), fy = Ease(y - iy), fz = Ease(z - iz);
            float sum = 0;
            for (int i = 0; i < 8; i++)
            {
                int dx = i & 1, dy = i >> 1 & 1, dz = i >> 2;
                sum += Value(ix + dx, iy + dy, iz + dz, kind) * (dx == 1 ? fx : 1 - fx) * (dy == 1 ? fy : 1 - fy) * (dz == 1 ? fz : 1 - fz);
            }
            return sum;
        }

        private static float Ease(float t) => t * t * (3 - 2 * t);

        private static float Value(int x, int y, int z, int kind)
        {
            unchecked
            {
                uint n = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2147483647u + (uint)kind * 1274126177u;
                n = (n ^ n >> 13) * 1274126177u;
                n = (n ^ n >> 16) * 2246822519u;
                n ^= n >> 13;
                return n / (float)uint.MaxValue * 2 - 1;
            }
        }
    }
}

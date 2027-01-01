using System;
using Vintagestory.API.MathTools;

namespace TerrainOverhaul.Valleys
{
    /// <summary>Shaded relief pictures of the ground before and after valleys, side by side.</summary>
    public static class ValleyMap
    {
        public const int Gap = 8;

        public static void Render(ValleyField field, int sea, Func<int, int, int> rawHeight, int x0, int z0, int size, int bpp, out byte[] rgb)
        {
            var before = new int[size * size];
            var after = new int[size * size];
            var dry = new bool[size * size];
            const int tile = 32;
            for (int tz = 0; tz < size; tz += tile)
                for (int tx = 0; tx < size; tx += tile)
                {
                    int ex = Math.Min(size, tx + tile), ez = Math.Min(size, tz + tile);
                    var segments = field.Collect(x0 + tx * bpp, z0 + tz * bpp, x0 + ex * bpp, z0 + ez * bpp);
                    for (int pz = tz; pz < ez; pz++)
                        for (int px = tx; px < ex; px++)
                        {
                            int x = x0 + px * bpp, z = z0 + pz * bpp;
                            int h = rawHeight(x, z);
                            before[pz * size + px] = h;
                            float wetness = field.Wetness(x, z);
                            after[pz * size + px] = field.NewHeight(segments, x, z, h, wetness);
                            dry[pz * size + px] = wetness < 0;
                        }
                }

            int w = size * 2 + Gap;
            rgb = new byte[w * size * 3];
            Shade(before, null, size, bpp, sea, rgb, w, 0);
            Shade(after, dry, size, bpp, sea, rgb, w, size + Gap);
        }

        static void Shade(int[] h, bool[] dry, int size, int bpp, int sea, byte[] rgb, int w, int offset)
        {
            for (int z = 0; z < size; z++)
                for (int x = 0; x < size; x++)
                {
                    int c = h[z * size + x];
                    float gx = (h[z * size + Math.Min(size - 1, x + 1)] - h[z * size + Math.Max(0, x - 1)]) / (2f * bpp);
                    float gz = (h[Math.Min(size - 1, z + 1) * size + x] - h[Math.Max(0, z - 1) * size + x]) / (2f * bpp);
                    // Light from the north-west.
                    float light = (0.8f + 0.4f * (gx + gz)) / (float)Math.Sqrt(1 + gx * gx + gz * gz);
                    light = GameMath.Clamp(light, 0.35f, 1.15f);
                    float r, g, b;
                    if (c < sea - 1 && !(dry?[z * size + x] ?? false)) { r = 45; g = 85; b = 150; light = 1; }
                    else if (c < sea)
                    {
                        // Dry land below sea level: sand to dark brown.
                        float t = GameMath.Clamp((sea - c) / 25f, 0, 1);
                        r = 215 - 90 * t; g = 185 - 100 * t; b = 125 - 75 * t;
                    }
                    else
                    {
                        float t = GameMath.Clamp((c - sea) / 90f, 0, 1);
                        r = 105 + 140 * t; g = 150 + 80 * t; b = 85 + 140 * t;
                    }
                    int i = (z * w + x + offset) * 3;
                    rgb[i] = (byte)Math.Min(255, r * light); rgb[i + 1] = (byte)Math.Min(255, g * light); rgb[i + 2] = (byte)Math.Min(255, b * light);
                }
        }
    }
}

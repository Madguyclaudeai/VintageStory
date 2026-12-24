using System;

namespace TerrainOverhaul.Land
{
    /// <summary>Waves that run along a given direction, for ribs and gullies down a slope.</summary>
    public class SlopeStripes
    {
        readonly LandNoise noise;

        public SlopeStripes(LandNoise noise) { this.noise = noise; }

        /// <summary>Radians the wave turns over one unit.</summary>
        public const float Turn = 2 * (float)Math.PI * 1.25f;

        /// <summary>A wave across the direction (<paramref name="ax"/>, <paramref name="az"/>), stitched together from patches with their own phase.</summary>
        public void At(double x, double z, float ax, float az, int octave, out float cos, out float sin)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            float c = 0, s = 0, all = 0;
            for (int j = -1; j <= 1; j++)
                for (int i = -1; i <= 1; i++)
                {
                    uint h = noise.Hash(ix + i + octave * 7919, iz + j - octave * 104729);
                    float dx = (float)(x - (ix + i + (h & 255) / 255f)), dz = (float)(z - (iz + j + ((h >> 8) & 255) / 255f));
                    float w = 1.2f - (dx * dx + dz * dz);
                    if (w <= 0) continue;
                    w *= w; w *= w;
                    float phase = (dx * ax + dz * az) * Turn;
                    c += w * (float)Math.Cos(phase); s += w * (float)Math.Sin(phase);
                    all += w;
                }
            if (all < 1e-6f) { cos = 1; sin = 0; return; }
            c /= all; s /= all;
            // Where patches disagree the wave gets weak; bring it back most of the way.
            float len = (float)Math.Sqrt(c * c + s * s);
            float k = 1 / Math.Max(0.35f, len);
            cos = c * k; sin = s * k;
        }
    }
}

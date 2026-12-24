using System;

namespace TerrainOverhaul.Land
{
    /// <summary>
    /// Seeded 2D noise for land shapes. Own code rather than the game's: it is cheaper than the game's simplex octaves, and a
    /// game update can never move a mountain in an existing world.
    /// </summary>
    public class LandNoise
    {
        readonly uint seed;

        public LandNoise(long seed, int salt)
        {
            unchecked { this.seed = Mix((uint)seed ^ Mix((uint)(seed >> 32) ^ (uint)salt * 0x9E3779B9u)); }
        }

        static uint Mix(uint h)
        {
            unchecked
            {
                h ^= h >> 16; h *= 0x85EBCA6B; h ^= h >> 13; h *= 0xC2B2AE35; h ^= h >> 16;
                return h;
            }
        }

        /// <summary>A random number that belongs to a grid point.</summary>
        public uint Hash(int x, int z)
        {
            unchecked { return Mix(seed ^ (uint)x * 0x8DA6B343u ^ (uint)z * 0xD8163841u); }
        }

        static readonly float[] GradX = new float[64], GradZ = new float[64];

        static LandNoise()
        {
            for (int i = 0; i < 64; i++) { GradX[i] = (float)Math.Cos(i * Math.PI / 32); GradZ[i] = (float)Math.Sin(i * Math.PI / 32); }
        }

        float Corner(int ix, int iz, float fx, float fz)
        {
            uint h = Hash(ix, iz) & 63;
            return GradX[h] * fx + GradZ[h] * fz;
        }

        /// <summary>One octave of gradient noise, about -1 to 1, 0 on average.</summary>
        public float At(double x, double z)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            float fx = (float)(x - ix), fz = (float)(z - iz);
            float u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fz * fz * fz * (fz * (fz * 6 - 15) + 10);
            float a = Corner(ix, iz, fx, fz), b = Corner(ix + 1, iz, fx - 1, fz);
            float c = Corner(ix, iz + 1, fx, fz - 1), d = Corner(ix + 1, iz + 1, fx - 1, fz - 1);
            float top = a + (b - a) * u, bottom = c + (d - c) * u;
            return (top + (bottom - top) * v) * 1.5f;
        }

        /// <summary>Several octaves, each twice as fine and half as strong; about -1 to 1.</summary>
        public float Fbm(double x, double z, int octaves)
        {
            float sum = 0, amp = 1, all = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += At(x + i * 31.7, z - i * 17.3) * amp;
                all += amp;
                amp *= 0.5f; x *= 2.03; z *= 2.03;
            }
            return sum / all * 1.25f;
        }

        /// <summary>1 on winding crest lines, falling to 0 between them. A larger <paramref name="round"/> gives rounder crests.</summary>
        public float Ridge(double x, double z, float round)
        {
            float n = At(x, z);
            float r = (float)Math.Sqrt(n * n + round * round) - round;
            float v = 1 - r * 2.1f;
            // Levels out toward 0 instead of stopping at a crease.
            return v > 0.3f ? v : 0.3f * (float)Math.Exp((v - 0.3f) / 0.3f);
        }
    }
}

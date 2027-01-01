using System;

namespace WorldLayout.Plan
{
    /// <summary>
    /// Seeded 2D gradient noise. Own code rather than the game's, so the planet plan can run and be drawn without the game,
    /// and so a game update can never move a continent in an existing world.
    /// </summary>
    public class PlanNoise
    {
        readonly uint seed;

        public PlanNoise(long seed, int salt)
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

        uint Hash(int x, int z)
        {
            unchecked { return Mix(seed ^ (uint)x * 0x8DA6B343u ^ (uint)z * 0xD8163841u); }
        }

        const float Diag = 0.70710678f;

        static float Grad(uint h, float x, float z)
        {
            switch (h & 7)
            {
                case 0: return x;
                case 1: return -x;
                case 2: return z;
                case 3: return -z;
                case 4: return (x + z) * Diag;
                case 5: return (x - z) * Diag;
                case 6: return (z - x) * Diag;
                default: return (-x - z) * Diag;
            }
        }

        /// <summary>One octave, about -1 to 1.</summary>
        public float At(double x, double z)
        {
            int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
            float fx = (float)(x - ix), fz = (float)(z - iz);
            float u = fx * fx * fx * (fx * (fx * 6 - 15) + 10), v = fz * fz * fz * (fz * (fz * 6 - 15) + 10);
            float a = Grad(Hash(ix, iz), fx, fz), b = Grad(Hash(ix + 1, iz), fx - 1, fz);
            float c = Grad(Hash(ix, iz + 1), fx, fz - 1), d = Grad(Hash(ix + 1, iz + 1), fx - 1, fz - 1);
            float top = a + (b - a) * u, bottom = c + (d - c) * u;
            return (top + (bottom - top) * v) * 1.6f;
        }

        /// <summary>Several octaves, about -1 to 1.</summary>
        public float Fbm(double x, double z, int octaves, float gain = 0.5f)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                sum += At(x + i * 17.3, z - i * 9.7) * amp;
                norm += amp;
                amp *= gain;
                x *= 2.03; z *= 2.03;
            }
            return sum / norm;
        }

        /// <summary>Several octaves with sharp crests, 0 to 1 (1 on a crest).</summary>
        public float Ridged(double x, double z, int octaves)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int i = 0; i < octaves; i++)
            {
                float r = 1 - Math.Min(1, Math.Abs(At(x + i * 31.7, z + i * 11.9)) * 1.4f);
                sum += r * r * amp;
                norm += amp;
                amp *= 0.5f;
                x *= 2.07; z *= 2.07;
            }
            return sum / norm;
        }
    }

    /// <summary>Small seeded random generator that gives the same numbers on every machine.</summary>
    public class PlanRandom
    {
        ulong state;

        public PlanRandom(long seed, int salt) { unchecked { state = (ulong)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)salt * 0xD1B54A32D192ED03UL; } Next(); Next(); }

        public uint Next()
        {
            unchecked
            {
                state += 0x9E3779B97F4A7C15UL;
                ulong z = state;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                return (uint)((z ^ (z >> 31)) >> 32);
            }
        }

        public float Float() => (Next() & 0xffffff) / (float)0x1000000;
        public float Range(float from, float to) => from + (to - from) * Float();
        public int Int(int max) => (int)(Next() % (uint)max);
    }
}

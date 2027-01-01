using System;
using System.Collections.Generic;

namespace RuinsOverhaul
{
    /// <summary>Small seeded random numbers that depend only on their inputs, so every chunk works out the same town.</summary>
    public struct Hash
    {
        ulong state;

        public Hash(long seed, int a, int b = 0, int c = 0)
        {
            state = Mix((ulong)seed ^ Mix((ulong)(uint)a | (ulong)(uint)b << 32) ^ Mix((ulong)(uint)c + 0x9E3779B97F4A7C15UL));
        }

        static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>0 (inclusive) to 1 (exclusive).</summary>
        public double Next()
        {
            state += 0x9E3779B97F4A7C15UL;
            return (Mix(state) >> 11) * (1.0 / (1UL << 53));
        }

        public double Range(double from, double to) => from + (to - from) * Next();
        /// <summary>Whole number from..to, both included.</summary>
        public int Int(int from, int to) => from + (int)(Next() * (to - from + 1));
        public bool Chance(double p) => Next() < p;
        public T Pick<T>(IReadOnlyList<T> list) => list[(int)(Next() * list.Count)];
        public long Long() { state += 0x9E3779B97F4A7C15UL; return (long)Mix(state); }

        /// <summary>One number, 0 to 1, for one place.</summary>
        public static double At(long seed, int x, int y, int z) => new Hash(seed, x, z, y).Next();

        /// <summary>Smooth value noise, 0 to 1. <paramref name="size"/> is the width of a blob in blocks.</summary>
        public static double Smooth(long seed, double x, double y, double z, double size)
        {
            x /= size; y /= size; z /= size;
            int ix = (int)Math.Floor(x), iy = (int)Math.Floor(y), iz = (int)Math.Floor(z);
            double fx = Ease(x - ix), fy = Ease(y - iy), fz = Ease(z - iz), sum = 0;
            for (int i = 0; i < 8; i++)
            {
                int a = i & 1, b = i >> 1 & 1, c = i >> 2;
                sum += At(seed, ix + a, iy + b, iz + c) * (a == 1 ? fx : 1 - fx) * (b == 1 ? fy : 1 - fy) * (c == 1 ? fz : 1 - fz);
            }
            return sum;
        }

        static double Ease(double t) => t * t * (3 - 2 * t);
    }
}

namespace Magic.Ley
{
    /// <summary>Small seeded random numbers that depend only on their inputs, so every chunk works out the same leylines.</summary>
    public struct Hash
    {
        ulong state;

        public Hash(long seed, long a, long b = 0, long c = 0)
        {
            state = Mix((ulong)seed ^ Mix((ulong)a + 0x9E3779B97F4A7C15UL) ^ Mix(Mix((ulong)b + 0xD1B54A32D192ED03UL)) ^ Mix((ulong)c * 0xA0761D6478BD642FUL + 7));
        }

        static ulong Mix(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>0 (inclusive) to 1 (exclusive).</summary>
        public double Next() => ((ulong)Long() >> 11) * (1.0 / (1UL << 53));

        public double Range(double from, double to) => from + (to - from) * Next();
        public int Int(int max) => (int)(Next() * max);
        public long Long() { state += 0x9E3779B97F4A7C15UL; return (long)Mix(state); }

        /// <summary>One number, 0 to 1, for one block.</summary>
        public static double At(long seed, int x, int y, int z) => new Hash(seed, x, z, y).Next();

        /// <summary>Smooth patches about <paramref name="size"/> blocks wide, 0 to 1, spread evenly enough to pick from a list.</summary>
        public static double Patch(long seed, double x, double z, double size)
        {
            x /= size; z /= size;
            int ix = (int)System.Math.Floor(x), iz = (int)System.Math.Floor(z);
            double tx = x - ix, tz = z - iz;
            tx = tx * tx * (3 - 2 * tx); tz = tz * tz * (3 - 2 * tz);
            double a = At(seed, ix, 0, iz) * (1 - tx) + At(seed, ix + 1, 0, iz) * tx, b = At(seed, ix, 0, iz + 1) * (1 - tx) + At(seed, ix + 1, 0, iz + 1) * tx;
            double v = a * (1 - tz) + b * tz;
            // Blending pulls values toward the middle; stretch them out again.
            return System.Math.Max(0, System.Math.Min(0.9999, (v - 0.5) * 1.5 + 0.5));
        }
    }
}

namespace GeologyProspecting.Worldgen
{
    /// <summary>Small seeded random numbers that depend only on their inputs, so every chunk computes the same deposit.</summary>
    public struct Hash
    {
        ulong state;

        public Hash(long seed, int a, int b, int c)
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
        public int Int(int max) => (int)(Next() * max);
        public long Long() { state += 0x9E3779B97F4A7C15UL; return (long)Mix(state); }

        /// <summary>One number, 0 to 1, for one block.</summary>
        public static double At(long seed, int x, int y, int z) => new Hash(seed, x, z, y).Next();
    }
}

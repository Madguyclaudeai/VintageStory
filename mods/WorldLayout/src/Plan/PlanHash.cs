namespace WorldLayout.Plan
{
    /// <summary>Random numbers by position, without state, so any thread gets the same answer.</summary>
    static class PlanHash
    {
        public static uint At(long seed, int x, int z)
        {
            unchecked
            {
                ulong h = (ulong)seed * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)x * 0xC2B2AE3D27D4EB4FUL ^ (ulong)(uint)z * 0x165667B19E3779F9UL;
                h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL;
                h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL;
                h ^= h >> 32;
                return (uint)h;
            }
        }

        /// <summary>0 up to, not including, 1.</summary>
        public static float Float(long seed, int x, int z) => (At(seed, x, z) >> 8) / 16777216f;
    }
}

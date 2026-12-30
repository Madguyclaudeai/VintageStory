using System.Collections.Generic;

namespace RiverCurrents
{
    /// <summary>
    /// Hash for packed long keys (x &lt;&lt; 32 ^ z and similar). long.GetHashCode folds the two halves together with xor,
    /// so nearby keys collide heavily (the terrain thread found this cost most of their generation time).
    /// </summary>
    public sealed class KeyComparer : IEqualityComparer<long>
    {
        public static readonly KeyComparer Instance = new KeyComparer();

        public bool Equals(long a, long b) => a == b;

        public int GetHashCode(long k)
        {
            ulong h = (ulong)k;
            h ^= h >> 33; h *= 0xff51afd7ed558ccdUL; h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL; h ^= h >> 33;
            return (int)h;
        }
    }
}

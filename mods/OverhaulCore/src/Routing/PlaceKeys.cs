using System.Collections.Generic;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// For dictionaries keyed by a place packed into one long (x in the upper half, z in the lower). .NET hashes such a key
    /// as x XOR z, which gives nearly every place in an area the same few hashes and makes lookups many times slower.
    /// </summary>
    public sealed class PlaceKeys : IEqualityComparer<long>
    {
        public static readonly PlaceKeys Comparer = new PlaceKeys();

        public bool Equals(long a, long b) => a == b;

        public int GetHashCode(long key)
        {
            unchecked
            {
                ulong h = (ulong)key * 0x9E3779B97F4A7C15UL;
                h ^= h >> 32; h *= 0xD6E8FEB86659FD93UL;
                return (int)(h >> 32);
            }
        }
    }
}

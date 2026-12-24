using System;
using System.Collections.Concurrent;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>
    /// River ice from accumulated freezing degree-days (AFDD), after real river ice:
    /// still and slow water skins over first, faster water needs a longer cold spell, rapids never freeze.
    /// Thickness grows as h = alpha * sqrt(AFDD) (Stefan's law) and melts by degree-days above zero.
    ///
    /// The model is driven only by the climate's temperature for each day, which the game computes from the date,
    /// so it gives the same answer whether a chunk stayed loaded or was away for months. That is what makes the
    /// chunk-load catch-up work both ways (no frozen river in June, no open river in December, part-frozen in early spring).
    /// </summary>
    public class IceModel
    {
        /// <summary>Tiers that can freeze, in the order of the arrays below.</summary>
        public static readonly RiverTier[] Tiers = { RiverTier.Still, RiverTier.Slow, RiverTier.Calm };

        // Per tier (Still, Slow, Calm). AFDD before a cover can start, growth coefficient (cm per sqrt(degC day)), melt (cm per degC day).
        static readonly float[] StartAfdd = { 2f, 20f, 60f };
        static readonly float[] Alpha = { 2.0f, 1.5f, 1.2f };
        static readonly float[] Melt = { 0.8f, 1.0f, 1.5f };

        /// <summary>Ice this thick (cm), times a per-block jitter of 0.5 to 1.5, shows as an ice block.</summary>
        public const float VisibleCm = 2f;

        readonly IWorldAccessor world;
        readonly ConcurrentDictionary<long, Entry> cache = new ConcurrentDictionary<long, Entry>(KeyComparer.Instance);

        class Entry
        {
            public int Day;
            public float[] H = new float[3];
            public float[] Afdd = new float[3];
            public readonly object Lock = new object();
        }

        public IceModel(IWorldAccessor world)
        {
            this.world = world;
        }

        public static int TierIndex(RiverTier tier)
        {
            switch (tier)
            {
                case RiverTier.Still: return 0;
                case RiverTier.Slow: return 1;
                case RiverTier.Calm: return 2;
                default: return -1;
            }
        }

        /// <summary>Ice thickness in cm for this tier at this position, as of the start of today.</summary>
        public float ThicknessCm(BlockPos pos, RiverTier tier)
        {
            int ti = TierIndex(tier);
            if (ti < 0) return 0;
            Entry e = Get(pos);
            lock (e.Lock) return e.H[ti];
        }

        public float Afdd(BlockPos pos, RiverTier tier)
        {
            int ti = TierIndex(tier);
            if (ti < 0) return 0;
            Entry e = Get(pos);
            lock (e.Lock) return e.Afdd[ti];
        }

        /// <summary>Whether water of this tier at pos should be ice now.</summary>
        public bool ShouldBeIce(BlockPos pos, RiverTier tier)
        {
            float h = ThicknessCm(pos, tier);
            return h > 0 && h >= VisibleCm * Jitter(pos);
        }

        /// <summary>0.5 to 1.5, fixed per block, so a river freezes and thaws in patches instead of all at once.</summary>
        public static float Jitter(BlockPos pos)
        {
            int h = GameMath.MurmurHash3Mod(pos.X, pos.Y, pos.Z, 1000);
            return 0.5f + h / 1000f;
        }

        /// <summary>Mean temperature of one game day at this position.</summary>
        public float DailyMean(BlockPos pos, int day)
        {
            var ba = world.BlockAccessor;
            // Four samples (midnight, 6, noon, 18): two at 6 and 18 missed the midday peak and read summers too cold.
            float sum = 0;
            for (int i = 0; i < 4; i++)
            {
                sum += ba.GetClimateAt(pos, EnumGetClimateMode.ForSuppliedDate_TemperatureOnly, day + i * 0.25).Temperature;
            }
            return sum / 4f;
        }

        Entry Get(BlockPos pos)
        {
            // One history per 32x32 column and 16 block band of height (temperature falls with altitude).
            int cx = pos.X >> 5, cz = pos.Z >> 5, band = pos.Y >> 4;
            long key = ((long)(cx & 0x3FFFFF) << 42) | ((long)(cz & 0x3FFFFF) << 20) | (long)(band & 0xFFFFF);
            if (cache.Count > 50000) cache.Clear();
            Entry e = cache.GetOrAdd(key, k => new Entry { Day = int.MinValue });

            int today = (int)Math.Floor(world.Calendar.TotalDays);
            lock (e.Lock)
            {
                if (e.Day == today) return e;
                int lookback = GameMath.Clamp(world.Calendar.DaysPerYear, 30, 400);
                var sample = new BlockPos((cx << 5) + 16, Math.Max(pos.Y, 1), (cz << 5) + 16, pos.dimension);

                int from;
                if (e.Day == int.MinValue || today < e.Day || today - e.Day > lookback)
                {
                    // Fresh replay over the past year: a year back the state is assumed ice free; any ice it had
                    // would have melted in the summer between, and in a climate that never thaws, a year grows a full cover.
                    Array.Clear(e.H, 0, 3);
                    Array.Clear(e.Afdd, 0, 3);
                    from = today - lookback;
                }
                else
                {
                    from = e.Day;
                }

                for (int day = from; day < today; day++)
                {
                    Step(e, DailyMean(sample, day));
                }
                e.Day = today;
                return e;
            }
        }

        static void Step(Entry e, float t)
        {
            for (int i = 0; i < 3; i++)
            {
                if (t < 0)
                {
                    e.Afdd[i] += -t;
                    if (e.H[i] > 0 || e.Afdd[i] >= StartAfdd[i])
                    {
                        e.H[i] = (float)Math.Sqrt(e.H[i] * e.H[i] + Alpha[i] * Alpha[i] * -t);
                    }
                }
                else
                {
                    e.H[i] = Math.Max(0, e.H[i] - Melt[i] * t);
                    // Open water warms back up: thaw days count four times against the frost tally, so a summer
                    // clears it and next winter's cover starts from scratch (0.4.3 test: still 300 in July).
                    if (e.H[i] <= 0) e.Afdd[i] = Math.Max(0, e.Afdd[i] - 4 * t);
                }
            }
        }
    }
}

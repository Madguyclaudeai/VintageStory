using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverCurrents
{
    /// <summary>What a river does on one day: its speed shift, and whether it floods or runs low.</summary>
    public struct SeasonPhase
    {
        /// <summary>-1 one tier faster (spring, snowmelt), +1 one tier slower (late summer), 0 normal.</summary>
        public int Shift;
        /// <summary>High water: one block up over the river and onto its floodplain.</summary>
        public bool Flood;
        /// <summary>Low water: edge shallows and fords drop.</summary>
        public bool Low;
        /// <summary>Snowmelt, mm of water a day (mean of the last week), at the catchment height.</summary>
        public float Melt;
        public float Snow;
        public float Rain;

        public string Name => Flood ? "flood" : Low ? "low" : Shift < 0 ? "high" : Shift > 0 ? "slow" : "normal";

        public override bool Equals(object obj) => obj is SeasonPhase o && o.Shift == Shift && o.Flood == Flood && o.Low == Low;
        public override int GetHashCode() => Shift * 4 + (Flood ? 1 : 0) + (Low ? 2 : 0);
        public int Code => (Shift + 1) * 4 + (Flood ? 1 : 0) + (Low ? 2 : 0);
    }

    /// <summary>
    /// River level through the year from the climate alone, like <see cref="IceModel"/>: a snowpack builds on frost days and
    /// melts by degree-days, so snowy catchments flood when their snow actually melts, and the answer is the same whether a
    /// chunk stayed loaded or not. The catchment is taken as 32 blocks above the river, where it is colder and melts later.
    /// </summary>
    public class SeasonModel
    {
        /// <summary>Blocks above the river the catchment's climate is read at.</summary>
        public const int CatchmentRise = 32;
        const float MeltPerDegree = 3f;       // mm of water per degree-day above zero
        const float PrecipPerRain = 4f;       // mm a day at rainfall 1

        readonly IWorldAccessor world;
        readonly IceModel temps;
        readonly ConcurrentDictionary<long, Entry> cache = new ConcurrentDictionary<long, Entry>(KeyComparer.Instance);

        /// <summary>Test aid: when set, every river uses this phase (/riverseason set).</summary>
        public SeasonPhase? Override;

        class Entry
        {
            public int Day = int.MinValue;
            public float Snow;
            public float[] MeltRing = new float[7];
            public float Rain;
            public readonly object Lock = new object();
        }

        public SeasonModel(IWorldAccessor world, IceModel temps)
        {
            this.world = world;
            this.temps = temps;
        }

        /// <summary>Year fraction, 0 = start of the year, northern seasons (as GameCalendar.GetSeasonRel) for a day.</summary>
        public float SeasonRel(BlockPos pos, double day)
        {
            int dpy = Math.Max(1, world.Calendar.DaysPerYear);
            float rel = (float)(((day % dpy) + dpy) % dpy / dpy);
            if (world.Calendar.GetHemisphere(pos) != EnumHemisphere.North) rel = (rel + 0.5f) % 1f;
            return rel;
        }

        public static bool IsSpring(float rel) => rel >= 0.2164f && rel < 0.4685f;
        public static bool IsLateSummer(float rel) => rel >= 0.60f && rel < 0.80f;
        public static bool IsWinter(float rel) => rel < 0.2164f || rel >= 0.9726f;

        /// <summary>The phase of a river at pos today.</summary>
        public SeasonPhase PhaseAt(BlockPos pos)
        {
            if (Override.HasValue) return Override.Value;
            var cfg = RiverRules.Config;
            var catchment = new BlockPos(pos.X, pos.Y + CatchmentRise, pos.Z, pos.dimension);
            Entry e = Get(catchment, out float melt);
            float rel = SeasonRel(pos, world.Calendar.TotalDays);
            var p = new SeasonPhase { Melt = melt, Rain = e.Rain };
            lock (e.Lock) p.Snow = e.Snow;

            Classify(ref p, rel);
            return p;
        }

        void Classify(ref SeasonPhase p, float rel)
        {
            var cfg = RiverRules.Config;
            bool spring = IsSpring(rel);
            p.Flood = cfg.SeasonFloods && (p.Melt >= cfg.FloodMelt || (spring && rel < 0.33f && p.Rain >= cfg.WetSpringRain && p.Snow <= 0));
            if (p.Flood || p.Melt >= cfg.RunMelt || (spring && p.Rain >= 0.25f)) p.Shift = -1;
            else if (IsLateSummer(rel) && p.Melt < 0.1f && p.Rain < 0.85f) p.Shift = 1;
            p.Low = cfg.SeasonLowWater && p.Shift == 1 && p.Rain < cfg.LowWaterMaxRain;
        }

        /// <summary>Test aid: the river's phase through the coming year at pos (12 lines), from a fresh climate replay.</summary>
        public List<string> Year(BlockPos pos)
        {
            var lines = new List<string>();
            var sample = new BlockPos(pos.X, pos.Y + CatchmentRise, pos.Z, pos.dimension);
            int dpy = Math.Max(12, world.Calendar.DaysPerYear);
            int today = (int)Math.Floor(world.Calendar.TotalDays);
            float rain = RainAt(sample);
            float precip = PrecipPerRain * rain, snow = 0;
            var ring = new float[7];
            int step = Math.Max(1, dpy / 12), next = today;
            for (int day = today - dpy; day < today + dpy; day++)
            {
                float t = temps.DailyMean(sample, day), m = 0;
                if (t < 0.5f) snow = Math.Min(snow + precip, 2000f);
                else { m = Math.Min(snow, MeltPerDegree * t); snow -= m; }
                ring[((day % 7) + 7) % 7] = m;
                if (day + 1 == next)
                {
                    float melt = 0; foreach (float r in ring) melt += r; melt /= 7f;
                    var p = new SeasonPhase { Melt = melt, Snow = snow, Rain = rain };
                    float rel = SeasonRel(pos, next);
                    Classify(ref p, rel);
                    lines.Add(string.Format("day {0} (year {1:0.00}): {2:0.0}C, snow {3:0} mm, melt {4:0.0} mm/day -> {5}", next, rel, t, snow, melt, p.Name));
                    next += step;
                }
            }
            return lines;
        }

        /// <summary>Snowmelt (mm a day, mean of a week) at pos today.</summary>
        public float MeltAt(BlockPos pos)
        {
            Get(pos, out float melt);
            return melt;
        }

        public float RainAt(BlockPos pos) => world.BlockAccessor.GetClimateAt(pos, EnumGetClimateMode.WorldGenValues)?.Rainfall ?? 0.5f;

        Entry Get(BlockPos pos, out float melt)
        {
            int cx = pos.X >> 5, cz = pos.Z >> 5, band = Math.Max(0, pos.Y) >> 4;
            long key = ((long)(cx & 0x3FFFFF) << 42) | ((long)(cz & 0x3FFFFF) << 20) | (long)(band & 0xFFFFF);
            if (cache.Count > 50000) cache.Clear();
            Entry e = cache.GetOrAdd(key, k => new Entry());
            int today = (int)Math.Floor(world.Calendar.TotalDays);
            lock (e.Lock)
            {
                if (e.Day != today)
                {
                    var sample = new BlockPos((cx << 5) + 16, Math.Max(pos.Y, 1), (cz << 5) + 16, pos.dimension);
                    int lookback = GameMath.Clamp(world.Calendar.DaysPerYear, 30, 400);
                    int from;
                    if (e.Day == int.MinValue || today < e.Day || today - e.Day > lookback)
                    {
                        // A year back the snowpack is taken as gone: in a climate that never thaws it stays at a year's snow.
                        e.Snow = 0;
                        Array.Clear(e.MeltRing, 0, e.MeltRing.Length);
                        e.Rain = RainAt(sample);
                        from = today - lookback;
                    }
                    else from = e.Day;
                    float precip = PrecipPerRain * e.Rain;
                    for (int day = from; day < today; day++)
                    {
                        float t = temps.DailyMean(sample, day);
                        float m = 0;
                        if (t < 0.5f) e.Snow = Math.Min(e.Snow + precip, 2000f);
                        else
                        {
                            m = Math.Min(e.Snow, MeltPerDegree * t);
                            e.Snow -= m;
                        }
                        e.MeltRing[((day % 7) + 7) % 7] = m;
                    }
                    e.Day = today;
                }
                float sum = 0;
                foreach (float m in e.MeltRing) sum += m;
                melt = sum / 7f;
                return e;
            }
        }
    }
}

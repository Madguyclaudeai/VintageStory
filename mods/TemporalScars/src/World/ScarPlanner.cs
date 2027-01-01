using System;
using System.Collections.Concurrent;
using Vintagestory.API.MathTools;

namespace TemporalScars
{
    /// <summary>Works out where scars and season pockets are, from the world seed alone. Safe to use from any thread.</summary>
    public class ScarPlanner
    {
        private readonly long seed;
        private readonly ScarConfig config;
        private readonly int mapSizeX, mapSizeZ;
        private readonly ConcurrentDictionary<long, Scar> scars = new ConcurrentDictionary<long, Scar>();
        private readonly ConcurrentDictionary<long, SeasonPocket> pockets = new ConcurrentDictionary<long, SeasonPocket>();

        /// <summary>Called with every newly planned scar, to add what happened to it since.</summary>
        public Action<Scar> OnPlanned;

        public ScarPlanner(long seed, ScarConfig config, int mapSizeX, int mapSizeZ)
        {
            this.seed = seed;
            this.config = config;
            this.mapSizeX = mapSizeX;
            this.mapSizeZ = mapSizeZ;
        }

        public int ScarCell(double v) => (int)Math.Floor(v / config.ScarSpacing);
        public int PocketCell(double v) => (int)Math.Floor(v / config.PocketSpacing);

        private static long Key(int cx, int cz) => ((long)cx << 32) | (uint)cz;

        /// <summary>The scar of a square, or null. A scar always stays inside its square.</summary>
        public Scar InCell(int cx, int cz) => scars.GetOrAdd(Key(cx, cz), k => Plan(k, cx, cz));

        public SeasonPocket PocketInCell(int cx, int cz) => pockets.GetOrAdd(Key(cx, cz), k => PlanPocket(k, cx, cz));

        /// <summary>The scar whose rim could reach this place, or null.</summary>
        public Scar Near(double x, double z) => InCell(ScarCell(x), ScarCell(z));

        private Random RandomFor(int cx, int cz, int salt)
        {
            long h = seed * 6364136223846793005L + cx * 341873128712L + cz * 132897987541L + salt * 2654435761L;
            h ^= h >> 31; h *= 0x7fb5d329728ea185L; h ^= h >> 27; h *= unchecked((long)0x81dadef4bc2dd44dL); h ^= h >> 33;
            return new Random((int)(h ^ (h >> 32)));
        }

        private bool TooCloseToSpawn(double x, double z, double reach, double distance)
        {
            double dx = x - mapSizeX / 2.0, dz = z - mapSizeZ / 2.0;
            return Math.Sqrt(dx * dx + dz * dz) - reach < distance;
        }

        private Scar Plan(long key, int cx, int cz)
        {
            var rand = RandomFor(cx, cz, 1);
            if (rand.NextDouble() >= config.ScarChance) return null;
            var scar = new Scar { Key = key, Seed = rand.Next() };
            scar.Radius = (float)(config.ScarMinRadius + Math.Pow(rand.NextDouble(), 1.5) * (config.ScarMaxRadius - config.ScarMinRadius));
            // In the middle of a chunk, so that the ruin at the heart fits in it and its neighbours.
            double margin = scar.Reach + 32, room = Math.Max(0, config.ScarSpacing - 2 * margin);
            scar.X = (int)(cx * (double)config.ScarSpacing + margin + rand.NextDouble() * room) / 32 * 32 + 16;
            scar.Z = (int)(cz * (double)config.ScarSpacing + margin + rand.NextDouble() * room) / 32 * 32 + 16;
            scar.Origin = (ScarOrigin)rand.Next(3);
            scar.LockedSeason = (float)rand.NextDouble();
            double reach = scar.Reach;
            if (scar.X < reach || scar.Z < reach || scar.X > mapSizeX - reach || scar.Z > mapSizeZ - reach || TooCloseToSpawn(scar.X, scar.Z, reach, config.DistanceFromSpawn)) return null;

            int count = Math.Max(4, (int)Math.Round(scar.Radius * scar.Radius / 14000));
            for (int tries = 0; tries < count * 8 && scar.Anomalies.Count < count; tries++)
            {
                // Clear of the heart and of the rim.
                double r = scar.Radius * (0.2 + 0.55 * Math.Sqrt(rand.NextDouble())), a = rand.NextDouble() * GameMath.TWOPI;
                var anomaly = new Anomaly
                {
                    // Every scar has at least one of each kind.
                    Kind = (AnomalyKind)(scar.Anomalies.Count < 3 ? scar.Anomalies.Count : rand.Next(3)),
                    X = scar.X + Math.Cos(a) * r,
                    Z = scar.Z + Math.Sin(a) * r,
                    Radius = 12 + rand.Next(13)
                };
                bool overlaps = false;
                foreach (var other in scar.Anomalies)
                {
                    double dx = other.X - anomaly.X, dz = other.Z - anomaly.Z, gap = other.Radius + anomaly.Radius + 4;
                    if (dx * dx + dz * dz < gap * gap) { overlaps = true; break; }
                }
                if (!overlaps) scar.Anomalies.Add(anomaly);
            }
            OnPlanned?.Invoke(scar);
            return scar;
        }

        private SeasonPocket PlanPocket(long key, int cx, int cz)
        {
            if (!config.SeasonPockets) return null;
            var rand = RandomFor(cx, cz, 2);
            if (rand.NextDouble() >= config.PocketChance) return null;
            var pocket = new SeasonPocket { Key = key, Radius = 28 + rand.Next(37) };
            double margin = pocket.Radius + 8, room = Math.Max(0, config.PocketSpacing - 2 * margin);
            pocket.X = (int)(cx * (double)config.PocketSpacing + margin + rand.NextDouble() * room);
            pocket.Z = (int)(cz * (double)config.PocketSpacing + margin + rand.NextDouble() * room);
            // The middle of a season, give or take. The game's year starts and ends in midwinter.
            pocket.LockedSeason = GameMath.Mod(rand.Next(4) * 0.25f + 0.03f + (float)rand.NextDouble() * 0.06f, 1f);
            if (TooCloseToSpawn(pocket.X, pocket.Z, pocket.Radius, config.DistanceFromSpawn * 0.2)) return null;
            return pocket;
        }
    }
}

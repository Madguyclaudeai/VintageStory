using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

namespace RuinsOverhaul.Planning
{
    /// <summary>An old road from one town to another, as points about 12 blocks apart.</summary>
    public class Road
    {
        public long Seed;
        public double Age;
        public TownPlan From, To;
        public (double x, double z)[] Points;
        public double MinX = double.MaxValue, MinZ = double.MaxValue, MaxX = double.MinValue, MaxZ = double.MinValue;

        public Road(TownPlan from, TownPlan to)
        {
            From = from; To = to;
            Seed = from.Seed ^ to.Seed;
            Age = (from.Age + to.Age) / 2;
            var a = Gate(from, to);
            var b = Gate(to, from);
            double dx = b.x - a.x, dz = b.z - a.z, length = Math.Sqrt(dx * dx + dz * dz);
            int n = Math.Max(2, (int)(length / 12));
            Points = new (double, double)[n + 1];
            for (int i = 0; i <= n; i++)
            {
                double t = i / (double)n, sway = Math.Sin(t * Math.PI) * (Hash.Smooth(Seed, i, 0, 0, 7) - 0.5) * Math.Min(150, length * 0.3);
                double x = a.x + dx * t - dz / length * sway, z = a.z + dz * t + dx / length * sway;
                Points[i] = (x, z);
                MinX = Math.Min(MinX, x); MaxX = Math.Max(MaxX, x);
                MinZ = Math.Min(MinZ, z); MaxZ = Math.Max(MaxZ, z);
            }
        }

        /// <summary>The end of the main street that lies closer to the other town.</summary>
        static (double x, double z) Gate(TownPlan town, TownPlan other)
        {
            var (u, _) = town.ToTown(other.X, other.Z);
            int end = u > 0 ? town.Radius : -town.Radius;
            return town.ToWorld(end, (int)Math.Round(town.Curve(end)));
        }

        public bool Touches(int x, int z, int size) => MaxX > x - 6 && MinX < x + size + 6 && MaxZ > z - 6 && MinZ < z + size + 6;

        /// <summary>Squared distance from a place to the piece of road after point i.</summary>
        public double DistanceSq(int i, double x, double z)
        {
            var (ax, az) = Points[i];
            double bx = Points[i + 1].x - ax, bz = Points[i + 1].z - az;
            double t = Math.Clamp(((x - ax) * bx + (z - az) * bz) / Math.Max(1e-6, bx * bx + bz * bz), 0, 1);
            double ox = x - ax - bx * t, oz = z - az - bz * t;
            return ox * ox + oz * oz;
        }
    }

    public class RoadPlanner
    {
        readonly TownPlanner towns;
        readonly ConcurrentDictionary<(int, int), Road[]> roads = new ConcurrentDictionary<(int, int), Road[]>();

        public RoadPlanner(TownPlanner towns) { this.towns = towns; }

        /// <summary>Roads that start in the town of one square: to the next town east and the next one south, up to two squares on.</summary>
        Road[] From(int cx, int cz)
        {
            if (roads.TryGetValue((cx, cz), out var list)) return list;
            var found = new List<Road>();
            var town = towns.PlanCell(false, cx, cz);
            if (town != null)
            {
                var east = towns.PlanCell(false, cx + 1, cz) ?? towns.PlanCell(false, cx + 2, cz);
                var south = towns.PlanCell(false, cx, cz + 1) ?? towns.PlanCell(false, cx, cz + 2);
                if (east != null) found.Add(new Road(town, east));
                if (south != null) found.Add(new Road(town, south));
            }
            if (roads.Count > 4000) roads.Clear();
            return roads[(cx, cz)] = found.ToArray();
        }

        public IEnumerable<Road> Near(int x, int z, int size)
        {
            int cx = x / TownPlanner.Cell, cz = z / TownPlanner.Cell;
            for (int dx = -3; dx <= 1; dx++)
                for (int dz = -3; dz <= 1; dz++)
                {
                    if (cx + dx < 0 || cz + dz < 0) continue;
                    foreach (var road in From(cx + dx, cz + dz)) if (road.Touches(x, z, size)) yield return road;
                }
        }
    }
}

using System;
using System.Collections.Generic;
using OverhaulCore.Routing;

namespace NewClimates.Regions
{
    /// <summary>
    /// Distance to the nearest planned river, so regions leave room for River Currents' beds and Terrain Overhaul's
    /// valleys. Only used when one of those mods is there.
    /// </summary>
    public class RiverDistance
    {
        const int Region = 512;
        public const float Far = 200;

        struct Line { public float Ax, Az, Bx, Bz; }

        readonly RiverPlanner planner;
        readonly Dictionary<(long, bool), Line[]> regions = new Dictionary<(long, bool), Line[]>();
        readonly object sync = new object();

        public RiverDistance(RiverPlanner planner) { this.planner = planner; }

        Line[] Lines(int rx, int rz, bool dry)
        {
            var key = (RiverPlanner.Key(rx, rz), dry);
            lock (sync)
            {
                if (regions.TryGetValue(key, out var lines)) return lines;
                int per = Region / RiverPlanner.Grid, i0 = rx * per, j0 = rz * per;
                var list = new List<Line>();
                foreach (var e in planner.PlanFor(i0, j0, i0 + per - 1, j0 + per - 1, dry).Edges)
                {
                    if (e.From.I < i0 || e.From.I >= i0 + per || e.From.J < j0 || e.From.J >= j0 + per) continue;
                    list.Add(new Line { Ax = e.From.X, Az = e.From.Z, Bx = e.To.X, Bz = e.To.Z });
                }
                if (regions.Count > 1024) regions.Clear();
                return regions[key] = list.ToArray();
            }
        }

        /// <param name="dry">Count channels that only carry water after rain or snowmelt too.</param>
        public float At(double x, double z, bool dry = false)
        {
            double best = Far * Far;
            int r0 = (int)Math.Floor((x - Far) / Region), r1 = (int)Math.Floor((x + Far) / Region);
            int s0 = (int)Math.Floor((z - Far) / Region), s1 = (int)Math.Floor((z + Far) / Region);
            for (int r = r0; r <= r1; r++)
                for (int s = s0; s <= s1; s++)
                    foreach (var l in Lines(r, s, dry))
                    {
                        double dx = l.Bx - l.Ax, dz = l.Bz - l.Az, len = dx * dx + dz * dz;
                        double t = len < 1e-6 ? 0 : Math.Clamp(((x - l.Ax) * dx + (z - l.Az) * dz) / len, 0, 1);
                        double ex = l.Ax + dx * t - x, ez = l.Az + dz * t - z, d = ex * ex + ez * ez;
                        if (d < best) best = d;
                    }
            return (float)Math.Sqrt(best);
        }
    }
}

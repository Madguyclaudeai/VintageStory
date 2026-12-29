using System;
using System.Linq;

namespace Magic.Ley
{
    /// <summary>One leyline: a gently curving path through a nexus, fading out at both ends. It carries one aspect.</summary>
    public class LeyLine
    {
        /// <summary>Blocks between two points of the path.</summary>
        public const int Step = 16;
        const int BlockSize = 16;

        public readonly long Id;
        public readonly int Aspect;
        public readonly double[] X, Z;
        /// <summary>Index of the point that lies on the line's own nexus.</summary>
        public readonly int Anchor;
        public readonly double MinX, MinZ, MaxX, MaxZ;

        /// <summary>Stretches that players made stronger: the place along the line, and how much.</summary>
        readonly (double at, double amount)[] boosts = Array.Empty<(double, double)>();
        /// <summary>Points that players have moved. Null when none were.</summary>
        readonly bool[] moved;
        /// <summary>Points to each side of a boost that feel it.</summary>
        const double BoostReach = 16;

        readonly double[] boxes;   // minX, minZ, maxX, maxZ per BlockSize segments, to skip far stretches quickly
        readonly double p1, p2, p3, p4;

        public int Segments => X.Length - 1;

        public LeyLine(long id, int aspect, double x, double z, double heading, double lengthBack, double lengthAhead, double curve, Hash rand)
        {
            Id = id;
            Aspect = aspect;
            p1 = rand.Range(0, Math.PI * 2); p2 = rand.Range(0, Math.PI * 2);
            p3 = rand.Range(0, Math.PI * 2); p4 = rand.Range(0, Math.PI * 2);
            int back = (int)(lengthBack / Step), ahead = (int)(lengthAhead / Step);
            Anchor = back;
            X = new double[back + ahead + 1];
            Z = new double[back + ahead + 1];
            X[back] = x; Z[back] = z;
            for (int dir = -1; dir <= 1; dir += 2)
                for (int i = back + dir; i >= 0 && i < X.Length; i += dir)
                {
                    double s = (i - back - dir * 0.5) * Step;
                    double angle = heading + curve * (Math.Sin(s / 310 + p1) - Math.Sin(p1) + 0.5 * (Math.Sin(s / 140 + p2) - Math.Sin(p2)));
                    X[i] = X[i - dir] + dir * Step * Math.Cos(angle);
                    Z[i] = Z[i - dir] + dir * Step * Math.Sin(angle);
                }

            boxes = Boxes(out MinX, out MinZ, out MaxX, out MaxZ);
        }

        /// <summary>A line with another path or other boosts, and all else the same.</summary>
        LeyLine(LeyLine from, double[] x, double[] z, (double, double)[] boosts, bool[] moved)
        {
            Id = from.Id; Aspect = from.Aspect; Anchor = from.Anchor;
            p1 = from.p1; p2 = from.p2; p3 = from.p3; p4 = from.p4;
            X = x; Z = z;
            this.moved = moved;
            this.boosts = boosts;
            boxes = Boxes(out MinX, out MinZ, out MaxX, out MaxZ);
        }

        /// <summary>
        /// The same line, pulled aside by (dx, dz) at one place and less and less for <paramref name="reach"/> points to both sides.
        /// It always stays fixed at its nexus.
        /// </summary>
        public LeyLine Bent(double at, double dx, double dz, double reach)
        {
            double[] x = (double[])X.Clone(), z = (double[])Z.Clone();
            var touched = (bool[])moved?.Clone() ?? new bool[x.Length];
            double toNexus = Math.Min(reach, Math.Abs(at - Anchor));
            for (int i = 0; i < x.Length; i++)
            {
                double t = Math.Abs(i - at) / (i > at == Anchor > at ? toNexus : reach);
                if (t >= 1 || i == Anchor) continue;
                double pull = Math.Cos(t * Math.PI / 2);
                x[i] += dx * pull * pull;
                z[i] += dz * pull * pull;
                touched[i] = true;
            }
            return new LeyLine(this, x, z, boosts, touched);
        }

        public LeyLine Boosted(double at, double amount) => new LeyLine(this, X, Z, boosts.Append((at, amount)).ToArray(), moved);

        /// <summary>Whether players have moved the line at this place.</summary>
        public bool Moved(double at) => moved != null && (moved[(int)at] || moved[Math.Min(Segments, (int)at + 1)]);

        double[] Boxes(out double minX, out double minZ, out double maxX, out double maxZ)
        {
            int n = (Segments + BlockSize - 1) / BlockSize;
            var boxes = new double[n * 4];
            minX = minZ = double.MaxValue; maxX = maxZ = double.MinValue;
            for (int b = 0; b < n; b++)
            {
                double x1 = double.MaxValue, z1 = double.MaxValue, x2 = double.MinValue, z2 = double.MinValue;
                for (int i = b * BlockSize; i <= Math.Min(Segments, (b + 1) * BlockSize); i++)
                {
                    x1 = Math.Min(x1, X[i]); x2 = Math.Max(x2, X[i]);
                    z1 = Math.Min(z1, Z[i]); z2 = Math.Max(z2, Z[i]);
                }
                boxes[b * 4] = x1; boxes[b * 4 + 1] = z1; boxes[b * 4 + 2] = x2; boxes[b * 4 + 3] = z2;
                minX = Math.Min(minX, x1); minZ = Math.Min(minZ, z1); maxX = Math.Max(maxX, x2); maxZ = Math.Max(maxZ, z2);
            }
            return boxes;
        }

        /// <summary>Strength of the line itself, 0 to 1, at a place along it (in points): strongest near its nexus, nothing at its ends.</summary>
        public double Strength(double at)
        {
            double half = at < Anchor ? Anchor : Segments - Anchor;
            if (half <= 0) return 0;
            double t = Math.Min(1, Math.Abs(at - Anchor) / half), s = (at - Anchor) * Step;
            double strength = (1 - t * t * t) * (0.8 + 0.2 * Math.Sin(s / 170 + p3));
            foreach (var (place, amount) in boosts)
                if (Math.Abs(at - place) < BoostReach) strength += amount * (1 - Math.Abs(at - place) / BoostReach);
            return Math.Min(1, strength);
        }

        /// <summary>How deep under the ground the vein's centre lies. Below 0 it stands out of the ground.</summary>
        public double Depth(double at)
        {
            double s = (at - Anchor) * Step;
            double depth = Math.Max(-1.5, 19 + 22 * Math.Sin(s / 95 + p4) + 13 * Math.Sin(s / 37 + p3));
            // It comes up to the surface at its nexus.
            double near = Math.Min(1, Math.Abs(s) / 90);
            return depth * near;
        }

        /// <summary>The closest point of the line within <paramref name="range"/> blocks. <paramref name="at"/> is the place along the line, in points.</summary>
        public bool Closest(double x, double z, double range, out double distance, out double at)
        {
            distance = range;
            at = -1;
            if (x < MinX - range || x > MaxX + range || z < MinZ - range || z > MaxZ + range) return false;
            for (int b = 0; b * 4 < boxes.Length; b++)
            {
                if (x < boxes[b * 4] - distance || z < boxes[b * 4 + 1] - distance || x > boxes[b * 4 + 2] + distance || z > boxes[b * 4 + 3] + distance) continue;
                int end = Math.Min(Segments, (b + 1) * BlockSize);
                for (int i = b * BlockSize; i < end; i++)
                {
                    double dx = X[i + 1] - X[i], dz = Z[i + 1] - Z[i];
                    // A bent line has longer segments than others.
                    double t = ((x - X[i]) * dx + (z - Z[i]) * dz) / Math.Max(1e-9, dx * dx + dz * dz);
                    t = t < 0 ? 0 : t > 1 ? 1 : t;
                    double ex = X[i] + t * dx - x, ez = Z[i] + t * dz - z, d = Math.Sqrt(ex * ex + ez * ez);
                    if (d < distance || at < 0 && d <= distance) { distance = d; at = i + t; }
                }
            }
            return at >= 0;
        }

        public bool Touches(double x1, double z1, double x2, double z2)
        {
            if (x2 < MinX || x1 > MaxX || z2 < MinZ || z1 > MaxZ) return false;
            for (int b = 0; b * 4 < boxes.Length; b++)
                if (x2 >= boxes[b * 4] && z2 >= boxes[b * 4 + 1] && x1 <= boxes[b * 4 + 2] && z1 <= boxes[b * 4 + 3]) return true;
            return false;
        }

        public void PointAt(double at, out double x, out double z)
        {
            int i = Math.Max(0, Math.Min(Segments - 1, (int)at));
            double t = at - i;
            x = X[i] + t * (X[i + 1] - X[i]);
            z = Z[i] + t * (Z[i + 1] - Z[i]);
        }

        /// <summary>Calls <paramref name="found"/> with every place where two lines cross.</summary>
        public static void Cross(LeyLine a, LeyLine b, Action<double, double, double, double> found)
        {
            if (a.MaxX < b.MinX || b.MaxX < a.MinX || a.MaxZ < b.MinZ || b.MaxZ < a.MinZ) return;
            for (int p = 0; p * 4 < a.boxes.Length; p++)
                for (int q = 0; q * 4 < b.boxes.Length; q++)
                {
                    if (a.boxes[p * 4 + 2] < b.boxes[q * 4] || b.boxes[q * 4 + 2] < a.boxes[p * 4] || a.boxes[p * 4 + 3] < b.boxes[q * 4 + 1] || b.boxes[q * 4 + 3] < a.boxes[p * 4 + 1]) continue;
                    int endA = Math.Min(a.Segments, (p + 1) * BlockSize), endB = Math.Min(b.Segments, (q + 1) * BlockSize);
                    for (int i = p * BlockSize; i < endA; i++)
                        for (int j = q * BlockSize; j < endB; j++)
                        {
                            double ax = a.X[i + 1] - a.X[i], az = a.Z[i + 1] - a.Z[i], bx = b.X[j + 1] - b.X[j], bz = b.Z[j + 1] - b.Z[j];
                            double det = ax * bz - az * bx;
                            if (Math.Abs(det) < 1e-9) continue;
                            double cx = b.X[j] - a.X[i], cz = b.Z[j] - a.Z[i];
                            double t = (cx * bz - cz * bx) / det, u = (cx * az - cz * ax) / det;
                            if (t < 0 || t >= 1 || u < 0 || u >= 1) continue;
                            found(a.X[i] + t * ax, a.Z[i] + t * az, i + t, j + u);
                        }
                }
        }
    }
}

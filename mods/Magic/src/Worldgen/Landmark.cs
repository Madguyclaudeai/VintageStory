using System;
using System.Collections.Generic;
using Magic.Ley;

namespace Magic.Worldgen
{
    public enum Material { Stone, CrystalA, CrystalB, CrystalAny, Trunk, Leaves, Ground, Air, Heart }

    /// <summary>
    /// The feature that marks a nexus, as a list of simple solids around its centre (y 0 is the top block of the
    /// ground there). Each chunk stamps the parts that reach into it, so nothing depends on which chunk comes first.
    /// </summary>
    public class Landmark
    {
        public abstract class Part
        {
            public Material Material;
            public double X1, Y1, Z1, X2, Y2, Z2;   // bounds
            /// <summary>Below 1 is inside.</summary>
            public abstract double At(double x, double y, double z);
            /// <summary>Share of the blocks that are placed.</summary>
            public double Density = 1;
        }

        /// <summary>A rod from one point to another, with its own thickness at each end.</summary>
        class Rod : Part
        {
            readonly double ax, ay, az, dx, dy, dz, ra, rb, len2;

            public Rod(Material m, double ax, double ay, double az, double bx, double by, double bz, double ra, double rb)
            {
                Material = m;
                this.ax = ax; this.ay = ay; this.az = az; this.ra = ra; this.rb = rb;
                dx = bx - ax; dy = by - ay; dz = bz - az;
                len2 = Math.Max(0.01, dx * dx + dy * dy + dz * dz);
                double r = Math.Max(ra, rb);
                X1 = Math.Min(ax, bx) - r; X2 = Math.Max(ax, bx) + r;
                Y1 = Math.Min(ay, by) - r; Y2 = Math.Max(ay, by) + r;
                Z1 = Math.Min(az, bz) - r; Z2 = Math.Max(az, bz) + r;
            }

            public override double At(double x, double y, double z)
            {
                double t = ((x - ax) * dx + (y - ay) * dy + (z - az) * dz) / len2;
                t = t < 0 ? 0 : t > 1 ? 1 : t;
                double ex = ax + t * dx - x, ey = ay + t * dy - y, ez = az + t * dz - z;
                return Math.Sqrt(ex * ex + ey * ey + ez * ez) / Math.Max(0.45, ra + t * (rb - ra));
            }
        }

        class Ball : Part
        {
            readonly double x, y, z, rx, ry, rz, shell;

            /// <param name="shell">Wall thickness as a share of the radius; 1 is solid.</param>
            public Ball(Material m, double x, double y, double z, double rx, double ry, double rz, double shell = 1)
            {
                Material = m;
                this.x = x; this.y = y; this.z = z; this.rx = rx; this.ry = ry; this.rz = rz; this.shell = shell;
                X1 = x - rx; X2 = x + rx; Y1 = y - ry; Y2 = y + ry; Z1 = z - rz; Z2 = z + rz;
            }

            public override double At(double px, double py, double pz)
            {
                double a = (px - x) / rx, b = (py - y) / ry, c = (pz - z) / rz, d = Math.Sqrt(a * a + b * b + c * c);
                return d < 1 - shell ? 2 : d;
            }
        }

        /// <summary>Half of a standing ring.</summary>
        class HalfRing : Part
        {
            readonly double y, r, thick, cos, sin, side;

            public HalfRing(Material m, double y, double r, double thick, double heading, int side)
            {
                Material = m;
                this.y = y; this.r = r; this.thick = thick; this.side = side;
                cos = Math.Cos(heading); sin = Math.Sin(heading);
                X1 = Z1 = -(r + thick); X2 = Z2 = r + thick; Y1 = y - r - thick; Y2 = y + r + thick;
            }

            public override double At(double px, double py, double pz)
            {
                double along = px * cos + pz * sin, across = pz * cos - px * sin;
                if (side > 0 ? along < 0 : along >= 0) return 2;
                double d = Math.Sqrt(along * along + (py - y) * (py - y)) - r;
                return Math.Sqrt(d * d + across * across) / thick;
            }
        }

        public readonly List<Part> Parts = new List<Part>();
        /// <summary>The nexus's heart, one block.</summary>
        public int HeartX, HeartY, HeartZ;

        void Add(Part p, double density = 1) { p.Density = density; Parts.Add(p); }

        public static Landmark Build(Nexus nexus, NexusTheme theme)
        {
            var mark = new Landmark();
            var rand = new Hash(nexus.Id, 77);
            double size = nexus.Size, r = nexus.Radius;
            double Ground(double x, double z) => theme.Profile(Math.Sqrt(x * x + z * z) / r, size);
            double floor = Ground(0, 0);
            bool wet = theme.FluidAt(0, size, out int fluidLevel);
            double turn = rand.Range(0, Math.PI * 2);

            // An islet or plinth carries the middle where the ground lies under a liquid.
            double top = wet ? fluidLevel + 1 : floor;
            if (wet) mark.Add(new Rod(Material.Stone, 0, floor - 3, 0, 0, top - 1, 0, 4 * size, 2.4 * size));

            switch (theme.Landmark)
            {
                case LandmarkKind.Spire:
                    mark.Add(new Rod(Material.Stone, 0, floor - 5, 0, rand.Range(-3, 3) * size, floor + 34 * size, rand.Range(-3, 3) * size, 4.4 * size, 0.4));
                    for (int i = 0, n = 5 + (int)(3 * size); i < n; i++)
                    {
                        double a = turn + i * Math.PI * 2 / n + rand.Range(-0.3, 0.3), d = rand.Range(4.5, 8) * size, h = rand.Range(7, 18) * size;
                        double x = Math.Cos(a) * d, z = Math.Sin(a) * d;
                        mark.Add(new Rod(i % 2 == 0 ? Material.CrystalA : Material.CrystalB, x, Ground(x, z) - 3, z, x * 1.5, Ground(x, z) + h, z * 1.5, 1.4 * Math.Sqrt(size), 0.4));
                    }
                    break;

                case LandmarkKind.Spikes:
                case LandmarkKind.Shards:
                {
                    // Spikes crown the rim of a crater, shards stand all over the middle.
                    bool rim = theme.Landmark == LandmarkKind.Spikes;
                    for (int i = 0, n = (int)((rim ? 9 : 16) * size); i < n; i++)
                    {
                        double a = turn + i * (rim ? Math.PI * 2 / n : 2.4), d = r * (rim ? rand.Range(0.3, 0.36) : 0.12 + 0.5 * Math.Sqrt((i + 0.5) / n));
                        double x = Math.Cos(a) * d, z = Math.Sin(a) * d, h = rand.Range(4, rim ? 9 : 11) * Math.Sqrt(size), lean = rand.Range(-0.35, 0.45) * h;
                        var m = i % 3 == 0 ? Material.CrystalA : i % 3 == 1 ? Material.Stone : Material.CrystalB;
                        mark.Add(new Rod(m, x, Ground(x, z) - 3, z, x + Math.Cos(a) * lean, Ground(x, z) + h, z + Math.Sin(a) * lean, rand.Range(0.9, 1.7) * Math.Sqrt(size), 0.3));
                    }
                    break;
                }

                case LandmarkKind.Stones:
                    for (int ring = 0; ring < (nexus.Tier == NexusTier.Minor ? 1 : 2); ring++)
                    {
                        double d = r * (ring == 0 ? 0.68 : 0.8);
                        int n = (int)((ring == 0 ? 8 : 13) * Math.Sqrt(size));
                        for (int i = 0; i < n; i++)
                        {
                            double a = turn + i * Math.PI * 2 / n, x = Math.Cos(a) * d, z = Math.Sin(a) * d, h = (ring == 0 ? rand.Range(6, 9) : rand.Range(2, 5)) * Math.Sqrt(size);
                            mark.Add(new Rod(Material.Stone, x, Ground(x, z) - 3, z, x, Ground(x, z) + h, z, 1.5 * Math.Sqrt(size), 1.1 * Math.Sqrt(size)));
                            if (ring == 0) mark.Add(new Ball(i % 2 == 0 ? Material.CrystalA : Material.CrystalB, x, Ground(x, z) + h + 1.5, z, 1.2, 1.6, 1.2));
                        }
                    }
                    break;

                case LandmarkKind.Tree:
                {
                    double h = 15 * size, x = 0, z = 0, y = top - 3, lean = rand.Range(1, 3) * size;
                    double bx = Math.Cos(turn) * lean, bz = Math.Sin(turn) * lean;
                    mark.Add(new Rod(Material.Trunk, x, y, z, bx, top + h, bz, 2.1 * size, 1.1 * size));
                    for (int i = 0; i < 6; i++)
                    {
                        double a = turn + i * Math.PI / 3, reach = rand.Range(4, 6.5) * size;
                        mark.Add(new Rod(Material.Trunk, 0, top + 1.5, 0, Math.Cos(a) * reach, top - 2, Math.Sin(a) * reach, 1.1 * size, 0.6));
                    }
                    // The crown first, so the branches show through it.
                    var crown = new List<Part>();
                    for (int i = 0, n = 6 + (int)(2 * size); i < n; i++)
                    {
                        double a = turn + i * Math.PI * 2 / n + rand.Range(-0.3, 0.3), reach = rand.Range(6, 9) * size, up = top + h + rand.Range(-3, 4) * size;
                        double ex = bx + Math.Cos(a) * reach, ez = bz + Math.Sin(a) * reach, w = rand.Range(3.6, 5) * size;
                        mark.Add(new Rod(Material.Trunk, bx * 0.8, top + h * 0.75, bz * 0.8, ex, up, ez, 0.9 * size, 0.5));
                        crown.Add(new Ball(Material.Leaves, ex, up + 1, ez, w, w * 0.6, w, 0.55));
                    }
                    crown.Add(new Ball(Material.Leaves, bx, top + h + 3 * size, bz, 6 * size, 3.6 * size, 6 * size, 0.5));
                    foreach (var c in crown) mark.Add(c, 0.75);
                    break;
                }

                case LandmarkKind.Ring:
                {
                    double ringR = 9 * size, y = top + ringR * 0.75;
                    bool crystal = theme.Stone == "@crystal";
                    mark.Add(new HalfRing(crystal ? Material.CrystalA : Material.Stone, y, ringR, 1.5 * Math.Sqrt(size), turn, 1));
                    mark.Add(new HalfRing(crystal ? Material.CrystalB : Material.Stone, y, ringR, 1.5 * Math.Sqrt(size), turn, -1));
                    for (int side = -1; side <= 1; side += 2)
                    {
                        // Feet that hold the ring in the ground or on the lake bed.
                        double x = Math.Cos(turn) * ringR * 0.7 * side, z = Math.Sin(turn) * ringR * 0.7 * side;
                        mark.Add(new Rod(Material.Stone, x, Ground(x, z) - 3, z, x, y - ringR * 0.6, z, 2.4 * Math.Sqrt(size), 1.6 * Math.Sqrt(size)));
                        mark.Add(new Ball(side > 0 ? Material.CrystalA : Material.CrystalB, 0, y + (ringR + 2.5) * side * (side > 0 ? 1 : 0.6), 0, 1.4 * size, 2 * size, 1.4 * size));
                    }
                    break;
                }

                case LandmarkKind.Monolith:
                    mark.Add(new Rod(Material.Stone, 0, floor - 4, 0, 0, top + 1, 0, 4.5 * size, 3 * size));
                    // A great crystal hangs above its plinth, one aspect growing into the other.
                    mark.Add(new Rod(Material.CrystalA, 0, top + 12 * size, 0, 0, top + 25 * size, 0, 3.4 * size, 0.4));
                    mark.Add(new Rod(Material.CrystalB, 0, top + 12 * size, 0, 0, top + 6 * size, 0, 3.4 * size, 0.4));
                    break;

                case LandmarkKind.Floating:
                    for (int i = 0, n = (int)(7 * size); i < n; i++)
                    {
                        double a = turn + i * 2.4, d = r * 0.6 * Math.Sqrt((i + 0.3) / n), w = rand.Range(2, 4.2) * Math.Sqrt(size);
                        double x = Math.Cos(a) * d, z = Math.Sin(a) * d, y = rand.Range(9, 22) * Math.Sqrt(size);
                        mark.Add(new Ball(Material.Stone, x, y, z, w, w * 0.7, w));
                        mark.Add(new Ball(Material.Ground, x, y + w * 0.6, z, w * 0.85, w * 0.35, w * 0.85));
                        mark.Add(new Rod(i % 2 == 0 ? Material.CrystalA : Material.CrystalB, x, y - w * 0.4, z, x, y - w * 0.7 - rand.Range(2, 5), z, 1.2, 0.3));
                    }
                    break;

                case LandmarkKind.Geode:
                {
                    double w = 9 * size;
                    mark.Add(new Ball(Material.Stone, 0, 0, 0, w, w * 0.8, w, 0.2));
                    mark.Add(new Ball(Material.CrystalB, 0, 0, 0, w * 0.82, w * 0.66, w * 0.82, 0.12), 0.85);
                    // Cut open on one side.
                    mark.Add(new Ball(Material.Air, Math.Cos(turn) * w, w * 0.45, Math.Sin(turn) * w, w * 0.75, w * 0.62, w * 0.75));
                    mark.Add(new Rod(Material.Ground, 0, -w * 0.8, 0, 0, -1.6, 0, w * 0.6, w * 0.3));
                    break;
                }

                case LandmarkKind.Overgrowth:
                    // The spire that once stood here, broken off and lying beside its stump.
                    mark.Add(new Rod(Material.CrystalAny, 0, floor - 5, 0, 1, floor + 13, 1, 7, 4.5));
                    mark.Add(new Rod(Material.CrystalAny, Math.Cos(turn) * 13, Ground(13, 0) + 3, Math.Sin(turn) * 13, Math.Cos(turn) * 44, Ground(44, 0) + 2, Math.Sin(turn) * 44, 4.5, 0.5));
                    for (int i = 0; i < 110; i++)
                    {
                        double a = i * 2.39996, d = 11 + (r * 0.95 - 11) * Math.Sqrt((i + rand.Next()) / 110), x = Math.Cos(a) * d, z = Math.Sin(a) * d;
                        double h = rand.Range(3, 15) * (1.15 - d / r), lx = rand.Range(-0.6, 0.6) * h, lz = rand.Range(-0.6, 0.6) * h;
                        mark.Add(new Rod(i % 2 == 0 ? Material.CrystalAny : i % 4 == 1 ? Material.CrystalA : Material.CrystalB, x, Ground(x, z) - 2, z, x + lx, Ground(x, z) + h, z + lz, rand.Range(0.8, 2.2), 0.3));
                    }
                    break;
            }

            // The heart stands a little off the middle, where a player can walk up to it.
            double off = theme.Landmark == LandmarkKind.Spire ? 12 * size
                : theme.Landmark == LandmarkKind.Tree ? 3.2 * size
                : theme.Landmark == LandmarkKind.Overgrowth ? 9 : 0;
            mark.HeartX = (int)Math.Round(Math.Cos(turn + 0.6) * off);
            mark.HeartZ = (int)Math.Round(Math.Sin(turn + 0.6) * off);
            double under = wet && off < 4 * size ? top : Ground(mark.HeartX + 0.5, mark.HeartZ + 0.5);
            if (theme.Landmark == LandmarkKind.Monolith) under = top + 1 + 3 * size;
            if (theme.Landmark == LandmarkKind.Geode) under = -1;
            mark.HeartY = (int)Math.Round(under) + 2;
            // A crystal foot, so it can't be dug loose.
            mark.Add(new Rod(Material.CrystalA, mark.HeartX + 0.5, mark.HeartY - 5, mark.HeartZ + 0.5, mark.HeartX + 0.5, mark.HeartY - 0.6, mark.HeartZ + 0.5, 1.6, 0.8));
            return mark;
        }
    }
}

using System;
using Vintagestory.API.MathTools;

namespace GeologyProspecting.Worldgen
{
    /// <summary>
    /// One planned deposit. <see cref="Edge"/> says for any block how far inside the deposit it lies. The answer only
    /// depends on the plan, so each chunk can stamp its own part.
    /// </summary>
    public class OreBody
    {
        public OreSpec Spec;
        public BodyShape Shape;
        public long Seed;
        /// <summary>Middle. Cy is measured as if the ground were at sea level when the ore follows the surface.</summary>
        public double Cx, Cy, Cz;
        /// <summary>Half length along the strike, half width across it (or half depth of a vein), half thickness.</summary>
        public double A, B, T;
        /// <summary>Vein: unit normal. Others: strike direction and dip.</summary>
        double nx, ny, nz, sx, sz;
        public double Volume;
        public int BaseGrade;
        public bool Signs;
        /// <summary>Greatest distance from the middle to the sides, and up or down.</summary>
        public double Reach, ReachY;
        double[] planes;   // stockwork: nx, ny, nz, offset per veinlet

        public double StrikeDegrees => (Math.Atan2(sx, -sz) * GameMath.RAD2DEG + 360) % 180;

        const double Wobble = 2.5;

        public OreBody(OreSpec spec, long seed, double cx, double cy, double cz, double strike, double size, ref Hash rand)
        {
            Spec = spec; Seed = seed; Cx = cx; Cy = cy; Cz = cz;
            Shape = spec.Settings.Shape;
            double v = spec.BodyVolume * size;
            sx = Math.Cos(strike); sz = Math.Sin(strike);
            switch (Shape)
            {
                case BodyShape.Vein:
                {
                    // Sheet of 1 to 3 blocks, about twice as long as deep. Outline is an ellipse; noise thins and gaps it (x 0.8).
                    T = GameMath.Clamp(0.5 + Math.Pow(v, 0.25) * 0.17 * rand.Range(0.7, 1.3), 0.55, 2.2);
                    double area = v / (2 * T * 0.8);
                    double aspect = rand.Range(1.4, 2.6);
                    B = Math.Sqrt(area / Math.PI / aspect);
                    A = B * aspect;
                    if (A > 70) { B = Math.Min(60, B * A / 70); A = 70; }
                    double dip = rand.Range(62, 88) * GameMath.DEG2RAD * (rand.Next() < 0.5 ? 1 : -1);
                    // Normal: across the strike, tilted by the dip.
                    nx = -sz * Math.Sin(dip); nz = sx * Math.Sin(dip); ny = Math.Cos(dip);
                    Reach = A + B * Math.Abs(Math.Cos(dip)) + Wobble + T + 1;
                    ReachY = B + 2;
                    break;
                }
                case BodyShape.Bed:
                {
                    T = v > 1500 ? rand.Range(0.6, 1.4) : 0.5;
                    double area = v / (2 * T * 0.85);
                    double aspect = rand.Range(1, 1.7);
                    B = Math.Sqrt(area / Math.PI / aspect);
                    A = B * aspect;
                    if (A > 84) { B = Math.Min(84, B * A / 84); A = 84; }
                    ny = Math.Tan(rand.Range(0, 9) * GameMath.DEG2RAD);
                    Reach = A + 2;
                    ReachY = ny * A + 3 + T + 2;
                    break;
                }
                case BodyShape.Lens:
                {
                    // Flattened lump, height about a fifth of its width. Noise on the outline removes a little (x 0.85).
                    double r = Math.Pow(v / (4.19 * 0.2 * 1.2 * 0.85), 1 / 3.0);
                    A = r * 1.4; B = r * 0.86; T = Math.Max(0.8, r * 0.2);
                    ny = Math.Tan(rand.Range(0, 25) * GameMath.DEG2RAD);
                    Reach = A + 2;
                    ReachY = ny * A + T + 2;
                    break;
                }
                case BodyShape.Stockwork:
                {
                    int n = Math.Max(2, (int)Math.Round(3 + Math.Pow(v, 0.25)));
                    // n round veinlets, one block thick, spread over a ball: each covers about 0.67 of the largest circle.
                    A = B = T = Math.Max(1.2, Math.Sqrt(v / (n * Math.PI * 0.67 * 1.15)));
                    planes = new double[n * 4];
                    for (int i = 0; i < n; i++)
                    {
                        // Most veinlets run roughly along the strike, the others at random.
                        double a = strike + Math.PI / 2 + (i % 3 == 0 ? rand.Range(-1.5, 1.5) : rand.Range(-0.35, 0.35));
                        double d = rand.Range(-0.5, 0.5);
                        planes[i * 4] = Math.Cos(a) * Math.Cos(d);
                        planes[i * 4 + 1] = Math.Sin(d);
                        planes[i * 4 + 2] = Math.Sin(a) * Math.Cos(d);
                        planes[i * 4 + 3] = rand.Range(-0.8, 0.8) * A;
                    }
                    Reach = A + 1; ReachY = A + 1;
                    break;
                }
                case BodyShape.Pipe:
                {
                    A = B = rand.Range(6, 11);
                    T = Cy;   // height of the top; the root is at the bottom of the world
                    Reach = A + 4; ReachY = Cy;
                    break;
                }
            }
            Volume = v;
        }

        /// <summary>Range of heights (before stretching) that can hold ore in this column. False if there is none.</summary>
        /// <param name="state">Handed on to <see cref="Edge"/>: what only has to be worked out once per column.</param>
        public bool Column(double x, double z, NormalizedSimplexNoise noise, out double from, out double to, out double state)
        {
            double dx = x - Cx, dz = z - Cz;
            from = to = state = 0;
            switch (Shape)
            {
                case BodyShape.Vein:
                {
                    double a = nx * dx + nz * dz, m = T + Wobble;
                    double lo = (-m - a) / ny, hi = (m - a) / ny;
                    if (lo > hi) (lo, hi) = (hi, lo);
                    from = Cy + Math.Max(lo, -ReachY);
                    to = Cy + Math.Min(hi, ReachY);
                    return from <= to;
                }
                case BodyShape.Pipe:
                    from = 1; to = Cy;
                    return dx * dx + dz * dz < Reach * Reach;
                case BodyShape.Bed:
                {
                    double along = sx * dx + sz * dz, across = -sz * dx + sx * dz;
                    double outline = along * along / (A * A) + across * across / (B * B);
                    if (outline > 1.3) return false;
                    double ox = (Seed & 0xffff) * 7.0, oz = (Seed >> 16 & 0xffff) * 7.0;
                    outline += (noise.Noise(ox + dx / 9, oz + dz / 9) - 0.5) * 0.5;
                    if (outline > 1) return false;
                    double mid = Cy + ny * along + (noise.Noise(oz + dx / 40, ox + dz / 40) - 0.5) * 6;
                    // Thins to a single layer near the edge.
                    double half = Math.Max(0.5, T * GameMath.Clamp(1.8 - outline * 1.5, 0, 1));
                    from = mid - half; to = mid + half;
                    state = Math.Max(0, outline);
                    return true;
                }
                default:
                {
                    if (dx * dx + dz * dz > Reach * Reach) return false;
                    double mid = Cy + (planes == null ? ny * (sx * dx + sz * dz) : 0);
                    from = mid - T - 1; to = mid + T + 1;
                    return true;
                }
            }
        }

        /// <summary>0 in the middle of the deposit, 1 at its edge, more outside.</summary>
        public double Edge(double x, double y, double z, double from, double to, double state, NormalizedSimplexNoise noise)
        {
            double dx = x - Cx, dy = y - Cy, dz = z - Cz;
            double along = sx * dx + sz * dz, across = -sz * dx + sx * dz;
            // Each deposit looks at its own part of the noise.
            double ox = (Seed & 0xffff) * 7.0, oz = (Seed >> 16 & 0xffff) * 7.0;
            switch (Shape)
            {
                case BodyShape.Vein:
                {
                    double outline = along * along / (A * A) + dy * dy / (B * B);
                    if (outline > 1) return 2;
                    double bend = (noise.Noise(ox + along / 22, oz + dy / 22) - 0.5) * 2 * Wobble;
                    double off = Math.Abs(nx * dx + ny * dy + nz * dz - bend);
                    if (off > T) return 2;
                    // Pinch and swell: the vein thins and breaks up toward its outline.
                    double swell = noise.Noise(oz + along / 7, ox + dy / 7);
                    double t = T * GameMath.Clamp(1.55 - outline * 0.9 - (swell < 0.36 ? 1.2 : 0), 0, 1);
                    if (off > Math.Max(t, t > 0 ? 0.5 : 0)) return 2;
                    return Math.Max(outline, off / Math.Max(1, T));
                }
                case BodyShape.Bed:
                    return y >= from && y < to ? state : 2;
                case BodyShape.Lens:
                {
                    double up = dy - ny * along;
                    double r = along * along / (A * A) + across * across / (B * B) + up * up / (T * T);
                    if (r > 1) return 2;
                    r += (noise.Noise(ox + dx / 5, dy / 3, oz + dz / 5) - 0.5) * 0.6;
                    return Math.Max(0, r);
                }
                case BodyShape.Stockwork:
                {
                    double r = (dx * dx + dy * dy + dz * dz) / (A * A);
                    if (r > 1) return 2;
                    for (int i = 0; i < planes.Length; i += 4)
                        if (Math.Abs(planes[i] * dx + planes[i + 1] * dy + planes[i + 2] * dz - planes[i + 3]) < 0.55) return r;
                    return 2;
                }
                default:   // Pipe: narrow at the root, wide at the top
                {
                    double radius = A * (0.35 + 0.65 * GameMath.Clamp(y / Math.Max(1, Cy), 0, 1)) + (noise.Noise(ox + y / 12, oz) - 0.5) * 3;
                    return Math.Sqrt(dx * dx + dz * dz) / radius;
                }
            }
        }
    }
}

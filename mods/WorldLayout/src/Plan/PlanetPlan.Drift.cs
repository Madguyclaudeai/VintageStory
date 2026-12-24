using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OverhaulCore.Planet;

namespace WorldLayout.Plan
{
    /// <summary>Ways a supercontinent can come apart.</summary>
    public enum DriftPattern
    {
        /// <summary>Straight away from the middle; a small piece may cross the gulf.</summary>
        Apart,
        /// <summary>Swinging round the middle on the way out.</summary>
        Spiral,
        /// <summary>A northern and a southern group with a sea between them, which then break up.</summary>
        Split,
        /// <summary>Opening from a hinge on one side.</summary>
        Fan,
        /// <summary>Some of the pieces come back together as a new large continent.</summary>
        Reunion
    }

    // Continents made the way Earth's were. One supercontinent cracks along rifts, and the pieces drift apart, turn, and
    // sometimes run into each other. The preview tool can also draw the stages in between.
    public partial class PlanetPlan
    {
        /// <summary>A piece of the supercontinent. Its shape stays in the supercontinent's coordinates; only its place changes.</summary>
        class Piece
        {
            public LandType Type = LandType.Compact;
            public int Group, Level;
            public float Area;
            /// <summary>Middle of the piece in the supercontinent.</summary>
            public float Cx, Cz;
            /// <summary>Where that middle is now, and how far the piece has turned.</summary>
            public float X, Z, Turn, Cos = 1, Sin;
            public float Vx, Vz;
            public float HeadX, HeadZ;
            /// <summary>Distance to the piece's own edge in planet units, positive inside.</summary>
            public float[] Inside;
            public List<(float x, float z)> Rim = new List<(float x, float z)>();

            public void Place() { Cos = (float)Math.Cos(Turn); Sin = (float)Math.Sin(Turn); }
            public (float x, float z) Out(float qx, float qz) { float x = qx - Cx, z = qz - Cz; return (X + x * Cos - z * Sin, Z + x * Sin + z * Cos); }
            public (float x, float z) Back(float px, float pz) { float x = px - X, z = pz - Z; return (Cx + x * Cos + z * Sin, Cz - x * Sin + z * Cos); }
        }

        /// <summary>What a world picks from by its seed. The fan leaves long strips close together, so it has to be asked for.</summary>
        static readonly DriftPattern[] AnyPattern = { DriftPattern.Apart, DriftPattern.Spiral, DriftPattern.Split, DriftPattern.Reunion };

        /// <summary>How the pieces move on this planet.</summary>
        public DriftPattern Pattern { get; private set; }

        const int DriftRows = 392;
        int driftCols;
        readonly List<Piece> pieces = new List<Piece>();
        float[] outer;                    // planet units to the supercontinent's coast, positive inside
        float[,] apart;                   // water wanted between two pieces when the drift is over
        bool[,] split;                    // pieces that were neighbours once
        float[] oldX, oldZ;               // where in the supercontinent a cell's rock comes from
        byte[] crustOf;
        /// <summary>Planet units to the middle of the sea between two pieces.</summary>
        float[] lane;
        readonly bool drifting;
        readonly int version;
        /// <summary>A spiral's middle continent, which hardly moves; -1 when there is none.</summary>
        int core = -1;
        bool Roomy => version >= RoomSince;
        bool HasCore => Pattern == DriftPattern.Spiral && version >= CoreSince;
        /// <summary>0 is the supercontinent, 1 the finished planet.</summary>
        readonly float stage;

        void DriftLand()
        {
            driftCols = (int)Math.Round(DriftRows * Aspect);
            BuildSupercontinent();
            Crack();
            Drift();
            ShapePieces();
        }

        float Sample(float[] g, float x, float z)
        {
            float cx = Math.Clamp(x * DriftRows - 0.5f, 0, driftCols - 1.001f), cz = Math.Clamp(z * DriftRows - 0.5f, 0, DriftRows - 1.001f);
            int i = (int)cx, j = (int)cz, c = j * driftCols + i;
            float fx = cx - i, fz = cz - j;
            float a = g[c] + (g[c + 1] - g[c]) * fx, b = g[c + driftCols] + (g[c + driftCols + 1] - g[c + driftCols]) * fx;
            // Beyond the grid the distance goes on growing.
            float ox = Math.Max(0, Math.Max(-x, x - Aspect)), oz = Math.Max(0, Math.Max(-z, z - 1));
            return a + (b - a) * fz - (float)Math.Sqrt(ox * ox + oz * oz);
        }

        float[] DriftDistance(bool[] mask)
        {
            var toSea = Distance(mask, false, driftCols, DriftRows);
            var toLand = Distance(mask, true, driftCols, DriftRows);
            var r = new float[mask.Length];
            for (int c = 0; c < r.Length; c++) r[c] = (mask[c] ? toSea[c] - 0.5f : 0.5f - toLand[c]) / DriftRows;
            return r;
        }

        bool[] whole;
        float middleX;
        /// <summary>The spot a spiral turns around, or the hinge of a fan.</summary>
        float pivotX, pivotZ, spin = 1;
        /// <summary>Which way the gulf opens.</summary>
        float gulfX;

        /// <summary>A bent mass of land with a great gulf on one side, like Pangaea around the Tethys sea.</summary>
        void BuildSupercontinent()
        {
            var rnd = new PlanRandom(Seed, 400);
            int n = driftCols * DriftRows;
            float k = Aspect / 2;
            middleX = Aspect / 2 + rnd.Range(-0.16f, 0.16f) * k;
            float bayX = 0, bayZ = 0, bayR = rnd.Range(0.17f, 0.25f), bayTurn = rnd.Range(-0.5f, 0.5f);
            float open = (rnd.Float() < 0.5f ? 0 : (float)Math.PI) + rnd.Range(-0.45f, 0.45f);
            float gulf = rnd.Range(0.55f, 1.0f), rx = rnd.Range(0.36f, 0.45f) * k, rz = rnd.Range(0.22f, 0.27f);
            float fatA = rnd.Range(0.8f, 1.3f), fatB = rnd.Range(0.8f, 1.3f);
            // The gulf reaches from the open side to a little past the middle, in a bent wedge.
            bayX = (float)Math.Cos(open); bayZ = (float)Math.Sin(open);
            middleX += bayX * 0.13f * k;
            gulfX = bayX;
            if (HasCore) { PlanArms(); middleX = pivotX; }
            var value = new float[n];
            Parallel.For(0, DriftRows, j =>
            {
                for (int i = 0; i < driftCols; i++)
                {
                    float x = (i + 0.5f) / DriftRows, z = (j + 0.5f) / DriftRows;
                    float wx = x + 0.13f * warpX.Fbm(x * 2.6, z * 2.6, 7, 0.55f), wz = z + 0.13f * warpZ.Fbm(x * 2.6, z * 2.6, 7, 0.55f);
                    float ux = (wx - middleX) / rx, uz = (wz - 0.5f) / rz;
                    float a = (float)Math.Atan2(uz, ux) - open;
                    while (a > Math.PI) a -= 2 * (float)Math.PI;
                    while (a < -Math.PI) a += 2 * (float)Math.PI;
                    // The nearest spot on the bend; past its ends, the ends themselves.
                    float at = Math.Abs(a) < gulf ? (a < 0 ? -gulf : gulf) : a;
                    float bx = middleX + rx * (float)Math.Cos(at + open), bz = 0.5f + rz * (float)Math.Sin(at + open);
                    float d = (float)Math.Sqrt((wx - bx) * (wx - bx) / (k * k) + (wz - bz) * (wz - bz));
                    float fat = fatA + (fatB - fatA) * (0.5f + 0.5f * (float)Math.Sin(at));
                    fat *= 1 + 0.55f * rangeMask.Fbm(at * 1.3 + 5, 0.5, 2);
                    // Around a middle that stays, land on every side: a broad round mass with bays instead of the gulf.
                    if (HasCore) d = 0.75f * (float)Math.Sqrt((wx - middleX) * (wx - middleX) / (k * k * 2.2f) + (wz - 0.5f) * (wz - 0.5f));
                    float v = 0.19f * fat - d + 0.17f * shapeA.Fbm(x * 3.6, z * 3.6, 8, 0.57f) + 0.13f * rangeB.Fbm(x * 1.9 + 33, z * 1.9, 2);
                    float along = ((wx - middleX) / k * bayX + (wz - 0.5f) * bayZ) + 0.08f, across = (wz - 0.5f) * bayX - (wx - middleX) / k * bayZ;
                    across -= bayTurn * along * along;
                    v -= (HasCore ? 0.12f : 0.55f) * Smooth(1.0f, 0.55f, Math.Abs(across) / (bayR * (0.35f + 1.5f * Math.Max(0, along)) + 1e-3f)) * Smooth(-0.05f, 0.12f, along);
                    if (HasCore)
                    {
                        // Bays between the arms, wider toward the tips.
                        Arm(x, z, out float far, out float side);
                        float bay = 0.055f * Smooth(0.17f, 0.42f, far);
                        if (bay > 0) v -= 0.30f * Smooth(0.17f, 0.30f, far) * (1 - Smooth(bay * 0.35f, bay, side));
                    }
                    float edgeZ = Math.Min(z, 1 - z), edgeX = Math.Min(x, Aspect - x);
                    v -= 0.7f * (1 - Smooth(0.0f, 0.24f, edgeZ + 0.28f * shapeB.Fbm(x * 3.0, z * 3.0, 6, 0.55f))) + 0.6f * (1 - Smooth(0.0f, 0.40f, edgeX + 0.45f * shapeC.Fbm(x * 2.6, z * 2.6, 6, 0.55f)));
                    value[j * driftCols + i] = v;
                }
            });
            // Rather more crust than land: the edges end up under water as shelves.
            double capShare = 0.115 * CapHeight / 0.0626;
            int take = (int)(Math.Max(0.1, LandTarget - capShare * 0.5) * 1.22 * n);
            var sorted = (float[])value.Clone();
            Array.Sort(sorted);
            float cut = sorted[Math.Clamp(n - take, 0, n - 1)];
            whole = new bool[n];
            for (int c = 0; c < n; c++) whole[c] = value[c] > cut;
            // No lakes in it, and no far specks.
            Tidy(whole, n / 60, n / 900);
            outer = DriftDistance(whole);
        }

        void Tidy(bool[] mask, int lake, int speck)
        {
            var comp = Parts(mask, driftCols, out var sizes);
            for (int c = 0; c < mask.Length; c++)
                if (sizes[comp[c]] < (mask[c] ? speck : lake)) mask[c] = !mask[c];
        }

        static int[] Parts(bool[] mask, int cols, out List<int> sizes)
        {
            var labels = new int[mask.Length];
            for (int c = 0; c < labels.Length; c++) labels[c] = mask[c] ? 1 : 0;
            return Parts(labels, cols, out sizes);
        }

        /// <summary>Numbers each connected patch of cells with the same label.</summary>
        static int[] Parts(int[] label, int cols, out List<int> sizes)
        {
            var comp = new int[label.Length];
            Array.Fill(comp, -1);
            sizes = new List<int>();
            var stack = new Stack<int>();
            for (int s = 0; s < comp.Length; s++)
            {
                if (comp[s] >= 0) continue;
                int id = sizes.Count, size = 0;
                comp[s] = id; stack.Push(s);
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), i = c % cols;
                    size++;
                    if (i > 0) Visit(c - 1, c);
                    if (i < cols - 1) Visit(c + 1, c);
                    if (c >= cols) Visit(c - cols, c);
                    if (c + cols < comp.Length) Visit(c + cols, c);
                }
                sizes.Add(size);
                void Visit(int m, int from) { if (comp[m] < 0 && label[m] == label[from]) { comp[m] = id; stack.Push(m); } }
            }
            return comp;
        }

        int[] label;
        bool[] firstRift;                 // the far side of the first rift

        /// <summary>
        /// Rifts split the largest piece again and again. Each one is a long bent line with steps and corners in it, so both
        /// new coasts carry the same outline.
        /// </summary>
        void Crack()
        {
            var rnd = new PlanRandom(Seed, 410);
            int n = whole.Length;
            label = new int[n];
            for (int c = 0; c < n; c++) label[c] = whole[c] ? 0 : -1;
            int total = 0;
            foreach (bool w in whole) if (w) total++;
            int count = 1;
            var level = new List<int> { 0 };
            // First the great rifts, then the splinters that break off along them.
            int great = 3 + rnd.Int(3), small = 2 + rnd.Int(2);
            if (Pattern == DriftPattern.Reunion) great = Math.Max(great, 4) + 1;
            if (HasCore) { Arms(rnd, ref count, level, total); great = 0; small = 0; }
            else if (Pattern is DriftPattern.Spiral or DriftPattern.Fan) { Sectors(rnd, ref count, level, total); great = 1; }
            for (int cutNo = 0; cutNo < great + small; cutNo++)
            {
                bool splinter = cutNo >= great;
                var size = new int[count];
                for (int c = 0; c < n; c++) if (label[c] >= 0) size[label[c]]++;
                int pick = 0; float best = -1;
                for (int k = 0; k < count; k++)
                {
                    float w = size[k] * (cutNo < 2 ? 1 : rnd.Range(0.45f, 1f));
                    if (k != core && w > best) { best = w; pick = k; }
                }
                // Its middle and long axis.
                double sx = 0, sz = 0, xx = 0, zz = 0, xz = 0;
                for (int c = 0; c < n; c++) if (label[c] == pick) { sx += c % driftCols; sz += c / driftCols; }
                sx /= size[pick]; sz /= size[pick];
                for (int c = 0; c < n; c++) if (label[c] == pick) { double a = c % driftCols - sx, b = c / driftCols - sz; xx += a * a; zz += b * b; xz += a * b; }
                float axis = 0.5f * (float)Math.Atan2(2 * xz, xx - zz) + rnd.Range(-0.8f, 0.8f);
                // The first rift of a split runs east to west.
                if (Pattern == DriftPattern.Split && cutNo == 0) axis = (float)Math.PI / 2 + rnd.Range(-0.2f, 0.2f);
                float nx = (float)Math.Cos(axis), nz = (float)Math.Sin(axis), mx = (float)sx / DriftRows, mz = (float)sz / DriftRows;
                if (rnd.Float() < 0.5f) { nx = -nx; nz = -nz; }
                float bend = rnd.Range(-1.1f, 1.1f), wave = rnd.Range(0, 100f), length = (float)Math.Sqrt(size[pick]) / DriftRows, swing = 0.34f * length;
                var side = new float[n];
                var list = new List<float>();
                for (int c = 0; c < n; c++)
                {
                    if (label[c] != pick) continue;
                    float x = (c % driftCols + 0.5f) / DriftRows, z = (c / driftCols + 0.5f) / DriftRows;
                    float ex = x - mx + 0.035f * plateNoise.Fbm(x * 6, z * 6, 5, 0.55f), ez = z - mz + 0.035f * plateNoise.Fbm(x * 6 + 40, z * 6 + 40, 5, 0.55f);
                    float across = ex * nx + ez * nz, along = ez * nx - ex * nz;
                    float line = bend * along * along / Math.Max(0.1f, length) + swing * rangeMask.Fbm(along * 1.5 / length + wave, wave * 3.7 + cutNo, 5, 0.52f);
                    side[c] = across - line;
                    list.Add(side[c]);
                }
                list.Sort();
                float share = Pattern == DriftPattern.Split && cutNo == 0 ? rnd.Range(0.42f, 0.5f) : splinter ? Math.Clamp(0.028f * rnd.Range(0.6f, 1.8f) * total / size[pick], 0.05f, 0.4f) : rnd.Range(0.2f, 0.5f);
                float at = list[(int)(list.Count * (1 - share))];
                for (int c = 0; c < n; c++) if (label[c] == pick && side[c] > at) label[c] = count;
                if (cutNo == 0) { firstRift = new bool[n]; for (int c = 0; c < n; c++) firstRift[c] = label[c] == count; }
                level.Add(splinter ? 3 : cutNo);
                count++;
                Settle(ref count, level, total);
            }

            for (int k = 0; k < count; k++)
            {
                var mask = new bool[n];
                double sx = 0, sz = 0; int cells = 0;
                for (int c = 0; c < n; c++) if (label[c] == k) { mask[c] = true; sx += c % driftCols + 0.5; sz += c / driftCols + 0.5; cells++; }
                var p = new Piece { Group = k, Level = level[k], Area = cells / (float)(DriftRows * DriftRows), Cx = (float)(sx / cells / DriftRows), Cz = (float)(sz / cells / DriftRows) };
                p.X = p.Cx; p.Z = p.Cz;
                p.Inside = DriftDistance(mask);
                int seen = 0;
                for (int c = driftCols; c < n - driftCols; c++)
                    if (mask[c] && (!mask[c - 1] || !mask[c + 1] || !mask[c - driftCols] || !mask[c + driftCols]) && seen++ % 5 == 0)
                        p.Rim.Add(((c % driftCols + 0.5f) / DriftRows, (c / driftCols + 0.5f) / DriftRows));
                pieces.Add(p);
            }
            split = new bool[count, count];
            for (int c = 0; c < n - driftCols; c++)
            {
                int a = label[c];
                if (a < 0) continue;
                foreach (int m in new[] { c + 1, c + driftCols })
                    if (label[m] >= 0 && label[m] != a) split[a, label[m]] = split[label[m], a] = true;
            }
        }

        /// <summary>
        /// A spiral around a continent that stays: a solid piece from the thick of the supercontinent, and arms that curl away
        /// from its edge. Most arms are cut again on the way out, so the pieces get smaller toward the tips.
        /// </summary>
        const float ArmWide = 1.35f, ArmWind = 2.2f;
        float[] armEnds;

        /// <summary>Decides on the arms before the supercontinent is shaped, so that its bays can run in between them.</summary>
        void PlanArms()
        {
            var rnd = new PlanRandom(Seed, 405);
            pivotX = Aspect / 2 + rnd.Range(-0.05f, 0.05f) * Aspect / 2;
            pivotZ = 0.5f + rnd.Range(-0.03f, 0.03f);
            spin = rnd.Float() < 0.5f ? 1 : -1;
            int arms = 3 + rnd.Int(3);
            armEnds = new float[arms];
            float sum = 0, at = rnd.Range(0, 2 * (float)Math.PI);
            for (int k = 0; k < arms; k++) sum += armEnds[k] = rnd.Range(0.75f, 1.25f);
            for (int k = 0; k < arms; k++) { at += armEnds[k] / sum * 2 * (float)Math.PI; armEnds[k] = at; }
        }

        /// <summary>
        /// Which arm a spot of the supercontinent belongs to, how far out it is, and how far it lies from the edge of its arm.
        /// </summary>
        int Arm(float x, float z, out float far, out float edgeOfArm)
        {
            float ex = (x - pivotX + 0.05f * plateNoise.Fbm(x * 4, z * 4, 6, 0.55f)) / ArmWide, ez = z - pivotZ + 0.05f * plateNoise.Fbm(x * 4 + 40, z * 4 + 40, 6, 0.55f);
            far = Math.Max(0.03f, (float)Math.Sqrt(ex * ex + ez * ez));
            float a = (float)Math.Atan2(ez, ex) + spin * ArmWind * (float)Math.Log(far / 0.3f);
            int arm = 0;
            float best = 1e9f, near = 1e9f;
            const float full = 2 * (float)Math.PI;
            for (int k = 0; k < armEnds.Length; k++)
            {
                float ahead = armEnds[k] - a;
                ahead -= full * (float)Math.Floor(ahead / full);
                if (ahead < best) { best = ahead; arm = k; }
                near = Math.Min(near, Math.Min(ahead, full - ahead));
            }
            edgeOfArm = near * far / (float)Math.Sqrt(1 + ArmWind * ArmWind);
            return arm;
        }

        void Arms(PlanRandom rnd, ref int count, List<int> level, int total)
        {
            int n = label.Length, arms = armEnds.Length;
            float turn = rnd.Range(0, (float)Math.PI), cos = (float)Math.Cos(turn), sin = (float)Math.Sin(turn), stretch = rnd.Range(1f, 1.25f);
            var far = new float[n];
            var body = new float[n];
            var arm = new int[n];
            var sorted = new List<float>();
            for (int c = 0; c < n; c++)
            {
                if (label[c] < 0) continue;
                float x = (c % driftCols + 0.5f) / DriftRows, z = (c / driftCols + 0.5f) / DriftRows, ex = x - pivotX, ez = z - pivotZ;
                arm[c] = Arm(x, z, out far[c], out _);
                float u = (ex * cos + ez * sin) / stretch, v = (ez * cos - ex * sin) * stretch;
                body[c] = (float)Math.Sqrt(u * u + v * v) * (1 + 0.45f * shapeC.Fbm(x * 3.5 + 7, z * 3.5, 4));
                sorted.Add(body[c]);
            }
            sorted.Sort();
            float edgeOfCore = sorted[(int)(sorted.Count * rnd.Range(0.13f, 0.22f))];
            var reach = new List<float>[arms];
            for (int k = 0; k < arms; k++) reach[k] = new List<float>();
            for (int c = 0; c < n; c++)
            {
                if (label[c] < 0) continue;
                if (body[c] <= edgeOfCore) { label[c] = 0; continue; }
                label[c] = arm[c] + 1;
                reach[arm[c]].Add(far[c]);
            }
            core = 0;
            count = arms + 1;
            for (int k = 0; k < arms; k++) level.Add(1);
            for (int k = 0; k < arms; k++)
            {
                if (reach[k].Count < total * 0.10f) continue;
                reach[k].Sort();
                float tip = reach[k][(int)(reach[k].Count * rnd.Range(0.68f, 0.82f))];
                for (int c = 0; c < n; c++) if (label[c] == k + 1 && far[c] > tip) label[c] = count;
                level.Add(2);
                count++;
            }
            Settle(ref count, level, total);
        }

        /// <summary>Rifts that all leave from one spot: bent like the arms of a whirl for a spiral, straighter for a fan.</summary>
        void Sectors(PlanRandom rnd, ref int count, List<int> level, int total)
        {
            bool spiral = Pattern == DriftPattern.Spiral;
            double sx = 0, sz = 0;
            for (int c = 0; c < label.Length; c++) if (label[c] >= 0) { sx += c % driftCols + 0.5; sz += c / driftCols + 0.5; }
            pivotX = (float)(sx / total / DriftRows); pivotZ = (float)(sz / total / DriftRows);
            spin = rnd.Float() < 0.5f ? 1 : -1;
            float away = 1;
            if (!spiral)
            {
                // The hinge lies at the closed side of the gulf, so the fan opens toward it.
                away = gulfX >= 0 ? 1 : -1;
                float end = pivotX;
                for (int c = 0; c < label.Length; c++) if (label[c] >= 0) { float x = (c % driftCols + 0.5f) / DriftRows; if ((x - end) * away < 0) end = x; }
                pivotX = end - away * 0.05f; pivotZ += rnd.Range(-0.08f, 0.08f);
            }
            int arms = spiral ? 4 + rnd.Int(3) : 4 + rnd.Int(2);
            var angle = new float[label.Length];
            var sorted = new List<float>();
            for (int c = 0; c < label.Length; c++)
            {
                if (label[c] < 0) continue;
                float x = (c % driftCols + 0.5f) / DriftRows, z = (c / driftCols + 0.5f) / DriftRows;
                float ex = (x - pivotX) * away + 0.07f * plateNoise.Fbm(x * 4, z * 4, 6, 0.55f), ez = z - pivotZ + 0.07f * plateNoise.Fbm(x * 4 + 40, z * 4 + 40, 6, 0.55f);
                float a = (float)Math.Atan2(ez, ex), d = (float)Math.Sqrt(ex * ex + ez * ez);
                if (spiral) { a += spin * 1.3f * (float)Math.Log(Math.Max(d, 0.05f) / 0.3f); a -= 2 * (float)Math.PI * (float)Math.Floor(a / (2 * Math.PI)); }
                angle[c] = a;
                sorted.Add(a);
            }
            sorted.Sort();
            // Shares of very different size.
            var share = new float[arms];
            float sum = 0;
            for (int k = 0; k < arms; k++) sum += share[k] = rnd.Range(0.45f, 1.6f);
            var bounds = new float[arms];
            float at = 0;
            for (int k = 0; k < arms; k++) { at += share[k] / sum; bounds[k] = sorted[Math.Min(sorted.Count - 1, (int)(at * sorted.Count))]; }
            for (int c = 0; c < label.Length; c++)
            {
                if (label[c] < 0) continue;
                int k = 0;
                while (k < arms - 1 && angle[c] > bounds[k]) k++;
                label[c] = k;
            }
            for (int k = 1; k < arms; k++) level.Add(1);
            count = arms;
            Settle(ref count, level, total);
        }

        /// <summary>A rift can cut a piece into more than two: large parts drift on their own, scraps join their neighbour.</summary>
        void Settle(ref int count, List<int> level, int total)
        {
            var comp = Parts(label, driftCols, out var sizes);
            var main = new int[count];
            Array.Fill(main, -1);
            for (int c = 0; c < label.Length; c++)
                if (label[c] >= 0 && (main[label[c]] < 0 || sizes[comp[c]] > sizes[main[label[c]]])) main[label[c]] = comp[c];
            var become = new Dictionary<int, int>();
            for (int c = 0; c < label.Length; c++)
            {
                int l = label[c], p = comp[c];
                if (l < 0 || p == main[l]) continue;
                if (become.TryGetValue(p, out int to) && to >= 0) continue;
                if (sizes[p] > total * 0.03) { become[p] = count++; level.Add(level[l]); continue; }
                if (!become.ContainsKey(p)) become[p] = -1;
                foreach (int m in new[] { c - 1, c + 1, c - driftCols, c + driftCols })
                    if (m >= 0 && m < label.Length && label[m] >= 0 && label[m] != l) become[p] = label[m];
            }
            for (int c = 0; c < label.Length; c++) if (label[c] >= 0 && become.TryGetValue(comp[c], out int to) && to >= 0) label[c] = to;
        }

        /// <summary>
        /// Moves the pieces step by step. Water opens between former neighbours and pushes them apart and round; each also
        /// has a heading of its own. One small piece crosses the gulf and runs into the land on the far side.
        /// </summary>
        void Drift()
        {
            var rnd = new PlanRandom(Seed, 420);
            int count = pieces.Count;
            apart = new float[count, count];
            for (int a = 0; a < count; a++)
                for (int b = a + 1; b < count; b++)
                {
                    int lv = Math.Max(pieces[a].Level, pieces[b].Level);
                    float w = core >= 0 ? (a == core || b == core ? rnd.Range(0.065f, 0.09f) : rnd.Range(0.055f, 0.085f)) : Pattern == DriftPattern.Spiral ? rnd.Range(0.05f, 0.11f) : !split[a, b] ? rnd.Range(0.05f, 0.09f)
                        : lv <= 1 ? rnd.Range(0.17f, 0.27f) : lv == 2 ? rnd.Range(0.09f, 0.18f) : rnd.Range(0.035f, 0.10f);
                    apart[a, b] = apart[b, a] = w;
                }
            float gx = 0, gz = 0, all = 0;
            foreach (var p in pieces) { gx += p.Cx * p.Area; gz += p.Cz * p.Area; all += p.Area; }
            gx /= all; gz /= all;
            foreach (var p in pieces)
            {
                float ex = p.Cx - gx, ez = p.Cz - gz, d = (float)Math.Sqrt(ex * ex + ez * ez) + 0.05f, turn = rnd.Range(-0.5f, 0.5f), speed = rnd.Range(0.5f, 1.3f);
                p.HeadX = (ex / d * 1.25f - ez / d * turn) * speed; p.HeadZ = (ez / d * 0.7f + ex / d * turn) * speed;
            }
            // Which pieces come back together at the end, and where.
            var back = new bool[count];
            float meetX = 0, meetZ = 0;
            switch (Pattern)
            {
                case DriftPattern.Split:
                    // Two groups with a sea all along the middle, each breaking up to the sides.
                    var north = new bool[count];
                    for (int c = 0; c < label.Length; c++) if (label[c] >= 0 && firstRift[c]) north[label[c]] = true;
                    float upper = 0, lower = 0, upperArea = 1e-6f, lowerArea = 1e-6f;
                    for (int a = 0; a < count; a++)
                        if (north[a]) { upper += pieces[a].Cz * pieces[a].Area; upperArea += pieces[a].Area; } else { lower += pieces[a].Cz * pieces[a].Area; lowerArea += pieces[a].Area; }
                    float up = upper / upperArea < lower / lowerArea ? -1 : 1, slip = rnd.Range(0.4f, 0.9f) * (rnd.Float() < 0.5f ? 1 : -1);
                    for (int a = 0; a < count; a++)
                    {
                        float dir = north[a] ? up : -up;
                        // The groups also slide past each other.
                        pieces[a].HeadZ = dir * 1.1f; pieces[a].HeadX = (pieces[a].Cx - gx) * 2.4f + dir * slip;
                        for (int b = 0; b < a; b++) apart[a, b] = apart[b, a] = north[a] != north[b] ? rnd.Range(0.16f, 0.22f) : rnd.Range(0.045f, 0.09f);
                    }
                    break;
                case DriftPattern.Reunion:
                    // The pieces on one side turn round and make a new large continent.
                    float side = rnd.Float() < 0.5f ? 1 : -1, gathered = 0;
                    var order = new List<int>();
                    for (int a = 0; a < count; a++) order.Add(a);
                    order.Sort((a, b) => (side * pieces[b].Cx).CompareTo(side * pieces[a].Cx));
                    foreach (int a in order)
                    {
                        if (gathered > 0.3f * all || pieces[a].Area > 0.3f * all) continue;
                        back[a] = true; gathered += pieces[a].Area;
                        meetZ += pieces[a].Cz * pieces[a].Area;
                    }
                    meetZ = 0.5f + ((meetZ / Math.Max(1e-6f, gathered)) - 0.5f) * 0.5f;
                    meetX = Aspect / 2 + side * 0.27f * Aspect;
                    break;
            }

            // The traveller: small, and with the least open sea in front of it.
            int india = -1, asia = -1; float nearest = 0.45f;
            for (int a = 0; a < count && Pattern == DriftPattern.Apart; a++)
            {
                if (pieces[a].Area > 0.11f * all || pieces[a].Area < 0.015f * all) continue;
                for (int b = 0; b < count; b++)
                {
                    if (a == b || split[a, b] || pieces[b].Area < 0.12f * all) continue;
                    float g = 1e9f;
                    foreach (var (x, z) in pieces[a].Rim) g = Math.Min(g, -Sample(pieces[b].Inside, x, z));
                    if (g < nearest) { nearest = g; india = a; asia = b; }
                }
            }
            if (india >= 0) { apart[india, asia] = apart[asia, india] = -0.012f; }

            // One side of the planet keeps a great ocean, as wide as the drift allows.
            float westSea = SeamWidth * 1.3f, eastSea = westSea, pacific = rnd.Range(0f, 0.08f) * Aspect / 2;
            if (rnd.Float() < 0.5f) westSea += pacific; else eastSea += pacific;

            bool turned = false;
            // A spiral's middle ends up a little off the middle of the planet.
            var place = new PlanRandom(Seed, 421);
            float restX = Aspect / 2 + place.Range(-0.12f, 0.12f) * Aspect / 2, restZ = 0.5f + place.Range(-0.05f, 0.05f);
            if (Roomy)
                for (int a = 0; a < count; a++)
                    for (int b = 0; b < a; b++)
                        if (apart[a, b] >= 0) apart[a, b] = apart[b, a] = Math.Max(apart[a, b], 0.08f + 0.02f * place.Float());

            const int steps = 260;
            // At the end the pieces get time to spread into the room that is left.
            int until = (int)Math.Round(steps * stage), settle = Roomy && stage >= 1 ? 90 : 0;
            var start = new (float x, float z)[count];
            for (int s = 0; s < until + settle; s++)
            {
                float t = Math.Min(1, (s + 1f) / steps), open = Math.Min(1, t * 1.25f), pace = 0.0024f * (1 - 0.8f * t);
                if (s == Math.Max(0, until - 60)) for (int k = 0; k < count; k++) start[k] = (pieces[k].X, pieces[k].Z);
                bool returning = Pattern == DriftPattern.Reunion && t > 0.5f;
                if (returning && !turned)
                {
                    turned = true;
                    for (int a = 0; a < count; a++) for (int b = 0; b < count; b++) if (a != b && back[a] && back[b]) apart[a, b] = -0.010f;
                }
                var push = new (float x, float z, float turn)[count];
                Parallel.For(0, count, a =>
                {
                    var p = pieces[a];
                    float fx = 0, fz = 0, torque = 0;
                    int rim = p.Rim.Count;
                    foreach (var (qx, qz) in p.Rim)
                    {
                        var (x, z) = p.Out(qx, qz);
                        float px = 0, pz = 0;
                        for (int b = 0; b < count; b++)
                        {
                            if (a == b) continue;
                            var o = pieces[b];
                            var (ux, uz) = o.Back(x, z);
                            float gap = -Sample(o.Inside, ux, uz), want = apart[a, b] * (apart[a, b] < 0 ? 1 : open);
                            // A fan stays nearly closed at its hinge.
                            if (Pattern == DriftPattern.Fan) want *= Math.Clamp((float)Math.Sqrt((x - pivotX) * (x - pivotX) + (z - pivotZ) * (z - pivotZ)) / 0.55f, 0.35f, 1.5f);
                            if (gap >= want) continue;
                            const float h = 0.006f;
                            float sx = Sample(o.Inside, ux + h, uz) - Sample(o.Inside, ux - h, uz), sz = Sample(o.Inside, ux, uz + h) - Sample(o.Inside, ux, uz - h);
                            float len = (float)Math.Sqrt(sx * sx + sz * sz) + 1e-6f, f = b == core ? Math.Min(0.08f, want - gap) * 1.6f : Math.Min(0.08f, want - gap) * o.Area / (o.Area + p.Area) * 2;
                            sx = -sx / len; sz = -sz / len;
                            px += (sx * o.Cos - sz * o.Sin) * f; pz += (sx * o.Sin + sz * o.Cos) * f;
                        }
                        // Keep off the ice and the sides of the map.
                        float top = Math.Max(0.02f, CapReach(x, true)) + PolarSea * 1.1f, bottom = 1 - Math.Max(0.02f, CapReach(x, false)) - PolarSea * 1.1f;
                        if (z < top) pz += (top - z) * 4; else if (z > bottom) pz -= (z - bottom) * 4;
                        float left = westSea, right = Aspect - eastSea;
                        if (x < left) px += (left - x) * 4; else if (x > right) px -= (x - right) * 4;
                        fx += px; fz += pz;
                        torque += (x - p.X) * pz - (z - p.Z) * px;
                    }
                    float r2 = p.Area / (float)Math.PI;
                    push[a] = (fx / rim * 1.6f, fz / rim * 1.6f, torque / rim / r2 * (core >= 0 ? 0.35f : 0.8f));
                });
                for (int a = 0; a < count; a++)
                {
                    var p = pieces[a];
                    float hx = p.HeadX * pace, hz = p.HeadZ * pace, whirl = 0;
                    if (a == core)
                    {
                        // The middle stays; the rest makes way for it.
                        whirl = spin * 0.0007f;
                        p.X += Math.Clamp(restX - p.X, -0.0025f, 0.0025f); p.Z += Math.Clamp(restZ - p.Z, -0.0025f, 0.0025f);
                        p.Turn += whirl; p.Place();
                        continue;
                    }
                    if (Pattern == DriftPattern.Spiral) Swirl(p, t, ref hx, ref hz, ref whirl);
                    else if (Pattern == DriftPattern.Fan) Unfold(p, ref hx, ref hz, ref whirl);
                    else if (returning && back[a])
                    {
                        float ex = meetX - p.X, ez = meetZ - p.Z, d = (float)Math.Sqrt(ex * ex + ez * ez) + 1e-4f, v = Math.Min(d * 0.05f, 0.005f);
                        hx = ex / d * v; hz = ez / d * v;
                    }
                    if (a == india && t > 0.12f)
                    {
                        // Toward the closest stretch of the other coast, until it is well and truly stuck.
                        float g = 1e9f, tx = 0, tz = 0;
                        foreach (var (qx, qz) in p.Rim)
                        {
                            var (x, z) = p.Out(qx, qz);
                            var (ux, uz) = pieces[asia].Back(x, z);
                            float v = -Sample(pieces[asia].Inside, ux, uz);
                            if (v >= g) continue;
                            g = v;
                            const float h = 0.01f;
                            float sx = Sample(pieces[asia].Inside, ux + h, uz) - Sample(pieces[asia].Inside, ux - h, uz), sz = Sample(pieces[asia].Inside, ux, uz + h) - Sample(pieces[asia].Inside, ux, uz - h);
                            float len = (float)Math.Sqrt(sx * sx + sz * sz) + 1e-6f;
                            tx = (sx * pieces[asia].Cos - sz * pieces[asia].Sin) / len; tz = (sx * pieces[asia].Sin + sz * pieces[asia].Cos) / len;
                        }
                        hx = tx * 0.004f; hz = tz * 0.004f;
                    }
                    // Toward the end the pieces come to rest, and only sort out where they still press on each other.
                    float rest = Pattern is DriftPattern.Spiral or DriftPattern.Fan ? 1 - Smooth(0.6f, 0.85f, t) : 1;
                    if (s >= until && a != india && !(returning && back[a])) rest = 0;
                    hx *= rest; hz *= rest; whirl *= rest;
                    p.X += Math.Clamp(push[a].x + hx, -0.008f, 0.008f);
                    p.Z += Math.Clamp(push[a].z + hz, -0.008f, 0.008f);
                    p.Turn = Math.Clamp(p.Turn + Math.Clamp(push[a].turn, -0.01f, 0.01f) + whirl, -1.9f, 1.9f);
                    p.Place();
                }
            }
            // Direction of travel over the last stretch and the whole way.
            for (int k = 0; k < count; k++)
            {
                var p = pieces[k];
                float vx = p.X - p.Cx, vz = p.Z - p.Cz, len = (float)Math.Sqrt(vx * vx + vz * vz) + 0.06f;
                p.Vx = vx / len; p.Vz = vz / len;
            }
            // Pieces that ended up against each other are one continent now.
            for (int a = 0; a < count; a++)
                for (int b = 0; b < a; b++)
                {
                    if (stage < 0.05f) { pieces[a].Group = 0; continue; }
                    if (apart[a, b] >= 0) continue;
                    float g = 1e9f;
                    foreach (var (qx, qz) in pieces[a].Rim) { var (x, z) = pieces[a].Out(qx, qz); var (ux, uz) = pieces[b].Back(x, z); g = Math.Min(g, -Sample(pieces[b].Inside, ux, uz)); }
                    if (g > 0.012f) continue;
                    int from = Math.Max(pieces[a].Group, pieces[b].Group), to = Math.Min(pieces[a].Group, pieces[b].Group);
                    foreach (var p in pieces) if (p.Group == from) p.Group = to;
                }
            Character(rnd, all);
        }

        /// <summary>
        /// How clearly the land swirls round the middle continent: about 0 for rings, spokes or scattered land, higher the
        /// more of the coast runs along a spiral that turns the right way.
        /// </summary>
        public float Swirl()
        {
            if (core < 0) return 0;
            var mask = new float[land.Length];
            for (int c = 0; c < mask.Length; c++) mask[c] = land[c] && owner[c] < NorthCapId ? 1 : 0;
            Blur(mask, Rows / 60);
            Blur(mask, Rows / 60);
            double with = 0, all = 0;
            float norm = (float)Math.Sqrt(1 + ArmWind * ArmWind);
            for (int j = 1; j < Rows - 1; j++)
                for (int i = 1; i < Cols - 1; i++)
                {
                    int c = j * Cols + i;
                    if (crustOf[c] == core) continue;
                    float ex = ((i + 0.5f) / Rows - pieces[core].X) / ArmWide, ez = (j + 0.5f) / Rows - pieces[core].Z, d = (float)Math.Sqrt(ex * ex + ez * ez) + 1e-4f;
                    float gx = (mask[c + 1] - mask[c - 1]) * ArmWide, gz = mask[c + Cols] - mask[c - Cols];
                    float outward = (gx * ex + gz * ez) / d, round = (gz * ex - gx * ez) / d;
                    // Across an arm, and across its mirror image.
                    float a = (outward * ArmWind * spin + round) / norm, b = (outward * ArmWind * spin - round) / norm;
                    with += a * a - b * b; all += gx * gx + gz * gz;
                }
            return (float)(with / Math.Max(1e-9, all));
        }

        /// <summary>Round the middle and slowly outward, along an ellipse as wide as the planet allows.</summary>
        void Swirl(Piece p, float t, ref float hx, ref float hz, ref float whirl)
        {
            float wide = Math.Max(1, Aspect * 0.8f), ex = p.X - (core >= 0 ? pieces[core].X : Aspect / 2), ez = p.Z - (core >= 0 ? pieces[core].Z : 0.5f), d = (float)Math.Sqrt(ex * ex / (wide * wide) + ez * ez) + 0.02f;
            // Inner pieces swing round faster, as in any whirl.
            float rate = spin * (core >= 0 ? 0.0024f : 0.0040f) * (1.2f - 0.9f * t) * Math.Clamp(0.30f / d, 0.6f, 1.6f);
            hx = -ez * wide * rate + ex / d * (core >= 0 ? 0.0011f : 0.0006f); hz = ex / wide * rate + ez / d * 0.0004f;
            whirl = rate * 0.75f;
        }

        /// <summary>Round the hinge, the more so the further a piece lies from the middle of the fan.</summary>
        void Unfold(Piece p, ref float hx, ref float hz, ref float whirl)
        {
            float away = gulfX >= 0 ? 1 : -1, ex = (p.X - pivotX) * away, ez = p.Z - pivotZ, a = (float)Math.Atan2(ez, Math.Max(0.02f, ex));
            float rate = 0.0036f * Math.Clamp(a * 1.4f, -1, 1);
            hx = (-ez * rate + ex * 0.0016f) * away; hz = ex * rate;
            whirl = rate * away * 0.8f;
        }

        /// <summary>Most pieces stay whole; a few have been stretched thin and stand half under water.</summary>
        void Character(PlanRandom rnd, float all)
        {
            var order = new List<Piece>(pieces);
            order.Sort((a, b) => b.Area.CompareTo(a.Area));
            var alone = order.FindAll(p => pieces.FindAll(q => q.Group == p.Group).Count == 1 || stage < 0.05f);
            foreach (var p in order) p.Type = p.Area < 0.045f * all ? LandType.Subcontinent : LandType.Compact;
            var mid = alone.FindAll(p => p.Area > 0.045f * all && p.Area < 0.24f * all);
            // Half-drowned land would break up an arm, so a spiral has it at the tips.
            if (core >= 0) mid = alone.FindAll(p => p.Level >= 2 && p.Area > 0.02f * all);
            // Where too few are of middling size, the largest splinters or the smallest giants have to do.
            for (int k = 0; mid.Count < 2 && k < alone.Count; k++) if (alone[k].Area <= 0.045f * all && !mid.Contains(alone[k])) mid.Add(alone[k]);
            for (int k = alone.Count - 1; mid.Count < 2 && k > 1; k--) if (!mid.Contains(alone[k])) mid.Insert(0, alone[k]);
            if (mid.Count > 0) mid[mid.Count - 1].Type = LandType.Archipelago;
            if (mid.Count > 1) mid[mid.Count - 2].Type = LandType.Island;
            var big = alone.FindAll(p => p.Type == LandType.Compact);
            if (big.Count == 0) big = alone.FindAll(p => p.Type == LandType.Subcontinent);
            if (big.Count > 0) big[rnd.Int(big.Count)].Type = LandType.Broken;
        }

        /// <summary>
        /// Keeps a wide sea open between two landmasses by drowning the ground on both sides of the border. Slim pieces
        /// give up less, so none of them disappears.
        /// </summary>
        void WidenSeas(byte[] second, float[] value, float least)
        {
            var half = new float[pieces.Count];
            for (int c = 0; c < value.Length; c++) if (value[c] > float.MinValue) half[crustOf[c]] = Math.Max(half[crustOf[c]], edge[c]);
            Parallel.For(0, Rows, j =>
            {
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    if (pieces[crustOf[c]].Group == pieces[second[c]].Group) continue;
                    float sea = (0.062f + 0.024f * shelfNoise.Fbm((i + 0.5f) / Rows * 4, (j + 0.5f) / Rows * 4, 3)) * Smooth(0.3f, 1, stage);
                    if (edge[c] < Math.Max(least / 2, Math.Min(sea / 2, half[crustOf[c]] * 0.45f))) value[c] = float.MinValue;
                }
            });
        }

        void ShapePieces()
        {
            int n = Rows * Cols, count = pieces.Count;
            var ids = new Dictionary<int, int>();
            var lead = new Dictionary<int, Piece>();
            foreach (var p in pieces) if (!lead.TryGetValue(p.Group, out var q) || p.Area > q.Area) lead[p.Group] = p;
            foreach (var p in pieces)
            {
                if (ids.ContainsKey(p.Group)) continue;
                var l = lead[p.Group];
                ids[p.Group] = territories.Count + 1;
                territories.Add(new Territory { Id = territories.Count + 1, Type = l.Type, X = l.X, Z = l.Z, R = (float)Math.Sqrt(l.Area / Math.PI) });
            }
            foreach (var p in pieces) plates.Add(new PlateSeed { X = p.X, Z = p.Z, Vx = p.Vx + 1e-3f, Vz = p.Vz });

            var value = new float[n];
            oldX = new float[n]; oldZ = new float[n]; crustOf = new byte[n];
            edge = new float[n]; squeeze = new float[n];
            var second = new byte[n];
            const float none = float.MinValue;
            float stretch = Smooth(0, 0.8f, stage), torn = 0.06f * (1 - Smooth(0, 0.2f, stage)), wide = (WideGap / Cell + 3) / Rows;
            Parallel.For(0, Rows, j =>
            {
                float z = (j + 0.5f) / Rows;
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    float x = (i + 0.5f) / Rows;
                    float capN = CapReach(x, true) - z, capS = CapReach(x, false) - (1 - z);
                    float d1 = -1e9f, d2 = -1e9f, sx = 0, sz = 0;
                    int best = 0, next = 0;
                    for (int k = 0; k < count; k++)
                    {
                        var (ux, uz) = pieces[k].Back(x, z);
                        float d = Sample(pieces[k].Inside, ux, uz);
                        if (d > d1) { d2 = d1; next = best; d1 = d; best = k; sx = ux; sz = uz; }
                        else if (d > d2) { d2 = d; next = k; }
                    }
                    crustOf[c] = (byte)best; second[c] = (byte)next; plate[c] = (byte)best;
                    oldX[c] = sx; oldZ[c] = sz;
                    edge[c] = (d1 - d2) / 2;
                    var own = pieces[best];
                    if (capN > 0 || capS > 0) { land[c] = true; owner[c] = (byte)(capN > 0 ? NorthCapId : SouthCapId); value[c] = none; continue; }
                    owner[c] = (byte)ids[own.Group];
                    float sea = Math.Min(Math.Min(-Math.Max(capN, capS), Math.Min(z, 1 - z)) - PolarSea * 0.8f, Math.Min(x, Aspect - x) - SeamWidth * 0.8f);
                    bool joined = pieces[next].Group == own.Group;
                    if (d1 < (joined ? -2f : -0.5f) / DriftRows || sea < 0 || (!joined && edge[c] < wide / 2 && stage > 0.3f)) { value[c] = none; continue; }

                    float body = Sample(outer, sx, sz);
                    if (stage > 0.05f) body = Math.Min(body, joined ? d1 + 0.06f * Smooth(-0.07f, 0.0f, d2) : d1 + torn);
                    // Coasts wear and flood unevenly, each side of a rift in its own way.
                    float wear = 0.012f * (1 + 2.6f * coastB.Fbm(sx * 9 + best * 7, sz * 9, 6, 0.6f));
                    // Rifts that failed: long narrow arms of the sea.
                    float arm = Smooth(0.86f, 0.97f, rangeB.Ridged(sx * 2.3 + 70, sz * 2.3, 2)) * Smooth(0.0f, 0.3f, shapeC.Fbm(sx * 2.7, sz * 2.7 + 50, 2));
                    float f = Math.Min(0.09f, body) - wear;
                    // Low ground behind the coast: gulfs and inland seas.
                    float low = shapeB.Fbm(sx * 4.6 + 13, sz * 4.6, 6, 0.55f);
                    float drown = own.Type switch
                    {
                        LandType.Broken => 0.10f * Smooth(0.0f, 0.55f, low) + 0.07f * Smooth(0.35f, 0.9f, shapeC.Ridged(sx * 5, sz * 5, 4)),
                        LandType.Compact => 0.10f * Smooth(0.10f, 0.6f, low),
                        LandType.Subcontinent => 0.02f * Smooth(0.1f, 0.6f, low),
                        LandType.Archipelago => 0.045f - 0.16f * shapeC.Fbm(sx * 12, sz * 12, 6, 0.56f),
                        _ => 0.050f - 0.13f * shapeC.Fbm(sx * 9, sz * 9, 6, 0.56f) - 0.07f * Smooth(0.10f, 0.0f, (float)Math.Sqrt((sx - own.Cx) * (sx - own.Cx) + (sz - own.Cz) * (sz - own.Cz)))
                    };
                    f -= (drown + 0.11f * arm) * stretch;
                    value[c] = f;
                }
            });
            if (Roomy && stage > 0.3f) WidenSeas(second, value, wide);
            // Sea level is where it leaves the wanted share of land dry.
            int caps = 0;
            var list = new List<float>(n / 2);
            for (int c = 0; c < n; c++) if (land[c]) caps++; else if (value[c] > none) list.Add(value[c]);
            list.Sort();
            int take = (int)Math.Clamp((LandTarget - 0.005) * n - caps, 1, list.Count - 1);
            float level = Math.Max(list[list.Count - take], -0.09f);
            for (int c = 0; c < n; c++) if (!land[c] && value[c] > none) land[c] = value[c] >= level;
            FillPonds(value);
            lane = (float[])edge.Clone();
            DriftEdges(second, SignedDistance(land));
        }

        /// <summary>What happens at each plate edge: new sea floor behind a drifting piece, mountains and trenches in front of it.</summary>
        void DriftEdges(byte[] second, float[] shore)
        {
            int n = Rows * Cols;
            // Which way the nearest coast faces, from a smoothed distance field.
            var smooth = (float[])shore.Clone();
            Blur(smooth, Math.Max(1, Rows / 60));
            Blur(smooth, Math.Max(1, Rows / 60));
            Parallel.For(0, Rows, j =>
            {
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    var p = pieces[crustOf[c]]; var q = pieces[second[c]];
                    if (land[c] && owner[c] >= NorthCapId) { squeeze[c] = 0; edge[c] = 1; continue; }
                    float gx = smooth[j * Cols + Math.Min(Cols - 1, i + 2)] - smooth[j * Cols + Math.Max(0, i - 2)], gz = smooth[Math.Min(Rows - 1, j + 2) * Cols + i] - smooth[Math.Max(0, j - 2) * Cols + i];
                    float len = (float)Math.Sqrt(gx * gx + gz * gz) + 1e-4f;
                    float forward = -(gx * p.Vx + gz * p.Vz) / len, off = -shore[c] / Rows;
                    bool parted = split[crustOf[c], second[c]], joined = p.Group == q.Group && crustOf[c] != second[c] && stage > 0.05f;
                    if (joined && edge[c] < 0.06f) { squeeze[c] = 1; continue; }
                    if (parted && edge[c] < 0.02f && off > 0.004f) { squeeze[c] = -0.9f * Smooth(0, 0.2f, stage); continue; }
                    // A trench in front of the coasts that lead the way: close to some, behind an arc of islands at others.
                    float x = (i + 0.5f) / Rows, z = (j + 0.5f) / Rows;
                    float arc = 0.016f + 0.030f * Smooth(-0.1f, 0.15f, plateNoise.Fbm(x * 2.2 + 9, z * 2.2, 2));
                    edge[c] = Math.Abs(off - arc);
                    // Coasts that face a young ocean stay quiet.
                    float facing = parted ? 0.25f : 1;
                    squeeze[c] = Smooth(0.15f, 0.65f, forward) * facing * Smooth(0, 0.3f, stage);
                }
            });
        }
    }
}

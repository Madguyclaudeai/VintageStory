using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OverhaulCore.Planet;

namespace WorldLayout.Plan
{
    /// <summary>
    /// The whole planet, planned from the seed before any land exists: plates, continents, islands, mountain ranges and
    /// climate on a coarse grid. Uses no game code, so it can also be drawn and checked without the game.
    ///
    /// Lengths inside the planner are in "planet units": 1 is the distance from pole to pole. That makes every world
    /// size the same planet, only scaled.
    /// </summary>
    public partial class PlanetPlan : IPlanet
    {
        /// <summary>Raised when the same seed would give a different planet. Saved with each world.</summary>
        public const int Version = 4;
        /// <summary>Worlds planned before this version keep the older layout, without continental drift.</summary>
        public const int DriftSince = 2;
        /// <summary>From this version on, one continent stays in the middle of a spiral.</summary>
        const int CoreSince = 3;
        /// <summary>From this version on, no two landmasses come closer than a wide stretch of sea.</summary>
        const int RoomSince = 4;
        const int TargetRows = 784;

        public int SizeX { get; }
        public int SizeZ { get; }
        public bool IsPlanned => true;
        public Landmass[] Landmasses { get; private set; }
        public readonly long Seed;
        /// <summary>Blocks per grid cell.</summary>
        public readonly int Cell;
        public readonly int Cols, Rows;
        /// <summary>World width in planet units.</summary>
        public readonly float Aspect;

        // Grid data, row by row.
        internal readonly bool[] land;
        internal readonly byte[] owner;       // landmass id (territory at sea too), see Landmasses
        internal readonly float[] shore;      // cells to the coast, positive on land
        internal readonly float[] mountain, rangeAge, rift, ridge, rain, temp, inland;
        internal readonly byte[] plate;

        class Territory
        {
            public LandType Type;
            public float X, Z, R, Stretch, Cos, Sin;
            public float Share;
            public int Id;
            /// <summary>How strongly its land keeps away from the poles.</summary>
            public float Warmth;
        }

        /// <summary>A great stretch of water that continents keep out of.</summary>
        struct OpenOcean { public float X, Z, R, Wide; }

        class PlateSeed { public float X, Z, Vx, Vz; }

        /// <summary>Islands too small for the grid; they are added when a spot is looked up.</summary>
        internal struct SmallIsland { public float X, Z, R; public byte Owner; }

        readonly List<Territory> territories = new List<Territory>();
        readonly List<OpenOcean> oceans = new List<OpenOcean>();
        readonly List<PlateSeed> plates = new List<PlateSeed>();
        readonly Dictionary<int, List<SmallIsland>> smallIslands = new Dictionary<int, List<SmallIsland>>();
        readonly PlanNoise warpX, warpZ, shapeA, shapeB, shapeC, coastA, coastB, plateNoise, rangeA, rangeB, rangeMask, climateNoise, shelfNoise, floorNoise;
        internal int SmallIslandCount;

        /// <summary>Share of the planet that is land, polar land included.</summary>
        public readonly float LandTarget;

        public PlanetPlan(long seed, int sizeX, int sizeZ, float landShare = 0.35f, float? drift = null, DriftPattern? pattern = null, int version = Version)
        {
            drifting = drift != null;
            stage = drift ?? 1;
            this.version = version;
            Pattern = pattern ?? AnyPattern[new PlanRandom(seed, 430).Int(AnyPattern.Length)];
            LandTarget = Math.Clamp(landShare, 0.2f, 0.5f);
            // Less land means smaller polar caps too, or they would be most of it.
            CapHeight = 0.070f * (float)Math.Sqrt(LandTarget / 0.5f);
            Seed = seed;
            SizeX = sizeX;
            SizeZ = sizeZ;
            Cell = Math.Max(32, (int)Math.Round(sizeZ / (double)TargetRows / 32) * 32);
            Rows = Math.Max(8, (sizeZ + Cell - 1) / Cell);
            Cols = Math.Max(8, (sizeX + Cell - 1) / Cell);
            Aspect = sizeX / (float)sizeZ;

            int n = Rows * Cols;
            land = new bool[n]; owner = new byte[n]; plate = new byte[n];
            mountain = new float[n]; rangeAge = new float[n]; rift = new float[n]; ridge = new float[n];
            rain = new float[n]; temp = new float[n]; inland = new float[n];

            warpX = new PlanNoise(seed, 1); warpZ = new PlanNoise(seed, 2);
            shapeA = new PlanNoise(seed, 3); shapeB = new PlanNoise(seed, 4); shapeC = new PlanNoise(seed, 5);
            coastA = new PlanNoise(seed, 6); coastB = new PlanNoise(seed, 7);
            plateNoise = new PlanNoise(seed, 8);
            rangeA = new PlanNoise(seed, 9); rangeB = new PlanNoise(seed, 10); rangeMask = new PlanNoise(seed, 11);
            climateNoise = new PlanNoise(seed, 12); shelfNoise = new PlanNoise(seed, 13); floorNoise = new PlanNoise(seed, 14);

            if (drifting) { DriftLand(); shore = SignedDistance(land); }
            else
            {
                PlaceTerritories();
                ShapeLand();
                shore = SignedDistance(land);
                PlacePlates();
                PlacePlateFields();
            }
            PlaceIslands();
            shore = SignedDistance(land);
            BuildRanges();
            BuildClimate();
            Describe();
        }

        // ---------------------------------------------------------------- continents

        float Unit(int cells) => cells / (float)Rows;
        static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        internal static float Smooth(float from, float to, float x)
        {
            float t = Clamp01((x - from) / (to - from));
            return t * t * (3 - 2 * t);
        }

        readonly float CapHeight;
        /// <summary>Open ocean between the polar ice and any continent, as a share of pole to pole.</summary>
        const float PolarSea = 0.04f;
        /// <summary>Share of the width at each side that is always open sea, where east meets west.</summary>
        float SeamWidth => Math.Min(0.045f, Aspect * 0.04f);

        /// <summary>Continents besides the two polar ones.</summary>
        internal const int Continents = 6;

        void PlaceTerritories()
        {
            var rnd = new PlanRandom(Seed, 100);
            // One of each type, and the rest at random, more often large ones.
            var types = new List<LandType> { LandType.Compact, LandType.Broken, LandType.Island, LandType.Archipelago };
            while (types.Count < Continents)
            {
                float kind = rnd.Float();
                types.Add(kind < 0.35f ? LandType.Compact : kind < 0.65f ? LandType.Broken : kind < 0.85f ? LandType.Island : LandType.Archipelago);
            }
            int subs = 1 + rnd.Int(3);
            for (int i = 0; i < subs; i++) types.Add(LandType.Subcontinent);

            foreach (var type in types)
            {
                float r = type switch
                {
                    LandType.Compact => rnd.Range(0.95f, 1.45f),
                    LandType.Broken => rnd.Range(0.95f, 1.35f),
                    LandType.Island => rnd.Range(0.8f, 1.05f),
                    LandType.Archipelago => rnd.Range(0.75f, 1.0f),
                    _ => rnd.Range(0.4f, 0.6f)
                };
                // One giant now and then, and some continents hardly bigger than a subcontinent.
                r *= (float)Math.Pow(rnd.Range(0.66f, 1.35f), type is LandType.Compact or LandType.Broken ? 1 : 0.6);
                float angle = rnd.Range(0, (float)Math.PI);
                territories.Add(new Territory
                {
                    Type = type, R = r, Stretch = rnd.Range(1f, 1.5f), Cos = (float)Math.Cos(angle), Sin = (float)Math.Sin(angle),
                    Share = type switch { LandType.Compact => 0.95f, LandType.Broken => 0.8f, LandType.Island => 0.45f, LandType.Archipelago => 0.33f, _ => 0.7f },
                });
            }

            float left = SeamWidth, right = Aspect - SeamWidth, top = CapHeight + PolarSea + 0.02f, bottom = 1 - top;
            // One ocean as large as the largest continents together, and a lesser one well away from it.
            float x = rnd.Range(0.3f, Aspect - 0.3f);
            oceans.Add(new OpenOcean { X = x, Z = rnd.Range(0.38f, 0.62f), R = rnd.Range(0.23f, 0.29f), Wide = rnd.Range(1.0f, 1.25f) });
            float other = x + (x < Aspect / 2 ? 1 : -1) * rnd.Range(0.65f, 0.95f) * Aspect / 2;
            oceans.Add(new OpenOcean { X = other, Z = rnd.Range(0.25f, 0.75f), R = rnd.Range(0.13f, 0.18f), Wide = rnd.Range(0.7f, 1.4f) });
            double water = 0;
            foreach (var o in oceans) water += Math.PI * o.R * o.R * o.Wide;
            // Radii so that the circles together fill most of the free area.
            double sum = 0;
            foreach (var t in territories) sum += Math.PI * t.R * t.R;
            float scale = (float)Math.Sqrt(((right - left) * (bottom - top) - water) * 0.92 / sum);
            foreach (var t in territories)
            {
                t.R *= scale;
                t.X = rnd.Range(left, right);
                t.Z = rnd.Range(top, bottom);
            }
            // Push them apart until they settle.
            for (int step = 0; step < 400; step++)
            {
                float move = step < 300 ? 0.35f : 0.15f;
                for (int i = 0; i < territories.Count; i++)
                {
                    var a = territories[i];
                    float dx = 0, dz = 0;
                    for (int j = 0; j < territories.Count; j++)
                    {
                        if (i == j) continue;
                        var b = territories[j];
                        float ex = a.X - b.X, ez = a.Z - b.Z, d = (float)Math.Sqrt(ex * ex + ez * ez) + 1e-5f, want = (a.R + b.R) * 1.04f;
                        if (d >= want) continue;
                        float push = (want - d) / d * (b.R / want);
                        dx += ex * push; dz += ez * push;
                    }
                    a.X = Math.Clamp(a.X + dx * move, Math.Min(left + a.R * 0.8f, Aspect / 2), Math.Max(right - a.R * 0.8f, Aspect / 2));
                    foreach (var o in oceans)
                    {
                        float ex = (a.X - o.X) / o.Wide, ez = a.Z - o.Z, d = (float)Math.Sqrt(ex * ex + ez * ez) + 1e-5f, want = o.R + a.R * 0.85f;
                        if (d < want) { dx += ex * (want - d) / d * 0.8f; dz += ez * (want - d) / d * 0.8f; }
                    }
                    // A light pull to the equator, so that room left over ends up as polar ocean.
                    dz += (0.5f - a.Z) * 0.05f;
                    a.Z = Math.Clamp(a.Z + dz * move, Math.Min(top + a.R * 0.75f, 0.5f), Math.Max(bottom - a.R * 0.75f, 0.5f));
                }
            }
            // One landmass or two may reach into the cold; the rest thin out toward the poles.
            foreach (var t in territories) t.Warmth = 1;
            for (int k = 0; k < 2; k++) territories[rnd.Int(territories.Count)].Warmth = 0.55f;
            for (int i = 0; i < territories.Count; i++) territories[i].Id = i + 1;
        }

        int NorthCapId => territories.Count + 1;
        int SouthCapId => territories.Count + 2;
        int OceanIslandsId => territories.Count + 3;

        /// <summary>How far the polar land reaches from the pole here, in planet units (0 or less near the sides).</summary>
        float CapReach(float x, bool north)
        {
            float across = 2 * x / Aspect - 1;
            float curve = 1 - across * across / 0.45f;
            if (curve <= 0) return -0.05f;
            var noise = north ? shapeB : shapeC;
            float s = (float)Math.Pow(curve, 0.75);
            return CapHeight * s * (1 + 0.28f * noise.Fbm(x * 3.1, north ? 71.5 : 93.5, 3)) + 0.012f * s * noise.Fbm(x * 21, north ? 11.5 : 23.5, 4);
        }

        void ShapeLand()
        {
            int count = territories.Count;
            var value = new float[Rows * Cols];
            const float none = float.MinValue;
            var usable = new bool[Rows * Cols];
            Parallel.For(0, Rows, j =>
            {
                float z = (j + 0.5f) / Rows;
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    float x = (i + 0.5f) / Rows;
                    float capN = CapReach(x, true) - z, capS = CapReach(x, false) - (1 - z);
                    if (capN > 0 || capS > 0)
                    {
                        land[c] = true;
                        owner[c] = (byte)(capN > 0 ? NorthCapId : SouthCapId);
                        value[c] = none;
                        continue;
                    }
                    float capGap = -Math.Max(capN, capS);

                    float wx = x + 0.10f * warpX.Fbm(x * 3.0, z * 3.0, 6, 0.55f), wz = z + 0.10f * warpZ.Fbm(x * 3.0, z * 3.0, 6, 0.55f);
                    float d1 = 1e9f, d2 = 1e9f;
                    int best = 0, second = 0;
                    for (int k = 0; k < count; k++)
                    {
                        var t = territories[k];
                        float ex = wx - t.X, ez = wz - t.Z;
                        float u = (ex * t.Cos + ez * t.Sin) / t.Stretch, v = (ez * t.Cos - ex * t.Sin) * (0.5f + 0.5f * t.Stretch);
                        float d = (float)Math.Sqrt(u * u + v * v) / t.R;
                        if (d < d1) { d2 = d1; second = best; d1 = d; best = k; }
                        else if (d < d2) { d2 = d; second = k; }
                    }
                    var own = territories[best];
                    owner[c] = (byte)own.Id;

                    // Free water between neighbours, the ice caps and the two sides of the map.
                    float border = (d2 - d1) * (own.R + territories[second].R) * 0.25f;
                    border = Math.Min(border, Math.Min(capGap, Math.Min(z, 1 - z)) - PolarSea * (1.25f + 1.3f * warpZ.Fbm(x * 4, z * 4 + 60, 4)));
                    border = Math.Min(border, Math.Min(x, Aspect - x) - SeamWidth * 0.8f);
                    if (border < 0.009f) { value[c] = none; continue; }
                    float gap = Math.Max(0.015f, 0.045f + 0.045f * shapeC.Fbm(x * 3.2 + 40, z * 3.2, 3));
                    // Noise lookups bent by the same warp, so coasts curl instead of following contour lines.
                    float qx = x + 0.6f * (wx - x), qz = z + 0.6f * (wz - z);
                    float keep = 1 - Clamp01(border / gap);

                    float body = 1 - d1 * (0.75f + 0.45f * d1), f;
                    switch (own.Type)
                    {
                        case LandType.Compact:
                            f = 1.0f * body + 0.95f * shapeA.Fbm(qx * 3.4, qz * 3.4, 7, 0.55f);
                            break;
                        case LandType.Broken:
                            // Deep bays and arms of the sea between peninsulas.
                            f = 0.55f * body + 1.0f * shapeA.Fbm(qx * 6.0, qz * 6.0, 7, 0.58f) - 0.55f * shapeB.Ridged(qx * 3.6, qz * 3.6, 3) + 0.2f;
                            break;
                        case LandType.Island:
                            // One main landmass off to a side, the rest islands.
                            f = Math.Max(1.2f * (0.52f - d1) + 0.55f * shapeA.Fbm(qx * 5, qz * 5, 7, 0.56f) + 0.10f,
                                0.25f * body + 1.25f * shapeB.Fbm(qx * 12, qz * 12, 6, 0.55f) - 0.38f);
                            break;
                        case LandType.Archipelago:
                            f = 0.28f * body + 1.3f * shapeB.Fbm(qx * 13, qz * 13, 6, 0.56f);
                            break;
                        default:
                            f = 0.95f * body + 0.85f * shapeA.Fbm(qx * 6.5, qz * 6.5, 7, 0.56f);
                            break;
                    }
                    // Less and less land toward the poles, which leaves a wide polar ocean.
                    float cold = 1 - Smooth(CapHeight + PolarSea * 0.5f, 0.24f, Math.Min(z, 1 - z) + 0.13f * warpX.Fbm(x * 2.3 + 30, z * 2.3, 4));
                    float off = 0.6f * own.Warmth * cold;
                    // The same in small at the sides, or coasts there would run straight along the seam.
                    float side = Math.Min(x, Aspect - x) - SeamWidth + 0.13f * warpZ.Fbm(x * 2.3, z * 2.3 + 30, 4);
                    off += 0.6f * (1 - Smooth(0, 0.13f, side));
                    foreach (var o in oceans)
                    {
                        float ex = (wx - o.X) / o.Wide, ez = wz - o.Z, d = (float)Math.Sqrt(ex * ex + ez * ez) / o.R;
                        off += 1.6f * (1 - Smooth(0.75f, 1.12f, d));
                    }
                    value[c] = f - 1.6f * keep * keep - off;
                    usable[c] = off < 0.35f;
                }
            });

            OpenSeas(value);

            // Give each landmass its area: the highest cells of its own territory become land.
            int cells = Rows * Cols, capCells = 0;
            var free = new List<float>[count];
            for (int k = 0; k < count; k++) free[k] = new List<float>();
            var room = new int[count];
            for (int c = 0; c < cells; c++)
            {
                if (land[c]) capCells++;
                else if (value[c] > none)
                {
                    free[owner[c] - 1].Add(value[c]);
                    if (usable[c]) room[owner[c] - 1]++;
                }
            }
            double target = (LandTarget - 0.005) * cells - capCells;
            var want = new double[count];
            double wanted = 0;
            for (int k = 0; k < count; k++) { want[k] = territories[k].Share * Math.PI * territories[k].R * territories[k].R * Rows * Rows; wanted += want[k]; }
            var most = new double[count];
            for (int k = 0; k < count; k++)
                // Never so much that a continent takes the shape of the room it has.
                most[k] = Math.Max(room[k], free[k].Count * 0.3) * (territories[k].Type switch { LandType.Archipelago => 0.36, LandType.Island => 0.50, LandType.Broken => 0.54, _ => 0.60 });
            // With a lot of land, or little room beside the oceans, that has to give way.
            for (int step = 0; step < 30; step++)
            {
                double sum = 0;
                foreach (double m in most) sum += m;
                if (sum >= target * 1.03) break;
                for (int k = 0; k < count; k++) most[k] = Math.Min(most[k] * 1.06, free[k].Count * 0.86);
            }
            // Scale up to the target; what a full territory can't take goes to the others.
            double f1 = target / wanted;
            for (int pass = 0; pass < 8; pass++)
            {
                double got = 0, open = 0;
                for (int k = 0; k < count; k++) { double a = Math.Min(most[k], want[k] * f1); got += a; if (a < most[k]) open += want[k]; }
                if (open <= 0 || Math.Abs(got - target) < target * 0.002) break;
                f1 += (target - got) / open;
            }
            var cut = new float[count];
            for (int k = 0; k < count; k++)
            {
                var list = free[k];
                if (list.Count == 0) { cut[k] = float.MaxValue; continue; }
                list.Sort();
                int take = (int)Math.Min(most[k], want[k] * f1);
                cut[k] = list[Math.Clamp(list.Count - take, 0, list.Count - 1)];
            }
            for (int c = 0; c < cells; c++) if (!land[c] && value[c] > none) land[c] = value[c] >= cut[owner[c] - 1];

            FillPonds(value);
        }

        /// <summary>Open water between continents in blocks: far out of sight of each other, also on small planets.</summary>
        float WideGap => Math.Clamp(SizeZ * 0.02f, 2500, 8000);

        /// <summary>
        /// Keeps the sea open along every border between two landmasses. Most borders get a wide stretch of ocean; one or two
        /// spots on the planet are straits with land on both sides in sight.
        /// </summary>
        void OpenSeas(float[] value)
        {
            var rnd = new PlanRandom(Seed, 120);
            var border = new List<int>();
            var isBorder = new bool[Rows * Cols];
            for (int j = 0; j < Rows - 1; j++)
                for (int i = 0; i < Cols - 1; i++)
                {
                    int c = j * Cols + i;
                    if (land[c] || (owner[c] == owner[c + 1] && owner[c] == owner[c + Cols])) continue;
                    if (land[c + 1] || land[c + Cols]) continue;
                    isBorder[c] = true;
                    border.Add(c);
                }
            // Coasts are moved by up to a cell or so when they are drawn in detail.
            float wide = WideGap / Cell + 3, narrow = 1000f / Cell + 1;
            var all = Distance(isBorder, true);

            int straits = 1 + (rnd.Float() < 0.4f ? 1 : 0);
            float reach = 0.022f * Rows;
            for (int n = 0, tries = 0; n < straits && tries < 200 && border.Count > 0; tries++)
            {
                int c = border[rnd.Int(border.Count)], si = c % Cols, sj = c / Cols;
                if (value[c] == float.MinValue && !NearLand(si, sj)) continue;
                if (owner[c] == owner[Math.Min(c + 3, border.Count > 0 ? land.Length - 1 : c)] && owner[c] == owner[Math.Min(c + 3 * Cols, land.Length - 1)]) continue;
                n++;
                // Land reaches out from both sides here.
                int r = (int)(reach * 2.2f);
                for (int j = Math.Max(0, sj - r); j <= Math.Min(Rows - 1, sj + r); j++)
                    for (int i = Math.Max(0, si - r); i <= Math.Min(Cols - 1, si + r); i++)
                    {
                        int k = j * Cols + i;
                        float d = (float)Math.Sqrt((i - si) * (i - si) + (j - sj) * (j - sj));
                        if (d > r || land[k]) continue;
                        if (d < reach) isBorder[k] = false;
                        if (all[k] < narrow / 2) continue;
                        if (value[k] == float.MinValue) value[k] = 0;
                        value[k] += 1.3f * (1 - Smooth(reach * 0.5f, r, d + 0.35f * reach * shapeC.Fbm(i / 9.0, j / 9.0, 3)));
                    }
            }

            var toWide = Distance(isBorder, true);
            var toCap = Distance(land, true);
            for (int c = 0; c < value.Length; c++)
                if (!land[c] && (all[c] < narrow / 2 || toWide[c] < wide / 2 || toCap[c] < wide)) value[c] = float.MinValue;

            // Only where the two landmasses would have been near each other anyway, and away from the poles and the sides.
            bool NearLand(int i, int j) => i > Cols * 0.08f && i < Cols * 0.92f && j > Rows * 0.17f && j < Rows * 0.83f;
        }

        /// <summary>Closed-off water smaller than an inland sea becomes land (the game makes its own lakes).</summary>
        void FillPonds(float[] value)
        {
            var comp = Components(false, out var sizes, out var first);
            int limit = Math.Max(4, Rows * Rows / 5000);
            for (int c = 0; c < land.Length; c++)
            {
                if (land[c] || value[c] == float.MinValue) continue;
                int size = sizes[comp[c]];
                bool compact = territories.Count >= owner[c] && owner[c] > 0 && territories[owner[c] - 1].Type is LandType.Compact or LandType.Subcontinent;
                if (size < (compact ? limit * 3 : limit)) land[c] = true;
            }
        }

        /// <summary>Numbers each connected piece of land (or water).</summary>
        int[] Components(bool ofLand, out List<int> sizes, out List<int> firstCell)
        {
            var comp = new int[land.Length];
            Array.Fill(comp, -1);
            sizes = new List<int>();
            firstCell = new List<int>();
            var stack = new Stack<int>();
            for (int s = 0; s < comp.Length; s++)
            {
                if (comp[s] >= 0 || land[s] != ofLand) continue;
                int id = sizes.Count, size = 0;
                stack.Push(s);
                comp[s] = id;
                while (stack.Count > 0)
                {
                    int c = stack.Pop(), i = c % Cols, j = c / Cols;
                    size++;
                    if (i > 0) Visit(c - 1);
                    if (i < Cols - 1) Visit(c + 1);
                    if (j > 0) Visit(c - Cols);
                    if (j < Rows - 1) Visit(c + Cols);
                }
                sizes.Add(size);
                firstCell.Add(s);

                void Visit(int n)
                {
                    if (comp[n] >= 0 || land[n] != ofLand) return;
                    comp[n] = id;
                    stack.Push(n);
                }
            }
            return comp;
        }

        // ---------------------------------------------------------------- distance to the coast

        /// <summary>Exact distance in cells to the nearest cell of the other kind, positive on land (Felzenszwalb and Huttenlocher).</summary>
        float[] SignedDistance(bool[] mask)
        {
            var toSea = Distance(mask, false);
            var toLand = Distance(mask, true);
            var result = new float[mask.Length];
            for (int c = 0; c < result.Length; c++) result[c] = mask[c] ? toSea[c] - 0.5f : 0.5f - toLand[c];
            // A light blur takes the grid's stair steps out of the coast.
            var blurred = new float[result.Length];
            Parallel.For(0, Rows, j =>
            {
                for (int i = 0; i < Cols; i++)
                {
                    float sum = 0, w = 0;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int a = i + di, b = j + dj;
                            if (a < 0 || b < 0 || a >= Cols || b >= Rows) continue;
                            float k = (di == 0 ? 2 : 1) * (dj == 0 ? 2 : 1);
                            sum += result[b * Cols + a] * k; w += k;
                        }
                    blurred[j * Cols + i] = sum / w;
                }
            });
            return blurred;
        }

        internal float[] Distance(bool[] mask, bool to) => Distance(mask, to, Cols, Rows);

        static float[] Distance(bool[] mask, bool to, int Cols, int Rows)
        {
            const float inf = 1e12f;
            var g = new float[mask.Length];
            for (int c = 0; c < g.Length; c++) g[c] = mask[c] == to ? 0 : inf;
            Parallel.For(0, Cols, () => new Pass(Math.Max(Rows, Cols)), (i, _, p) => { p.Run(g, i, Cols, Rows); return p; }, _ => { });
            Parallel.For(0, Rows, () => new Pass(Math.Max(Rows, Cols)), (j, _, p) => { p.Run(g, j * Cols, 1, Cols); return p; }, _ => { });
            for (int c = 0; c < g.Length; c++) g[c] = (float)Math.Sqrt(Math.Min(g[c], 1e8f));
            return g;
        }

        class Pass
        {
            readonly float[] f, z;
            readonly int[] v;
            public Pass(int n) { f = new float[n]; z = new float[n + 1]; v = new int[n]; }

            public void Run(float[] g, int start, int stride, int n)
            {
                for (int q = 0; q < n; q++) f[q] = g[start + q * stride];
                int k = 0;
                v[0] = 0; z[0] = float.NegativeInfinity; z[1] = float.PositiveInfinity;
                for (int q = 1; q < n; q++)
                {
                    float s;
                    while (true)
                    {
                        int r = v[k];
                        s = (float)(((f[q] + (double)q * q) - (f[r] + (double)r * r)) / (2.0 * q - 2.0 * r));
                        if (s > z[k] || k == 0) break;
                        k--;
                    }
                    if (s <= z[k]) { v[k] = q; z[k + 1] = float.PositiveInfinity; continue; }
                    k++;
                    v[k] = q; z[k] = s; z[k + 1] = float.PositiveInfinity;
                }
                k = 0;
                for (int q = 0; q < n; q++)
                {
                    while (z[k + 1] < q) k++;
                    float d = q - v[k];
                    g[start + q * stride] = d * d + f[v[k]];
                }
            }
        }
    }
}

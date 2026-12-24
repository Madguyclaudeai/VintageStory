using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OverhaulCore.Planet;

namespace WorldLayout.Plan
{
    // Climate, and looking the plan up at a block position.
    public partial class PlanetPlan
    {
        static readonly float[] BeltLat = { 0, 0.09f, 0.17f, 0.25f, 0.33f, 0.43f, 0.54f, 0.68f, 0.80f, 0.90f, 1 };
        static readonly float[] BeltRain = { 0.95f, 0.86f, 0.66f, 0.46f, 0.44f, 0.64f, 0.80f, 0.66f, 0.45f, 0.30f, 0.20f };

        /// <summary>Rain an average coast gets at this latitude, 0 to 1.</summary>
        public static float Belt(float absLat)
        {
            for (int k = 1; k < BeltLat.Length; k++)
                if (absLat <= BeltLat[k])
                {
                    float t = (absLat - BeltLat[k - 1]) / (BeltLat[k] - BeltLat[k - 1]);
                    t = t * t * (3 - 2 * t);
                    return BeltRain[k - 1] + (BeltRain[k] - BeltRain[k - 1]) * t;
                }
            return BeltRain[BeltRain.Length - 1];
        }

        /// <summary>Yearly average at sea level on a coast, in degrees C.</summary>
        public static float LatitudeTemperature(float absLat) => 28.5f - 48.5f * (float)Math.Pow(absLat, 1.65);

        /// <summary>1 where the wind blows from the west (middle latitudes), 0 where it blows from the east.</summary>
        static float Westerly(float absLat) => Smooth(0.29f, 0.37f, absLat) * (1 - Smooth(0.68f, 0.76f, absLat));

        public double Latitude(double z) => Math.Clamp(1 - 2 * z / SizeZ, -1, 1);

        /// <summary>
        /// Air picks up water over the sea and loses it over land, most of it against mountains. Following it along each
        /// row gives wet windward coasts, dry interiors and rain shadows. Near the equator forests give the rain back, so
        /// the interior stays wet.
        /// </summary>
        void BuildClimate()
        {
            var wet = new float[Rows * Cols];
            float perCell = 784f / Rows;
            Parallel.For(0, Rows, j =>
            {
                float lat = Math.Abs((float)Latitude((j + 0.5) * Cell));
                float west = Westerly(lat), equator = 1 - Smooth(0.05f, 0.2f, lat);
                if (west > 0) March(1, west);
                if (west < 1) March(-1, 1 - west);

                void March(int dir, float weight)
                {
                    float air = 0.8f;
                    for (int lap = 0; lap < 2; lap++)
                        for (int s = 0; s < Cols; s++)
                        {
                            int c = j * Cols + (dir > 0 ? s : Cols - 1 - s);
                            if (!land[c]) air += (1 - air) * 0.045f * perCell;
                            else
                            {
                                float m = Math.Max(0, mountain[c] - 0.3f);
                                air -= air * Math.Min(0.5f, (0.0056f * (1 - 0.8f * equator) + 0.055f * m * m) * perCell);
                            }
                            if (lap == 1) wet[c] += air * weight;
                        }
                }
            });
            Blur(wet, Math.Max(1, Rows / 130));
            Blur(wet, Math.Max(1, Rows / 130));

            Parallel.For(0, Rows, j =>
            {
                float lat = Math.Abs((float)Latitude((j + 0.5) * Cell)), z = (j + 0.5f) / Rows;
                float equator = 1 - Smooth(0.04f, 0.27f, lat);
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    float x = (i + 0.5f) / Rows, dist = Math.Max(0, shore[c]) / Rows;
                    float inner = 1 - (float)Math.Exp(-dist / 0.055f);
                    inland[c] = inner;
                    // The belts wander north and south a little, so they don't read as stripes.
                    float shift = 0.24f * climateNoise.Fbm(x * 2.8, z * 2.8, 5);
                    float belt = Belt(Math.Clamp(lat + shift, 0, 1));
                    float moist = wet[c];
                    float dry = 0.10f + 1.16f * moist;
                    float r = belt * (equator + (1 - equator) * dry);
                    r += 0.09f * (float)Math.Exp(-dist / 0.012f) * Smooth(0.45f, 0.8f, moist);
                    r += 0.14f * climateNoise.Fbm(x * 9 + 30, z * 9, 4);
                    rain[c] = Math.Clamp(r, 0.02f, 1);

                    float t = LatitudeTemperature(Math.Clamp(lat + shift * 0.35f, 0, 1));
                    t += inner * (lat < 0.4f ? 2.5f : -3.5f * Smooth(0.4f, 0.7f, lat));
                    t += 1.6f * climateNoise.Fbm(x * 7 - 30, z * 7, 3);
                    temp[c] = t;
                }
            });
        }

        void Blur(float[] g, int radius)
        {
            var tmp = new float[g.Length];
            float k = 1f / (2 * radius + 1);
            Parallel.For(0, Rows, j =>
            {
                float sum = 0;
                for (int d = -radius; d <= radius; d++) sum += g[j * Cols + (d + Cols) % Cols];
                for (int i = 0; i < Cols; i++)
                {
                    tmp[j * Cols + i] = sum * k;
                    sum += g[j * Cols + (i + radius + 1) % Cols] - g[j * Cols + (i - radius + Cols) % Cols];
                }
            });
            Parallel.For(0, Cols, i =>
            {
                float sum = 0;
                for (int d = -radius; d <= radius; d++) sum += tmp[Math.Clamp(d, 0, Rows - 1) * Cols + i];
                for (int j = 0; j < Rows; j++)
                {
                    g[j * Cols + i] = sum * k;
                    sum += tmp[Math.Min(Rows - 1, j + radius + 1) * Cols + i] - tmp[Math.Max(0, j - radius) * Cols + i];
                }
            });
        }

        // ---------------------------------------------------------------- lookups

        float Lerp(float[] g, double cx, double cz)
        {
            cx -= 0.5; cz -= 0.5;
            int i = (int)Math.Floor(cx), j = (int)Math.Floor(cz);
            float fx = (float)(cx - i), fz = (float)(cz - j);
            int i0 = Math.Clamp(i, 0, Cols - 1), i1 = Math.Clamp(i + 1, 0, Cols - 1), j0 = Math.Clamp(j, 0, Rows - 1) * Cols, j1 = Math.Clamp(j + 1, 0, Rows - 1) * Cols;
            float a = g[j0 + i0] + (g[j0 + i1] - g[j0 + i0]) * fx, b = g[j1 + i0] + (g[j1 + i1] - g[j1 + i0]) * fx;
            return a + (b - a) * fz;
        }

        /// <summary>Cells to the coast with the fine bays and headlands the grid is too coarse for.</summary>
        float ShoreCells(double cx, double cz, out byte smallOwner)
        {
            smallOwner = 0;
            float s = Lerp(shore, cx, cz);
            if (s > -14 && s < 14)
            {
                float fade = 1 - Math.Abs(s) / 14;
                s += fade * (1.15f * coastA.Fbm(cx / 7, cz / 7, 5, 0.55f) + 0.35f * coastB.Fbm(cx / 1.3, cz / 1.3, 3));
            }
            if (s < 1 && smallIslands.TryGetValue(((int)cz >> 4) * 4096 + ((int)cx >> 4), out var list))
                foreach (var isl in list)
                {
                    double dx = cx - isl.X, dz = cz - isl.Z;
                    double d = Math.Sqrt(dx * dx + dz * dz);
                    if (d > isl.R * 2 + 1) continue;
                    float v = isl.R * (1 + 0.5f * coastA.Fbm(cx / isl.R * 0.9 + isl.X, cz / isl.R * 0.9, 4)) - (float)d;
                    if (v > s) { s = v; smallOwner = isl.Owner; }
                }
            return s;
        }

        public PlanetSpot At(double x, double z)
        {
            double cx = x / Cell, cz = z / Cell;
            var p = new PlanetSpot { Latitude = (float)Latitude(z) };
            float s = ShoreCells(cx, cz, out byte small);
            int c = Math.Clamp((int)cz, 0, Rows - 1) * Cols + Math.Clamp((int)cx, 0, Cols - 1);
            p.Shore = s * Cell;
            p.Plate = plate[c];
            p.Temperature = Lerp(temp, cx, cz);
            p.Rain = Lerp(rain, cx, cz);
            p.Inland = s > 0 ? Lerp(inland, cx, cz) : 0;
            if (s > 0)
            {
                p.Landmass = small != 0 ? small : OwnerNear(c, cx, cz);
                p.Mountain = small != 0 ? 0.6f * Clamp01(s / 1.2f) : Lerp(mountain, cx, cz);
                p.RangeAge = small != 0 ? 0 : Lerp(rangeAge, cx, cz);
                p.Rift = Lerp(rift, cx, cz);
            }
            else
            {
                float r = Lerp(ridge, cx, cz);
                p.Rift = Math.Max(0, r);
                p.Ocean = Depth(cx, cz, -s, r);
            }
            return p;
        }

        /// <summary>
        /// The landmass at a spot of land. The bent coastline runs a little past the land cells, and at sea a cell belongs to
        /// the nearest territory, so beside a polar cap the cell's own owner can be the wrong one.
        /// </summary>
        byte OwnerNear(int c, double cx, double cz)
        {
            if (land[c]) return owner[c];
            int col = c % Cols, row = c / Cols, best = c;
            double nearest = double.MaxValue;
            for (int j = Math.Max(0, row - 2); j <= Math.Min(Rows - 1, row + 2); j++)
                for (int i = Math.Max(0, col - 2); i <= Math.Min(Cols - 1, col + 2); i++)
                {
                    double d = (i + 0.5 - cx) * (i + 0.5 - cx) + (j + 0.5 - cz) * (j + 0.5 - cz);
                    if (land[j * Cols + i] && d < nearest) { nearest = d; best = j * Cols + i; }
                }
            return owner[best];
        }

        /// <summary>
        /// Ocean map value by distance offshore: a shelf that is wide on some coasts and narrow on others, a slope, then deep
        /// sea with ridges and trenches. Under the game's rules 3 is one block of depth at world height 256.
        /// </summary>
        float Depth(double cx, double cz, float off, float ridgeHere)
        {
            float shelf = 5.5f + 4.5f * shelfNoise.Fbm(cx / 60, cz / 60, 2);
            shelf = Math.Max(1.5f, shelf);
            // Blocks matter here, not cells: beaches drop at the same rate on a small planet.
            float offBlocks = off * Cell;
            float v = 28 + 22 * Clamp01(offBlocks / 380f);   // the ground under the sea starts a little above sea level
            float slope = Smooth(shelf, shelf + 4.5f, off);
            float deep = 165 + 22 * floorNoise.Fbm(cx / 22, cz / 22, 3) - 85 * Math.Max(0, ridgeHere) + 55 * Math.Max(0, -ridgeHere);
            return Math.Clamp(v + (deep - v) * slope, 4, 235);
        }

        void Describe()
        {
            int count = OceanIslandsId;
            var all = new Landmass[count];
            for (int k = 1; k <= count; k++)
                all[k - 1] = new Landmass
                {
                    Id = k,
                    Type = k <= territories.Count ? territories[k - 1].Type : k == OceanIslandsId ? LandType.OceanIsland : LandType.Polar
                };
            var comp = Components(true, out var sizes, out var first);
            double cellArea = (double)Cell * Cell;
            var sx = new double[count]; var sz = new double[count]; var n = new double[count]; var m = new double[count];
            for (int c = 0; c < land.Length; c++)
            {
                if (!land[c]) continue;
                int k = owner[c] - 1;
                sx[k] += c % Cols; sz[k] += c / Cols; n[k]++;
                if (mountain[c] >= 0.5f) m[k]++;
            }
            for (int k = 0; k < count; k++)
            {
                if (n[k] == 0) continue;
                all[k].X = (int)((sx[k] / n[k] + 0.5) * Cell); all[k].Z = (int)((sz[k] / n[k] + 0.5) * Cell);
                all[k].Area = n[k] * cellArea;
                all[k].MountainShare = (float)(m[k] / n[k]);
            }
            for (int p = 0; p < sizes.Count; p++)
            {
                var l = all[owner[first[p]] - 1];
                l.Pieces++;
                l.MainlandArea = Math.Max(l.MainlandArea, sizes[p] * cellArea);
            }
            foreach (var list in new HashSet<SmallIsland>(AllSmall())) all[list.Owner - 1].Pieces++;
            Landmasses = all;
            pieceOf = comp;
            pieceSizes = sizes;
        }

        IEnumerable<SmallIsland> AllSmall() { foreach (var l in smallIslands.Values) foreach (var s in l) yield return s; }

        int[] pieceOf;
        List<int> pieceSizes;

        /// <summary>Size class of the piece of land at a spot.</summary>
        public LandSize SizeAt(double x, double z)
        {
            var p = At(x, z);
            if (!p.IsLand) return LandSize.None;
            int c = Math.Clamp((int)(z / Cell), 0, Rows - 1) * Cols + Math.Clamp((int)(x / Cell), 0, Cols - 1);
            return pieceOf[c] < 0 ? LandSize.SmallIsland : SizeOf(pieceSizes[pieceOf[c]]);
        }

        LandSize SizeOf(int cells)
        {
            float share = cells / (float)(Rows * Cols);
            return share >= 0.018f ? LandSize.Continent : share >= 0.006f ? LandSize.Subcontinent : share >= 0.0005f ? LandSize.LargeIsland : LandSize.SmallIsland;
        }

        /// <summary>Separate pieces of land by size class (index = <see cref="LandSize"/>).</summary>
        public int[] CountBySize()
        {
            var n = new int[5];
            foreach (int s in pieceSizes) n[(int)SizeOf(s)]++;
            n[(int)LandSize.SmallIsland] += SmallIslandCount;
            return n;
        }

        public float LandShare()
        {
            int n = 0;
            foreach (bool b in land) if (b) n++;
            return n / (float)land.Length;
        }

        /// <summary>
        /// Open water in blocks between every two neighbouring continents and subcontinents at the place where they are
        /// closest, their own islands included, and from each stretch of coast to the nearest other one.
        /// </summary>
        internal List<float> Gaps(out List<float> coast)
        {
            int count = OceanIslandsId - 1;
            var to = new float[count + 1][];
            Parallel.For(1, count + 1, k =>
            {
                var mask = new bool[land.Length];
                for (int c = 0; c < mask.Length; c++) mask[c] = land[c] && owner[c] == k;
                to[k] = Distance(mask, true);
            });
            var neighbours = new HashSet<(int, int)>();
            var closest = new float[count + 1, count + 1];
            for (int a = 1; a <= count; a++) for (int b = 1; b <= count; b++) closest[a, b] = float.MaxValue;
            coast = new List<float>();
            for (int j = 1; j < Rows - 1; j++)
                for (int i = 1; i < Cols - 1; i++)
                {
                    int c = j * Cols + i;
                    if (!land[c])
                    {
                        // Neighbours are the two nearest continents of some spot of sea.
                        int near = 0, second = 0;
                        for (int k = 1; k <= count; k++)
                            if (near == 0 || to[k][c] < to[near][c]) { second = near; near = k; }
                            else if (second == 0 || to[k][c] < to[second][c]) second = k;
                        if (Math.Abs(to[near][c] - to[second][c]) < 1) neighbours.Add((Math.Min(near, second), Math.Max(near, second)));
                        continue;
                    }
                    int own = owner[c];
                    if (own > count || (land[c - 1] && land[c + 1] && land[c - Cols] && land[c + Cols])) continue;
                    float best = float.MaxValue;
                    for (int k = 1; k <= count; k++)
                    {
                        if (k == own) continue;
                        closest[own, k] = Math.Min(closest[own, k], to[k][c]);
                        best = Math.Min(best, to[k][c]);
                    }
                    if (own <= territories.Count) coast.Add((best - 1) * Cell);
                }
            var gaps = new List<float>();
            foreach (var (a, b) in neighbours) gaps.Add((Math.Min(closest[a, b], closest[b, a]) - 1) * Cell);
            return gaps;
        }

        /// <summary>
        /// Open water in blocks between each polar cap and the nearest continent, the share of the planet under polar ice, and
        /// the share of land in each of ten equal belts from the north to the south.
        /// </summary>
        internal (List<float> Gaps, float Ice, float[] Belts) Polar()
        {
            var gaps = new List<float>();
            int ice = 0;
            var belts = new float[10];
            foreach (int id in new[] { NorthCapId, SouthCapId })
            {
                var mask = new bool[land.Length];
                for (int c = 0; c < mask.Length; c++) if (land[c] && owner[c] == id) { mask[c] = true; ice++; }
                var to = Distance(mask, true);
                float near = float.MaxValue;
                for (int c = 0; c < mask.Length; c++) if (land[c] && owner[c] <= territories.Count) near = Math.Min(near, to[c]);
                gaps.Add((near - 1) * Cell);
            }
            for (int c = 0; c < land.Length; c++) if (land[c]) belts[c / Cols * 10 / Rows] += 10f / land.Length;
            return (gaps, ice / (float)land.Length, belts);
        }

        /// <summary>
        /// Blocks across the largest circle of sea without a continent or polar ice in it (ocean islands may be), and the
        /// deepest interior: blocks from the sea to the middle of the largest continent.
        /// </summary>
        internal (float Ocean, float Interior) Widest()
        {
            var mask = new bool[land.Length];
            for (int c = 0; c < mask.Length; c++) mask[c] = land[c] && owner[c] != OceanIslandsId;
            var to = Distance(mask, true);
            float sea = 0, inside = 0;
            for (int c = 0; c < mask.Length; c++)
            {
                // The sides of the map are sea on both sides, so they don't end an ocean, but only what is on the map counts.
                sea = Math.Max(sea, Math.Min(to[c], Math.Min(c % Cols, Cols - 1 - c % Cols) + 1));
                if (land[c] && owner[c] <= territories.Count) inside = Math.Max(inside, shore[c]);
            }
            return (2 * sea * Cell, inside * Cell);
        }

        /// <summary>Numbers of the continents that touch (there should be none).</summary>
        public List<(int, int)> TouchingContinents()
        {
            var found = new HashSet<(int, int)>();
            for (int j = 0; j < Rows - 1; j++)
                for (int i = 0; i < Cols - 1; i++)
                {
                    int c = j * Cols + i;
                    if (!land[c]) continue;
                    foreach (int o in new[] { c + 1, c + Cols })
                        if (land[o] && owner[o] != owner[c] && owner[o] != OceanIslandsId && owner[c] != OceanIslandsId)
                            found.Add((Math.Min(owner[c], owner[o]), Math.Max(owner[c], owner[o])));
                }
            return new List<(int, int)>(found);
        }
    }
}

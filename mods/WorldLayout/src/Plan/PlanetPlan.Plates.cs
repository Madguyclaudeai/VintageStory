using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using OverhaulCore.Planet;

namespace WorldLayout.Plan
{
    // Plates, mountain ranges, rifts, ocean ridges and the islands they make.
    public partial class PlanetPlan
    {
        float[] squeeze;      // plates pushing together here (0 to 1), near a plate edge
        float[] edge;         // planet units to the nearest plate edge

        void PlacePlates()
        {
            var rnd = new PlanRandom(Seed, 200);
            void Add(float x, float z)
            {
                float angle = rnd.Range(0, (float)Math.PI * 2), speed = rnd.Range(0.35f, 1f);
                plates.Add(new PlateSeed { X = x, Z = z, Vx = (float)Math.Cos(angle) * speed, Vz = (float)Math.Sin(angle) * speed });
            }
            foreach (var t in territories)
            {
                if (t.Type == LandType.Subcontinent && rnd.Float() < 0.5f) continue;
                // Off to one side of its continent, so one coast lies near the plate's edge and the other far from it.
                float angle = rnd.Range(0, (float)Math.PI * 2), off = t.R * rnd.Range(0.25f, 0.5f);
                Add(t.X + (float)Math.Cos(angle) * off, t.Z + (float)Math.Sin(angle) * off);
                // Some continents were two that met: their seam is a collision range inland.
                if (t.Type is LandType.Compact or LandType.Broken && rnd.Float() < 0.55f)
                    Add(t.X - (float)Math.Cos(angle) * off * 1.3f, t.Z - (float)Math.Sin(angle) * off * 1.3f);
            }
            Add(Aspect * rnd.Range(0.3f, 0.7f), 0.0f);
            Add(Aspect * rnd.Range(0.3f, 0.7f), 1.0f);
            // Ocean plates in the widest gaps.
            for (int k = 0; k < 6; k++)
            {
                float bx = 0, bz = 0, far = -1;
                for (int tries = 0; tries < 60; tries++)
                {
                    float x = rnd.Range(0, Aspect), z = rnd.Range(0.08f, 0.92f), near = 1e9f;
                    foreach (var p in plates) near = Math.Min(near, (p.X - x) * (p.X - x) + (p.Z - z) * (p.Z - z));
                    if (near > far) { far = near; bx = x; bz = z; }
                }
                Add(bx, bz);
            }
        }

        void PlacePlateFields()
        {
            int n = Rows * Cols;
            squeeze = new float[n];
            edge = new float[n];
            Parallel.For(0, Rows, j =>
            {
                float z = (j + 0.5f) / Rows;
                for (int i = 0; i < Cols; i++)
                {
                    float x = (i + 0.5f) / Rows;
                    float wx = x + 0.08f * plateNoise.Fbm(x * 3.2, z * 3.2, 5), wz = z + 0.08f * plateNoise.Fbm(x * 3.2 + 50, z * 3.2 + 50, 5);
                    float d1 = 1e9f, d2 = 1e9f;
                    int a = 0, b = 0;
                    for (int k = 0; k < plates.Count; k++)
                    {
                        float ex = wx - plates[k].X, ez = wz - plates[k].Z, d = ex * ex + ez * ez;
                        if (d < d1) { d2 = d1; b = a; d1 = d; a = k; }
                        else if (d < d2) { d2 = d; b = k; }
                    }
                    var p = plates[a]; var q = plates[b];
                    float nx = q.X - p.X, nz = q.Z - p.Z, len = (float)Math.Sqrt(nx * nx + nz * nz) + 1e-5f;
                    nx /= len; nz /= len;
                    int c = j * Cols + i;
                    plate[c] = (byte)a;
                    edge[c] = (d2 - d1) / (2 * len);
                    float closing = (p.Vx - q.Vx) * nx + (p.Vz - q.Vz) * nz;   // positive: moving toward each other
                    squeeze[c] = Math.Clamp(closing, -1, 1);
                }
            });
            // The pressure changes gradually where three plates meet.
            Blur(squeeze, Math.Max(1, Rows / 100));
            Blur(squeeze, Math.Max(1, Rows / 100));
        }

        // ---------------------------------------------------------------- islands

        void PlaceIslands()
        {
            var rnd = new PlanRandom(Seed, 300);
            var placed = new List<(float x, float z, float r)>();
            byte ocean = (byte)OceanIslandsId;

            bool Room(float x, float z, float r, float apart)
            {
                if (x < SeamWidth + r || x > Aspect - SeamWidth - r || z < 0.05f || z > 0.95f) return false;
                foreach (var p in placed)
                {
                    float dx = p.x - x, dz = p.z - z, d = (p.r + r) * 1.3f + apart;
                    if (dx * dx + dz * dz < d * d) return false;
                }
                return true;
            }
            float OffShore(float x, float z)
            {
                int i = Math.Clamp((int)(x * Rows), 0, Cols - 1), j = Math.Clamp((int)(z * Rows), 0, Rows - 1);
                return -shore[j * Cols + i] / Rows;
            }
            int CellAt(float x, float z) => Math.Clamp((int)(z * Rows), 0, Rows - 1) * Cols + Math.Clamp((int)(x * Rows), 0, Cols - 1);
            void Put(float x, float z, float r, byte id)
            {
                placed.Add((x, z, r));
                if (r * Rows < 3)
                {
                    var spec = new SmallIsland { X = x * Rows, Z = z * Rows, R = r * Rows, Owner = id };
                    int reach = 5;
                    for (int bi = ((int)spec.X - reach) >> 4; bi <= ((int)spec.X + reach) >> 4; bi++)
                        for (int bj = ((int)spec.Z - reach) >> 4; bj <= ((int)spec.Z + reach) >> 4; bj++)
                        {
                            int key = bj * 4096 + bi;
                            if (!smallIslands.TryGetValue(key, out var list)) smallIslands[key] = list = new List<SmallIsland>();
                            list.Add(spec);
                        }
                    SmallIslandCount++;
                    return;
                }
                float turn = rnd.Range(0, 3.14f), cos = (float)Math.Cos(turn), sin = (float)Math.Sin(turn), stretch = rnd.Range(1, 1.7f);
                int cells = (int)(r * Rows * 2) + 2;
                int ci = (int)(x * Rows), cj = (int)(z * Rows);
                for (int j = Math.Max(0, cj - cells); j <= Math.Min(Rows - 1, cj + cells); j++)
                    for (int i = Math.Max(0, ci - cells); i <= Math.Min(Cols - 1, ci + cells); i++)
                    {
                        float ex = (i + 0.5f) / Rows - x, ez = (j + 0.5f) / Rows - z;
                        float u = (ex * cos + ez * sin) / stretch, v = (ez * cos - ex * sin) * stretch;
                        float d = (float)Math.Sqrt(u * u + v * v) / r + 0.55f * coastA.Fbm(i / (r * Rows) * 1.3, j / (r * Rows) * 1.3, 4);
                        int c = j * Cols + i;
                        if (d < 0.95f && !land[c]) { land[c] = true; owner[c] = id; }
                    }
            }

            // Island arcs, where two ocean plates push together.
            int arcs = 0;
            for (int tries = 0; tries < 60000 && arcs < 75; tries++)
            {
                float x = rnd.Range(0, Aspect), z = rnd.Range(0.1f, 0.9f);
                int c = CellAt(x, z);
                if (edge[c] > 0.006f || squeeze[c] < 0.3f) continue;
                float r = rnd.Range(0.0014f, 0.0050f) * (0.6f + squeeze[c] * 0.6f);
                if (OffShore(x, z) < 0.018f || !Room(x, z, r, 0.004f)) continue;
                Put(x, z, r, ocean);
                arcs++;
            }
            // Hot spot chains: a line of volcanoes, each older and smaller than the last.
            int chains = 0, wanted = 5 + rnd.Int(4);
            for (int tries = 0; tries < 4000 && chains < wanted; tries++)
            {
                float x = rnd.Range(0, Aspect), z = rnd.Range(0.14f, 0.86f);
                if (OffShore(x, z) < 0.035f) continue;
                var p = plates[plate[CellAt(x, z)]];
                float len = (float)Math.Sqrt(p.Vx * p.Vx + p.Vz * p.Vz), dx = p.Vx / len, dz = p.Vz / len, bend = rnd.Range(-0.12f, 0.12f), r = rnd.Range(0.0045f, 0.0075f);
                int made = 0, length = 5 + rnd.Int(5);
                for (int k = 0; k < length; k++)
                {
                    if (OffShore(x, z) > 0.012f && Room(x, z, r, 0.002f)) { Put(x, z, r, ocean); made++; }
                    float step = 0.011f + r * 1.6f;
                    x += dx * step + rnd.Range(-0.003f, 0.003f); z += dz * step + rnd.Range(-0.003f, 0.003f);
                    (dx, dz) = (dx - dz * bend, dz + dx * bend);
                    r = Math.Max(0.0012f, r * rnd.Range(0.68f, 0.92f));
                }
                if (made > 2) chains++;
            }
            // Islands on the shelf: a few large ones, like Britain, and many small ones.
            int large = 0, largeWanted = 3 + rnd.Int(3), near = 0;
            for (int tries = 0; tries < 40000 && (large < largeWanted || near < 70); tries++)
            {
                float x = rnd.Range(0, Aspect), z = rnd.Range(0.1f, 0.9f), off = OffShore(x, z);
                bool big = large < largeWanted;
                float r = big ? rnd.Range(0.013f, 0.022f) : rnd.Range(0.0011f, 0.0045f);
                if (off < r * 1.7f + 0.004f || off > r * 2.2f + 0.016f || !Room(x, z, r, big ? 0.01f : 0.006f)) continue;
                int c = CellAt(x, z);
                // Not in the middle of a sea between two continents, or it would close up again.
                if (drifting && Roomy && lane[c] < r * 1.5f + (big ? 0.018f : 0.010f)) continue;
                byte id = owner[c];
                if (big && territories.Count >= id && territories[id - 1].Type == LandType.Archipelago) continue;
                Put(x, z, r, id);
                if (big) large++; else near++;
            }
            // Icy islands around the polar land.
            for (int tries = 0, polar = 0; tries < 8000 && polar < 14; tries++)
            {
                float x = rnd.Range(0, Aspect), z = rnd.Range(0.05f, 0.2f), r = rnd.Range(0.0013f, 0.0060f);
                if (rnd.Float() < 0.5f) z = 1 - z;
                float off = OffShore(x, z);
                if (off < r * 1.6f + 0.003f || off > 0.03f || !Room(x, z, r, 0.01f)) continue;
                Put(x, z, r, ocean);
                polar++;
            }
        }

        // ---------------------------------------------------------------- ranges

        const float MountainShareTarget = 0.25f;

        void BuildRanges()
        {
            int n = Rows * Cols;
            var raw = new float[n];
            Parallel.For(0, Rows, j =>
            {
                float z = (j + 0.5f) / Rows;
                for (int i = 0; i < Cols; i++)
                {
                    int c = j * Cols + i;
                    float x = (i + 0.5f) / Rows, e = edge[c], s = squeeze[c], dist = shore[c] / Rows;
                    if (s < 0)
                    {
                        float open = -s * (1 - Smooth(0.004f, 0.016f, e));
                        if (land[c]) rift[c] = -s * (1 - Smooth(0.003f, 0.009f, e)); else ridge[c] = open;
                    }
                    else if (!land[c]) ridge[c] = -0.8f * s * (1 - Smooth(0.003f, 0.010f, e));   // trench
                    if (!land[c]) continue;

                    float near = 1 - Smooth(0.03f, 0.13f, e);
                    float along = 0.7f + 0.5f * rangeMask.Fbm(x * 9, z * 9, 3);
                    // A chain along the coast that faces the closing plate edge.
                    float coastal = Math.Max(0, s) * near * Smooth(0.001f, 0.010f, dist) * (1 - Smooth(0.022f, 0.050f, dist)) * along * 1.5f;
                    // Where two pieces of continent meet.
                    float collision = Math.Max(0, s) * (1 - Smooth(0.008f, 0.040f, e)) * Smooth(0.0f, 0.012f, dist) * along * 1.6f;
                    // Old, worn ranges and a few that follow no rule.
                    // Old ranges are older than the rifts, so on a drifted planet they go on across the ocean.
                    float crest = drifting ? rangeA.Ridged(oldX[c] * 3.1, oldZ[c] * 3.1, 3) : rangeA.Ridged(x * 3.1, z * 3.1, 3), crest2 = rangeB.Ridged(x * 6.3, z * 6.3, 3);
                    float old = Smooth(0.62f, 0.92f, crest) * Smooth(-0.15f, 0.35f, rangeMask.Fbm(x * 2.1 + 9, z * 2.1, 2)) * 0.75f;
                    float random = Smooth(0.66f, 0.95f, crest2) * Smooth(0.0f, 0.45f, rangeMask.Fbm(x * 3.3 - 20, z * 3.3, 2)) * 0.6f;
                    float young = Math.Max(coastal, collision), worn = Math.Max(old, random);
                    rangeAge[c] = Smooth(-0.25f, 0.25f, worn + 0.02f - young);
                    float m = Math.Max(young, worn);
                    // A weak base keeps the ranking meaningful where a landmass has no range at all.
                    // Valleys and passes inside the ranges.
                    m *= 0.62f + 0.55f * rangeB.Ridged(x * 17, z * 17, 3);
                    raw[c] = m + 0.18f * crest * (0.5f + 0.5f * Smooth(0, 0.02f, dist)) + 0.08f * rangeB.Fbm(x * 24, z * 24, 3);
                }
            });

            // Rank each landmass on its own, so every one gets its quarter of mountains.
            var lists = new List<float>[256];
            for (int c = 0; c < n; c++) if (land[c]) (lists[owner[c]] ??= new List<float>()).Add(raw[c]);
            var low = new float[256]; var mid = new float[256]; var high = new float[256];
            Parallel.For(0, 256, k =>
            {
                var l = lists[k];
                if (l == null) return;
                l.Sort();
                low[k] = l[(int)(l.Count * (1 - MountainShareTarget * 1.9f))];
                mid[k] = l[(int)(l.Count * (1 - MountainShareTarget))];
                high[k] = l[Math.Min(l.Count - 1, (int)(l.Count * 0.985f))];
            });
            for (int c = 0; c < n; c++)
            {
                if (!land[c]) continue;
                int k = owner[c];
                float v = raw[c];
                mountain[c] = v < mid[k] ? 0.5f * Clamp01((v - low[k]) / Math.Max(1e-5f, mid[k] - low[k])) : 0.5f + 0.5f * Clamp01((v - mid[k]) / Math.Max(1e-5f, high[k] - mid[k]));
            }
        }
    }
}

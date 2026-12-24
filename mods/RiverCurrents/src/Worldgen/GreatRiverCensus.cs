using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Vintagestory.API.Server;
using OverhaulCore.Planet;
using OverhaulCore.Routing;

namespace RiverCurrents.Worldgen
{
    /// <summary>
    /// <c>/rivergen continents</c>: how many great rivers each landmass of a World Layout planet gets, worked out from the
    /// river plan alone (no chunks), and a PNG of one landmass's rivers by width. Runs on a background thread.
    /// Needs Overhaul Core 0.4 or newer (planet data); kept in its own class so older Cores still load the mod.
    /// </summary>
    public static class GreatRiverCensus
    {
        const int Core = 128;   // sampled square, in nodes (about 8 km)

        public static string Run(ICoreServerAPI sapi, RiverWorldgen gen, int only, int mapOf, int perMass = 3)
        {
            var planet = sapi.ModLoader.GetModSystem<PlanetSystem>()?.Planet;
            if (planet == null || !planet.IsPlanned) return "No planned planet (World Layout not installed or not ready).";
            var planner = gen.Planner;
            var lines = new List<string>();
            int g = RiverPlanner.Grid;
            var masses = planet.Landmasses.Where(m => only < 0 || m.Id == only).OrderByDescending(m => m.Area).ToList();
            lines.Add(string.Format("Planet {0} x {1}: {2} landmasses. Great = 48+ wide, huge = 64+ (GreatRiverDischarge {3}, MaxRiverWidth {4}).",
                planet.SizeX, planet.SizeZ, planet.Landmasses.Length, RiverRules.Config.GreatRiverDischarge, RiverRules.Config.MaxRiverWidth));
            var prepare = typeof(RiverPlanner).GetMethod("Prepare", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            foreach (var m in masses)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                // Sample a few squares of the landmass, count great river systems that end in each, and scale by area.
                // (A spring only counts for MaxNodes nodes downstream, so river size is set within that reach: the count
                // grows with land area.)
                int samples = m.Area > 4e9 ? perMass : Math.Max(1, perMass / 2);
                var rand = new Random(m.Id * 7919 + 17);
                double rad = Math.Sqrt(m.Area) * 0.6;
                long coreLand = 0, nodesMade = 0;
                int big = 0, great = 0, huge = 0, maxFlow = 0, done = 0;
                for (int k = 0; k < samples; k++)
                {
                    int px = 0, pz = 0; bool found = false;
                    for (int t = 0; t < 400 && !found; t++)
                    {
                        px = (int)(m.X + (rand.NextDouble() * 2 - 1) * rad); pz = (int)(m.Z + (rand.NextDouble() * 2 - 1) * rad);
                        if (px < 0 || pz < 0 || px >= planet.SizeX || pz >= planet.SizeZ) continue;
                        found = planet.At(px, pz).Landmass == m.Id;
                    }
                    if (!found) continue;
                    done++;
                    int ci = px / g, cj = pz / g;
                    int i0 = ci - Core / 2, j0 = cj - Core / 2, i1 = i0 + Core - 1, j1 = j0 + Core - 1;
                    var flow = new Dictionary<long, int>(PlaceKeys.Comparer);
                    var next = new Dictionary<long, long>(PlaceKeys.Comparer);
                    int margin = RiverPlanner.MaxNodes;
                    lock (planner)
                    {
                        prepare?.Invoke(planner, new object[] { i0 - margin, j0 - margin, i1 + margin, j1 + margin });
                        for (int i = i0 - margin; i <= i1 + margin; i++)
                            for (int j = j0 - margin; j <= j1 + margin; j++)
                            {
                                if (i < 0 || j < 0) continue;
                                var s = planner.Node(i, j);
                                nodesMade++;
                                if (!s.Spring) continue;
                                var cur = s;
                                for (int step = 0; step < RiverPlanner.MaxNodes && !cur.Sea; step++)
                                {
                                    long nk = planner.NextOf(cur);
                                    if (nk == long.MinValue) break;
                                    long key = RiverPlanner.Key(cur.I, cur.J);
                                    flow[key] = flow.TryGetValue(key, out int q) ? q + 1 : 1;
                                    next[key] = nk;
                                    cur = planner.NodeByKey(nk);
                                }
                            }
                    }
                    for (int i = i0; i <= i1; i++)
                        for (int j = j0; j <= j1; j++)
                            if (planet.At(i * g + 32, j * g + 32).Landmass == m.Id) coreLand++;
                    bool InCore(long key) { int a = (int)(key >> 32), b = (int)(key & 0xffffffff); return a >= i0 && a <= i1 && b >= j0 && b <= j1; }
                    int Systems(float minWidth)
                    {
                        var ends = new HashSet<long>();
                        foreach (var kv in flow)
                        {
                            if (RiverShape.Width(kv.Value) < minWidth) continue;
                            long key = kv.Key;
                            for (int step = 0; step < 400; step++)
                            {
                                if (!next.TryGetValue(key, out long nk) || !flow.TryGetValue(nk, out int q) || RiverShape.Width(q) < minWidth) break;
                                key = nk;
                            }
                            if (InCore(key)) ends.Add(key);
                        }
                        return ends.Count;
                    }
                    big += Systems(24); great += Systems(48); huge += Systems(64);
                    foreach (var kv in flow) if (InCore(kv.Key)) maxFlow = Math.Max(maxFlow, kv.Value);
                    if (m.Id == mapOf && k == 0) lines.Add(Map(sapi, planet, m, ci, cj, Core / 2 + 8, flow, next));
                }
                double sampledArea = coreLand * (double)g * g;
                double scale = sampledArea > 0 ? m.Area / sampledArea : 0;
                lines.Add(string.Format("Landmass {0} ({1}, {2:0} thousand km2, about {3:0} km across): {4} squares of {5:0} km sampled ({6:0} km2 of its land). Found there: rivers 24+ wide {7}, great 48+ {8}, huge 64+ {9}, largest flow {10}. Estimate for the whole landmass: 24+ {11:0}, 48+ {12:0}, 64+ {13:0}. {14} nodes, {15} s.",
                    m.Id, m.Type, m.Area / 1e9, Math.Sqrt(m.Area) / 1000, done, Core * g / 1000.0, sampledArea / 1e6, big, great, huge, maxFlow,
                    big * scale, great * scale, huge * scale, nodesMade, watch.ElapsedMilliseconds / 1000));
                sapi.Logger.Notification("[rivercurrents] census: " + lines[lines.Count - 1]);
            }
            string text = string.Join("\n", lines);
            sapi.Logger.Notification("[rivercurrents] /rivergen continents\n" + text);
            return text;
        }

        static string Map(ICoreServerAPI sapi, IPlanet planet, Landmass m, int ci, int cj, int r, Dictionary<long, int> flow, Dictionary<long, long> next)
        {
            int g = RiverPlanner.Grid;
            const int px = 2;   // pixels per node (32 blocks a pixel)
            int size = (2 * r + 1) * px;
            
            var rgb = new byte[size * size * 3];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    double bx = (ci - r) * g + (x + 0.5) * g / px, bz = (cj - r) * g + (y + 0.5) * g / px;
                    var spot = bx < 0 || bz < 0 || bx >= planet.SizeX || bz >= planet.SizeZ ? default : planet.At(bx, bz);
                    byte cr, cg, cb;
                    if (!spot.IsLand) { cr = 28; cg = 52; cb = 86; }
                    else if (spot.Landmass != m.Id) { cr = 120; cg = 120; cb = 110; }
                    else { float t = Math.Min(1f, spot.Mountain); cr = (byte)(96 + 70 * t); cg = (byte)(138 - 20 * t); cb = (byte)(78 + 40 * t); }
                    int o = (y * size + x) * 3; rgb[o] = cr; rgb[o + 1] = cg; rgb[o + 2] = cb;
                }
            void Dot(double bx, double bz, int rad, byte cr, byte cg, byte cb)
            {
                int x0 = (int)((bx / g - (ci - r)) * px), y0 = (int)((bz / g - (cj - r)) * px);
                for (int dy = -rad; dy <= rad; dy++)
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        int x = x0 + dx, y = y0 + dy;
                        if (x < 0 || y < 0 || x >= size || y >= size) continue;
                        int o = (y * size + x) * 3; rgb[o] = cr; rgb[o + 1] = cg; rgb[o + 2] = cb;
                    }
            }
            // Draw small rivers first so great ones end up on top.
            foreach (var kv in flow.OrderBy(k => k.Value))
            {
                if (!next.TryGetValue(kv.Key, out long nk)) continue;
                float w = RiverShape.Width(kv.Value);
                if (w < 4) continue;
                int ai = (int)(kv.Key >> 32), aj = (int)(kv.Key & 0xffffffff), bi = (int)(nk >> 32), bj = (int)(nk & 0xffffffff);
                byte cr, cg, cb; int rad;
                if (w >= 64) { cr = 255; cg = 40; cb = 40; rad = 2; }
                else if (w >= 48) { cr = 255; cg = 160; cb = 0; rad = 2; }
                else if (w >= 24) { cr = 120; cg = 200; cb = 255; rad = 1; }
                else { cr = 50; cg = 110; cb = 200; rad = 0; }
                for (int s = 0; s <= 8; s++)
                {
                    double t = s / 8.0;
                    double ax = ai * g + 32, az = aj * g + 32, bx2 = bi * g + 32, bz2 = bj * g + 32;
                    Dot(ax + (bx2 - ax) * t, az + (bz2 - az) * t, rad, cr, cg, cb);
                }
            }
            string dir = sapi.GetOrCreateDataPath("RiverCurrents");
            string file = Path.Combine(dir, "landmass-" + m.Id + "-" + ci + "-" + cj + ".png");
            File.WriteAllBytes(file, WorldgenCommands.Png(size, size, rgb));
            return "Map of landmass " + m.Id + " (red 64+, orange 48+, light blue 24+, blue 4+; 32 blocks a pixel): " + file;
        }
    }
}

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
    /// <c>/rivergen continents [landmass] [map]</c>: the great rivers Overhaul Core (0.7+) planned on each landmass of a World
    /// Layout planet, and a PNG of one landmass with its great rivers. Kept in its own class so older Cores still load the mod.
    /// </summary>
    public static class GreatRiverCensus
    {
        public static string Run(ICoreServerAPI sapi, RiverWorldgen gen, int only, int mapOf)
        {
            var planet = sapi.ModLoader.GetModSystem<PlanetSystem>()?.Planet;
            if (planet == null || !planet.IsPlanned) return Log(sapi, "No planned planet (World Layout not installed or not ready).");
            var great = gen.Planner.Great;
            if (great == null) return Log(sapi, "This world has no great river plan (Overhaul Core 0.7+, World Layout and a world made with them).");
            var lines = new List<string>
            {
                string.Format("Planet {0} x {1}: {2} landmasses, {3} great rivers.", planet.SizeX, planet.SizeZ, planet.Landmasses.Length, great.Rivers.Count)
            };
            foreach (var m in planet.Landmasses.Where(m => only < 0 || m.Id == only).OrderByDescending(m => m.Area))
            {
                var rivers = great.Rivers.Where(r => r.Landmass == m.Id).ToList();
                lines.Add(string.Format("Landmass {0} ({1}, {2:0} thousand km2, mainland {3:0}): {4} great rivers{5}",
                    m.Id, m.Type, m.Area / 1e9, m.MainlandArea / 1e9, rivers.Count,
                    rivers.Count == 0 ? "." : ": " + string.Join("; ", rivers.Select(r => string.Format("{0:0.0} km long, source ={1} ={2}, mouth ={3} ={4}", r.Length / 1000.0, r.SourceX, r.SourceZ, r.MouthX, r.MouthZ)))));
                if (m.Id == mapOf) lines.Add(Map(sapi, planet, great, m, rivers));
            }
            return Log(sapi, string.Join("\n", lines));
        }

        static string Log(ICoreServerAPI sapi, string text)
        {
            sapi.Logger.Notification("[rivercurrents] /rivergen continents\n" + text);
            return text;
        }

        static string Map(ICoreServerAPI sapi, IPlanet planet, GreatRivers great, Landmass m, List<GreatRivers.River> rivers)
        {
            // The landmass's bounds, from a coarse scan round its middle.
            int step = 256, reach = (int)(Math.Sqrt(m.Area) * 1.2);
            int x0 = int.MaxValue, z0 = int.MaxValue, x1 = int.MinValue, z1 = int.MinValue;
            for (int x = Math.Max(0, m.X - reach); x < Math.Min(planet.SizeX, m.X + reach); x += step)
                for (int z = Math.Max(0, m.Z - reach); z < Math.Min(planet.SizeZ, m.Z + reach); z += step)
                    if (planet.At(x, z).Landmass == m.Id) { x0 = Math.Min(x0, x); z0 = Math.Min(z0, z); x1 = Math.Max(x1, x); z1 = Math.Max(z1, z); }
            if (x0 > x1) return "Map skipped: no land found.";
            x0 -= 4000; z0 -= 4000; x1 += 4000; z1 += 4000;
            int bpp = Math.Max(64, Math.Max(x1 - x0, z1 - z0) / 1400);
            int w = (x1 - x0) / bpp + 1, h = (z1 - z0) / bpp + 1;
            var rgb = new byte[w * h * 3];
            System.Threading.Tasks.Parallel.For(0, h, y =>
            {
                for (int x = 0; x < w; x++)
                {
                    double bx = x0 + (x + 0.5) * bpp, bz = z0 + (y + 0.5) * bpp;
                    var spot = bx < 0 || bz < 0 || bx >= planet.SizeX || bz >= planet.SizeZ ? default : planet.At(bx, bz);
                    byte cr, cg, cb;
                    if (!spot.IsLand) { cr = 28; cg = 52; cb = 86; }
                    else if (spot.Landmass != m.Id) { cr = 120; cg = 120; cb = 110; }
                    else { float t = Math.Min(1f, spot.Mountain); cr = (byte)(96 + 80 * t); cg = (byte)(140 - 25 * t); cb = (byte)(78 + 45 * t); }
                    int o = (y * w + x) * 3; rgb[o] = cr; rgb[o + 1] = cg; rgb[o + 2] = cb;
                }
            });
            void Dot(double bx, double bz, int rad)
            {
                int cx = (int)((bx - x0) / bpp), cy = (int)((bz - z0) / bpp);
                for (int dy = -rad; dy <= rad; dy++)
                    for (int dx = -rad; dx <= rad; dx++)
                    {
                        int x = cx + dx, y = cy + dy;
                        if (x < 0 || y < 0 || x >= w || y >= h) continue;
                        int o = (y * w + x) * 3; rgb[o] = 40; rgb[o + 1] = 150; rgb[o + 2] = 255;
                    }
            }
            int g = RiverPlanner.Grid;
            foreach (var r in rivers)
            {
                // Follow the course node by node from its source; a straight line if the source node can't be found.
                long key = RiverPlanner.Key(r.SourceX / g, r.SourceZ / g);
                int px = r.SourceX, pz = r.SourceZ, guard = 0;
                bool drawn = false;
                while (great.TryGet(key, out var c) && guard++ < 5000)
                {
                    int rad = c.Size > 0.6f ? 2 : 1;
                    for (int s = 0; s <= 8; s++) Dot(px + (c.X - px) * s / 8.0, pz + (c.Z - pz) * s / 8.0, rad);
                    px = c.X; pz = c.Z; drawn = true;
                    if (c.Next == c.Mouth || c.Next == key) break;
                    key = c.Next;
                }
                if (!drawn) for (int s = 0; s <= 200; s++) Dot(r.SourceX + (r.MouthX - r.SourceX) * s / 200.0, r.SourceZ + (r.MouthZ - r.SourceZ) * s / 200.0, 1);
            }
            string file = Path.Combine(sapi.GetOrCreateDataPath("RiverCurrents"), "landmass-" + m.Id + "-great-rivers.png");
            File.WriteAllBytes(file, WorldgenCommands.Png(w, h, rgb));
            return string.Format("Map of landmass {0} ({1} blocks a pixel; great rivers light blue, mountains reddish): {2}", m.Id, bpp, file);
        }
    }
}

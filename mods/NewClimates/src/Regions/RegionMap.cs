using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using OverhaulCore.Routing;
using Vintagestory.API.MathTools;

namespace NewClimates.Regions
{
    /// <summary>
    /// Which climate lies where. The world is split into irregular cells; each cell looks at the land and climate at its
    /// middle and becomes one of the climates that fit, or stays as the game makes it. It depends only on the seed and
    /// the terrain planner, so every chunk agrees.
    /// </summary>
    public class RegionMap
    {
        /// <summary>Over this many blocks a region fades in from its border.</summary>
        public const float Border = 70;

        public class Cell
        {
            public int I, J;
            public float X, Z;
            public ClimateDef Def;
            /// <summary>Average ground (or sea bed) height and how much it varies.</summary>
            public float Base, Relief, SeaShare, Temperature, Rain;
        }

        public struct Hit
        {
            public Cell Cell;
            /// <summary>0 at the border, 1 well inside.</summary>
            public float Strength;
            public ClimateDef Def => Strength > 0 ? Cell?.Def : null;
        }

        readonly TerrainEstimate terrain;
        readonly NewClimatesConfig layout;
        readonly ClimateDef[] defs;
        readonly long seed;
        readonly double spawnX, spawnZ;
        readonly int size, mapX, mapZ;
        readonly SimplexNoise warpX, warpZ;
        readonly ConcurrentDictionary<long, Cell> cells = new ConcurrentDictionary<long, Cell>();

        public RegionMap(TerrainEstimate terrain, NewClimatesConfig layout, IEnumerable<ClimateDef> defs, long seed, int mapX, int mapZ)
        {
            this.terrain = terrain;
            this.layout = layout;
            this.seed = seed;
            this.mapX = mapX;
            this.mapZ = mapZ;
            this.defs = defs.OrderBy(d => d.Code, StringComparer.Ordinal).ToArray();
            size = Math.Max(400, layout.RegionSize);
            spawnX = mapX / 2.0;
            spawnZ = mapZ / 2.0;
            warpX = new SimplexNoise(new[] { 100.0, 40, 12 }, new[] { 1 / 520.0, 1 / 170.0, 1 / 50.0 }, seed + 71101);
            warpZ = new SimplexNoise(new[] { 100.0, 40, 12 }, new[] { 1 / 520.0, 1 / 170.0, 1 / 50.0 }, seed + 71102);
        }

        public IReadOnlyList<ClimateDef> Climates => defs;
        public int Size => size;

        public Cell CellAt(int i, int j)
        {
            long key = RiverPlanner.Key(i, j);
            return cells.TryGetValue(key, out var c) ? c : cells.GetOrAdd(key, Make(i, j));
        }

        public Hit At(double x, double z)
        {
            double wx = x + warpX.Noise(x, z), wz = z + warpZ.Noise(x, z);
            int ci = (int)Math.Floor(wx / size), cj = (int)Math.Floor(wz / size);
            Cell best = null;
            double bestSq = double.MaxValue;
            for (int i = ci - 1; i <= ci + 1; i++)
                for (int j = cj - 1; j <= cj + 1; j++)
                {
                    Centre(i, j, out float x1, out float z1);
                    double d = (x1 - wx) * (x1 - wx) + (z1 - wz) * (z1 - wz);
                    if (d < bestSq) { bestSq = d; best = CellAt(i, j); }
                }
            if (best.Def == null) return new Hit { Cell = best };

            // Distance to the border with the nearest cell of another climate; neighbours of the same climate join up.
            double edge = double.MaxValue;
            for (int i = best.I - 2; i <= best.I + 2; i++)
                for (int j = best.J - 2; j <= best.J + 2; j++)
                {
                    if (i == best.I && j == best.J) continue;
                    Centre(i, j, out float x1, out float z1);
                    double d = (x1 - wx) * (x1 - wx) + (z1 - wz) * (z1 - wz);
                    double toBorder = (d - bestSq) / (2 * Math.Sqrt((x1 - best.X) * (x1 - best.X) + (z1 - best.Z) * (z1 - best.Z)));
                    if (toBorder < edge && CellAt(i, j).Def != best.Def) edge = toBorder;
                }
            return new Hit { Cell = best, Strength = Smooth(0, Border, (float)edge) };
        }

        void Centre(int i, int j, out float x, out float z)
        {
            x = (i + 0.2f + 0.6f * Hash(i, j, 1)) * size;
            z = (j + 0.2f + 0.6f * Hash(i, j, 2)) * size;
        }

        Cell Make(int i, int j)
        {
            var c = new Cell { I = i, J = j };
            Centre(i, j, out c.X, out c.Z);
            if (c.X < size || c.Z < size || c.X > mapX - size || c.Z > mapZ - size) return c;

            float sum = 0, sumSq = 0;
            int n = 0, sea = 0;
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                {
                    int x = (int)(c.X + a * size * 0.27f), z = (int)(c.Z + b * size * 0.27f);
                    float h = terrain.Height(x, z);
                    if (terrain.IsSea(x, z, h)) sea++;
                    sum += h; sumSq += h * h; n++;
                }
            c.Base = sum / n;
            c.Relief = (float)Math.Sqrt(Math.Max(0, sumSq / n - c.Base * c.Base));
            c.SeaShare = sea / (float)n;
            c.Temperature = terrain.Temperature(c.X, c.Z);
            c.Rain = terrain.Rain(c.X, c.Z) / 255f;

            double fromSpawn = Math.Sqrt((c.X - spawnX) * (c.X - spawnX) + (c.Z - spawnZ) * (c.Z - spawnZ)) - size * 0.7;
            if (fromSpawn < layout.SpawnDistance) return c;

            double roll = Hash(i, j, 3);
            var groups = new[] { (ClimateGroup.Evil, layout.EvilShare), (ClimateGroup.Strange, layout.StrangeShare), (ClimateGroup.Earthly, layout.EarthlyShare) };
            foreach (var (group, share) in groups)
            {
                roll -= share;
                if (roll >= 0) continue;
                if (group != ClimateGroup.Earthly && fromSpawn < layout.StrangeSpawnDistance) return c;
                c.Def = Pick(c, group, Hash(i, j, 4));
                return c;
            }
            return c;
        }

        ClimateDef Pick(Cell c, ClimateGroup group, float roll)
        {
            var fits = defs.Where(d => d.Group == group && Fits(d, c)).ToList();
            float left = roll * fits.Sum(d => d.Weight);
            foreach (var d in fits) if ((left -= d.Weight) < 0) return d;
            return fits.LastOrDefault();
        }

        public bool Fits(ClimateDef d, Cell c)
        {
            var w = d.Where;
            float height = c.Base - terrain.SeaLevel;
            return c.Temperature >= w.MinTemp && c.Temperature <= w.MaxTemp && c.Rain >= w.MinRain && c.Rain <= w.MaxRain
                && height >= w.MinHeight && height <= w.MaxHeight && c.Relief <= w.MaxRelief && c.SeaShare >= w.MinSea && c.SeaShare <= w.MaxSea;
        }

        /// <summary>The nearest region of a climate, searching outward cell by cell.</summary>
        public Cell Find(string code, double x, double z, int maxCells = 40)
        {
            int ci = (int)(x / size), cj = (int)(z / size);
            for (int r = 0; r <= maxCells; r++)
            {
                Cell best = null;
                double bestSq = double.MaxValue;
                for (int i = ci - r; i <= ci + r; i++)
                    for (int j = cj - r; j <= cj + r; j++)
                    {
                        if (Math.Max(Math.Abs(i - ci), Math.Abs(j - cj)) != r) continue;
                        var c = CellAt(i, j);
                        if (c.Def?.Code != code) continue;
                        double d = (c.X - x) * (c.X - x) + (c.Z - z) * (c.Z - z);
                        if (d < bestSq) { bestSq = d; best = c; }
                    }
                if (best != null) return best;
            }
            return null;
        }

        /// <summary>0 to 1, the same for every caller.</summary>
        public float Hash(int i, int j, int salt)
        {
            ulong h = (ulong)seed * 0x9E3779B97F4A7C15UL + (uint)i * 0xC2B2AE3D27D4EB4FUL + (uint)j * 0x165667B19E3779F9UL + (uint)salt * 0x27D4EB2F165667C5UL;
            h ^= h >> 33; h *= 0xff51afd7ed558ccdUL;
            h ^= h >> 33; h *= 0xc4ceb9fe1a85ec53UL;
            h ^= h >> 33;
            return (h & 0xffffff) / (float)0x1000000;
        }

        public static float Smooth(float a, float b, float v)
        {
            float t = GameMath.Clamp((v - a) / (b - a), 0, 1);
            return t * t * (3 - 2 * t);
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using OverhaulCore.Routing;
using Vintagestory.API.MathTools;

namespace NewClimates.Regions
{
    public enum LandmarkKind { Volcano, Crater, GiantTree }

    public enum VolcanoTop { Lava, Plug, Lake }

    /// <summary>One volcano, impact crater or lone giant tree.</summary>
    public class Landmark
    {
        public LandmarkKind Kind;
        public VolcanoTop Top;
        public float X, Z, Radius, Height, Ground;
        public float CraterRadius;
        /// <summary>Top solid block of the crater floor, and the top of what fills it.</summary>
        public int Floor, Fill;
        public int Seed;

        /// <summary>Distance from the middle, bent so slopes get ribs and gullies instead of a perfect circle.</summary>
        public float Distance(double x, double z, SimplexNoise bend)
        {
            double dx = x + 0.5 - X, dz = z + 0.5 - Z, d = Math.Sqrt(dx * dx + dz * dz);
            if (d < 1) return (float)d;
            double n = bend.Noise(X + dx / d * 40, Z + dz / d * 40 + Seed % 1000) * 0.10 + bend.Noise(x, z) * 0.05;
            return (float)(d * (1 + n * Math.Min(1, d / CraterRadius)));
        }
    }

    /// <summary>Where landmarks stand: lone ones anywhere on a coarse grid, and many in regions that ask for them.</summary>
    public class LandmarkMap
    {
        const int LoneSpacing = 3200;
        public const int MaxRadius = 260;

        readonly RegionMap regions;
        readonly TerrainEstimate terrain;
        readonly RiverDistance rivers;
        readonly NewClimatesConfig layout;
        readonly double spawnX, spawnZ;
        readonly int mapSizeY;
        readonly Func<double, double, bool> blocked;
        readonly ConcurrentDictionary<(int, int, int), Landmark> cache = new ConcurrentDictionary<(int, int, int), Landmark>();

        /// <param name="blocked">True close to a story location.</param>
        public LandmarkMap(RegionMap regions, TerrainEstimate terrain, RiverDistance rivers, NewClimatesConfig layout, int mapX, int mapZ, int mapSizeY, Func<double, double, bool> blocked)
        {
            this.regions = regions;
            this.terrain = terrain;
            this.rivers = rivers;
            this.layout = layout;
            this.mapSizeY = mapSizeY;
            this.blocked = blocked;
            spawnX = mapX / 2.0;
            spawnZ = mapZ / 2.0;
        }

        /// <summary>Every landmark that may touch this area.</summary>
        public List<Landmark> Near(double x0, double z0, double x1, double z1)
        {
            var list = new List<Landmark>();
            Collect(list, 0, LoneSpacing, x0, z0, x1, z1);
            foreach (var def in regions.Climates)
                if (def.Landmark != null) Collect(list, def.Code.GetHashCodeStable(), def.Landmark.Spacing, x0, z0, x1, z1, def);
            return list;
        }

        /// <summary>The nearest lone landmark of a kind, searching outward so that no more land than needed is planned.</summary>
        public Landmark FindLone(LandmarkKind kind, double x, double z, int maxRing = 5)
        {
            int ci = (int)Math.Floor(x / LoneSpacing), cj = (int)Math.Floor(z / LoneSpacing);
            Landmark best = null;
            double bestSq = double.MaxValue;
            for (int r = 0; r <= maxRing && best == null; r++)
                for (int i = ci - r; i <= ci + r; i++)
                    for (int j = cj - r; j <= cj + r; j++)
                    {
                        if (Math.Max(Math.Abs(i - ci), Math.Abs(j - cj)) != r) continue;
                        var l = cache.GetOrAdd((0, i, j), _ => MakeLone(i, j));
                        if (l == null || l.Kind != kind) continue;
                        double d = (l.X - x) * (l.X - x) + (l.Z - z) * (l.Z - z);
                        if (d < bestSq) { bestSq = d; best = l; }
                    }
            return best;
        }

        void Collect(List<Landmark> list, int layer, int spacing, double x0, double z0, double x1, double z1, ClimateDef def = null)
        {
            int i0 = (int)Math.Floor((x0 - MaxRadius * 1.3) / spacing), i1 = (int)Math.Floor((x1 + MaxRadius * 1.3) / spacing);
            int j0 = (int)Math.Floor((z0 - MaxRadius * 1.3) / spacing), j1 = (int)Math.Floor((z1 + MaxRadius * 1.3) / spacing);
            for (int i = i0; i <= i1; i++)
                for (int j = j0; j <= j1; j++)
                {
                    var l = cache.GetOrAdd((layer, i, j), _ => def == null ? MakeLone(i, j) : MakeInRegion(def, layer, i, j));
                    if (l == null) continue;
                    float reach = l.Radius * 1.3f;
                    if (l.X + reach < x0 || l.X - reach > x1 || l.Z + reach < z0 || l.Z - reach > z1) continue;
                    list.Add(l);
                }
        }

        Landmark MakeInRegion(ClimateDef def, int layer, int i, int j)
        {
            var ld = def.Landmark;
            int salt = layer & 0xffff;
            if (regions.Hash(i, j, salt + 11) >= ld.Chance) return null;
            float x = (i + 0.25f + 0.5f * regions.Hash(i, j, salt + 12)) * ld.Spacing, z = (j + 0.25f + 0.5f * regions.Hash(i, j, salt + 13)) * ld.Spacing;
            var hit = regions.At(x, z);
            if (hit.Def != def || hit.Strength < 0.6f) return null;
            var kind = ld.Type == "crater" ? LandmarkKind.Crater : LandmarkKind.Volcano;
            float size = regions.Hash(i, j, salt + 14);
            size *= size;   // mostly small ones
            return Finish(kind, x, z, GameMath.Lerp(ld.Radius[0], ld.Radius[1], size), GameMath.Lerp(ld.Height[0], ld.Height[1], size), i, j, salt);
        }

        Landmark MakeLone(int i, int j)
        {
            float roll = regions.Hash(i, j, 21) / Math.Max(0.0001f, layout.LandmarkChance);
            if (roll >= 0.6f) return null;
            float x = (i + 0.15f + 0.7f * regions.Hash(i, j, 22)) * LoneSpacing, z = (j + 0.15f + 0.7f * regions.Hash(i, j, 23)) * LoneSpacing;
            double fromSpawn = Math.Sqrt((x - spawnX) * (x - spawnX) + (z - spawnZ) * (z - spawnZ));
            if (fromSpawn < layout.SpawnDistance + 200 || regions.At(x, z).Def != null) return null;
            float size = regions.Hash(i, j, 24);
            if (roll < 0.2f) return Finish(LandmarkKind.Volcano, x, z, 150 + 90 * size, 60 + 40 * size, i, j, 0);
            if (roll < 0.35f) return Finish(LandmarkKind.Crater, x, z, 40 + 50 * size, 14 + 10 * size, i, j, 0);
            // Giant trees need soil and mild weather.
            if (terrain.Temperature(x, z) < 2 || terrain.Rain(x, z) < 90) return null;
            return Finish(LandmarkKind.GiantTree, x, z, 24, 50, i, j, 0);
        }

        Landmark Finish(LandmarkKind kind, float x, float z, float radius, float height, int i, int j, int salt)
        {
            int sea = terrain.SeaLevel;
            if (kind != LandmarkKind.GiantTree) { radius = Math.Min(MaxRadius, radius * mapSizeY / 256f); height *= mapSizeY / 256f; }
            float sum = 0, min = float.MaxValue, max = 0;
            for (int k = 0; k < 9; k++)
            {
                double a = k * Math.PI / 4, r = k == 8 ? 0 : radius * 0.5;
                int px = (int)(x + Math.Cos(a) * r), pz = (int)(z + Math.Sin(a) * r);
                float h = terrain.Height(px, pz);
                if (terrain.IsSea(px, pz, h)) return null;
                sum += h; min = Math.Min(min, h); max = Math.Max(max, h);
            }
            float ground = Math.Max(sea + 2, sum / 9);
            if (kind != LandmarkKind.GiantTree && max - min > height * 0.8f) return null;   // too rough to stand on
            if (blocked(x, z)) return null;
            if (rivers != null && rivers.At(x, z, dry: true) < radius * 0.6f) return null;

            var l = new Landmark { Kind = kind, X = x, Z = z, Radius = radius, Ground = ground, Seed = (int)(regions.Hash(i, j, salt + 31) * 1000000) };
            if (kind == LandmarkKind.Volcano)
            {
                height = Math.Min(height, mapSizeY - 24 - ground);
                if (height < 25) return null;
                l.Height = height;
                l.CraterRadius = GameMath.Clamp(radius * 0.13f, 12, 30);
                float top = regions.Hash(i, j, salt + 32);
                l.Top = top < 0.4f ? VolcanoTop.Lava : top < 0.75f ? VolcanoTop.Plug : VolcanoTop.Lake;
                int rim = (int)(ground + height * VolcanoProfile(l.CraterRadius / radius));
                l.Floor = rim - (int)(l.Top == VolcanoTop.Plug ? 6 : 12 + 6 * regions.Hash(i, j, salt + 33));
                l.Fill = l.Floor + (l.Top == VolcanoTop.Plug ? 0 : l.Top == VolcanoTop.Lava ? 3 : 5);
            }
            else if (kind == LandmarkKind.Crater)
            {
                l.CraterRadius = radius / 1.5f;
                l.Height = height;
                l.Floor = Math.Max(sea + 1, (int)(ground - height));
                l.Fill = l.Floor;
            }
            else { l.Height = height; l.CraterRadius = 1; }
            return l;
        }

        /// <summary>Height of a volcano's flank, 1 at the middle and 0 at its foot, steeper toward the top.</summary>
        public static float VolcanoProfile(float t) => t >= 1 ? 0 : (float)Math.Pow(1 - t, 1.6);
    }

    static class StableHash
    {
        /// <summary>string.GetHashCode differs between runs of the game; this doesn't.</summary>
        public static int GetHashCodeStable(this string s)
        {
            uint h = 2166136261;
            foreach (char c in s) h = (h ^ c) * 16777619;
            return (int)(h & 0x7fffffff);
        }
    }
}

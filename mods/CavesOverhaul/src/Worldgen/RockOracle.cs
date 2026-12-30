using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace CavesOverhaul.Worldgen
{
    /// <summary>One layer of rock in a column, both ends included.</summary>
    public struct RockBand
    {
        public int BlockId, Bottom, Top;
        public int Thickness => Top - Bottom + 1;
    }

    /// <summary>
    /// The rock layers the game will put in a column, worked out before any chunk exists, so a cave can be planned for the
    /// rock it will lie in. Follows GenRockStrataNew.genBlockColumn, with that generator's own noise.
    /// </summary>
    public class RockOracle
    {
        const int Cs = GlobalConstants.ChunkSize;

        readonly ICoreServerAPI sapi;
        readonly GenMaps maps;
        readonly RockStrataConfig strata;
        readonly MapLayerCustomPerlin[] noises;
        readonly SimplexNoise distortX, distortZ;
        readonly int regionSize, regionChunks, noiseSize, granite;
        readonly object genLock = new object();

        class Region
        {
            public LerpedWeightedIndex2DMap Provinces;
            public IntDataMap2D[] Strata;
        }

        readonly ConcurrentDictionary<long, Region> regions = new ConcurrentDictionary<long, Region>();

        static T Field<T>(object o, string name) where T : class
            => o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o) as T;

        RockOracle(ICoreServerAPI sapi, GenMaps maps, GenRockStrataNew gen, RockStrataConfig strata, MapLayerCustomPerlin[] noises, SimplexNoise dx, SimplexNoise dz)
        {
            this.sapi = sapi;
            this.maps = maps;
            this.strata = strata;
            this.noises = noises;
            distortX = dx;
            distortZ = dz;
            granite = gen.rockBlockId;
            regionSize = sapi.WorldManager.RegionSize;
            regionChunks = regionSize / Cs;
            noiseSize = regionSize / TerraGenConfig.rockStrataScale;
        }

        /// <summary>Null when the game's rock generator isn't there or isn't set up yet.</summary>
        public static RockOracle Create(ICoreServerAPI sapi)
        {
            var maps = sapi.ModLoader.GetModSystem<GenMaps>();
            var gen = sapi.ModLoader.GetModSystem<GenRockStrataNew>();
            if (maps?.geologicprovinceGen == null || gen == null || NoiseGeoProvince.provinces == null) return null;
            var strata = Field<RockStrataConfig>(gen, "strata");
            var noises = Field<MapLayerCustomPerlin[]>(gen, "strataNoises");
            var dx = Field<SimplexNoise>(gen, "distort2dx");
            var dz = Field<SimplexNoise>(gen, "distort2dz");
            if (strata == null || noises == null || dx == null || dz == null) return null;
            return new RockOracle(sapi, maps, gen, strata, noises, dx, dz);
        }

        static IntDataMap2D Map(int[] data, int size, int pad)
            => new IntDataMap2D { Data = data, Size = size + 2 * pad, TopLeftPadding = pad, BottomRightPadding = pad };

        Region RegionAt(int rx, int rz)
        {
            long key = ((long)rx << 32) ^ (uint)rz;
            if (regions.TryGetValue(key, out var r)) return r;
            if (regions.Count > 128) regions.Clear();
            lock (genLock)
            {
                if (regions.TryGetValue(key, out r)) return r;
                r = new Region();
                int n = maps.noiseSizeGeoProv, pad = TerraGenConfig.geoProvMapPadding;
                var geo = Map(maps.geologicprovinceGen.GenLayer(rx * n - pad, rz * n - pad, n + 2 * pad, n + 2 * pad), n, pad);
                r.Provinces = new LerpedWeightedIndex2DMap(geo.Data, geo.Size, TerraGenConfig.geoProvSmoothingRadius, pad, pad);
                r.Strata = new IntDataMap2D[noises.Length];
                pad = 2;
                for (int i = 0; i < noises.Length; i++)
                    r.Strata[i] = Map(noises[i].GenLayer(rx * noiseSize - pad, rz * noiseSize - pad, noiseSize + 2 * pad, noiseSize + 2 * pad), noiseSize, pad);
                regions[key] = r;
                return r;
            }
        }

        /// <summary>The rock from bottom to top in a column whose ground lies at <paramref name="surfaceY"/>.</summary>
        public List<RockBand> Column(int x, int z, int surfaceY)
        {
            var r = RegionAt(x / regionSize, z / regionSize);
            int lx = x % Cs, lz = z % Cs, rdx = x / Cs % regionChunks, rdz = z / Cs % regionChunks;
            float inv = 1f / TerraGenConfig.geoProvMapScale;
            var provinces = NoiseGeoProvince.provinces;
            var weights = new float[provinces.Variants.Length];
            r.Provinces.WeightsAt(rdx * inv * Cs + lx * inv, rdz * inv * Cs + lz * inv, weights);
            var max = new float[4];
            var current = new int[4];
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] == 0) continue;
                var local = provinces.Variants[i].RockStrataIndexed;
                for (int g = 0; g < 4; g++) max[g] += local[g].ScaledMaxThickness * weights[i];
            }

            float dx = (float)distortX.Noise(x, z), dz = (float)distortZ.Noise(x, z);
            float distort = GameMath.Clamp((dx + dz) / 30f, 0.9f, 1.1f);
            var below = new List<RockBand>();
            var above = new List<RockBand>();
            int lower = 1, upper = surfaceY;

            for (int i = 0; i < strata.Variants.Length && lower <= upper; i++)
            {
                var s = strata.Variants[i];
                int grp = (int)s.RockGroup;
                var map = r.Strata[i];
                float step = (float)map.InnerSize / regionChunks;
                float nx = Math.Max(rdx * step + step * (lx + dx) / Cs, -1.499f), nz = Math.Max(rdz * step + step * (lz + dz) / Cs, -1.499f);
                float thick = Math.Min(max[grp] * distort - current[grp], map.GetIntLerpedCorrectly(nx, nz));
                if (s.RockGroup == EnumRockGroup.Sedimentary) thick -= Math.Max(0, upper - TerraGenConfig.seaLevel) * 0.5f;
                if (thick < 2f) continue;
                // The game's loop places ceil(thickness) blocks of a layer, but only skips whole blocks for its base rock.
                int blocks = Math.Min(s.BlockId == granite ? (int)thick : (int)Math.Ceiling(thick), upper - lower + 1);
                current[grp] += blocks;
                if (s.GenDir == EnumStratumGenDir.BottomUp)
                {
                    below.Add(new RockBand { BlockId = s.BlockId, Bottom = lower, Top = lower + blocks - 1 });
                    lower += blocks;
                }
                else
                {
                    above.Add(new RockBand { BlockId = s.BlockId, Bottom = upper - blocks + 1, Top = upper });
                    upper -= blocks;
                }
            }
            if (lower <= upper) below.Add(new RockBand { BlockId = granite, Bottom = lower, Top = upper });
            above.Reverse();
            below.AddRange(above);
            return below;
        }
    }
}

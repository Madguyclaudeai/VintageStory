using System;
using System.Collections.Concurrent;
using System.Reflection;
using System.Threading;
using OverhaulCore.Planet;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// Rough surface height anywhere in the world, without generating chunks, from the same region maps GenTerra uses:
    /// the landform at that spot (its height curve), how oceanic it is (pushes land down) and geologic upheaval
    /// (pushes it up). It leaves out GenTerra's 3D noise, so real terrain differs by the local roughness; that is
    /// what lets every chunk agree on where rivers run and how high their water is.
    /// </summary>
    public class TerrainEstimate : IRoutingTerrain
    {
        readonly ICoreServerAPI sapi;
        readonly GenMaps maps;
        readonly int mapSizeY;
        readonly float oceanicityFac;
        readonly double lfBlocks, oceanBlocks, upBlocks, climateBlocks;
        NormalizedSimplexNoise upheavalNoise;
        LandformVariant[] landforms;
        int cached;
        readonly ConcurrentDictionary<long, float> cache = new ConcurrentDictionary<long, float>(PlaceKeys.Comparer);

        public int SeaLevel { get; }

        /// <summary>Added to every estimate: measured 2026-12-21 the estimate sat about 9 blocks above real ground (sd 6).</summary>
        public float Offset = 0f;

        /// <summary>GenTerra's own column maths (0.4.4); the landform-curve estimate below is only a fallback.</summary>
        public ExactTerrain Exact;

        /// <summary>Raises or lowers the game's ground before anything is planned on it; null for the game's own land.</summary>
        public IGroundShaper Shaper;

        /// <summary>Lakes inland where rivers end as they do in the sea; null for none.</summary>
        public System.Func<int, int, bool> EndLakes;

        public TerrainEstimate(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            maps = sapi.ModLoader.GetModSystem<GenMaps>();
            mapSizeY = sapi.WorldManager.MapSizeY;
            SeaLevel = sapi.World.SeaLevel;
            oceanicityFac = mapSizeY / 256 * 0.33333f;
            int region = sapi.WorldManager.RegionSize;
            lfBlocks = (double)region / maps.noiseSizeLandform;
            oceanBlocks = (double)region / maps.noiseSizeOcean;
            upBlocks = (double)region / maps.noiseSizeUpheavel;
            climateBlocks = (double)region / maps.noiseSizeClimate;

            var genTerra = sapi.ModLoader.GetModSystem<GenTerra>();
            var field = typeof(GenTerra).GetField("geoUpheavalNoise", BindingFlags.NonPublic | BindingFlags.Instance);
            upheavalNoise = genTerra != null ? field?.GetValue(genTerra) as NormalizedSimplexNoise : null;
            Exact = new ExactTerrain(sapi, maps);
        }

        public bool Ready => maps?.landformsGen != null && maps.oceanGen != null && NoiseLandforms.landforms?.LandFormsByIndex != null;

        int Sample(MapLayerBase layer, double blocksPerPixel, double x, double z)
        {
            if (layer == null) return 0;
            int px = (int)Math.Floor(x / blocksPerPixel), pz = (int)Math.Floor(z / blocksPerPixel);
            return MapLayers.Read(layer, px, pz, 1, 1)[0];
        }

        /// <summary>Rainfall 0-255 at a spot, from the climate map.</summary>
        public int Rain(double x, double z) => (Sample(maps.climateGen, climateBlocks, x, z) >> 8) & 0xff;

        /// <summary>Yearly average temperature in degrees C at sea level, from the climate map.</summary>
        public float Temperature(double x, double z) => Climate.GetScaledAdjustedTemperatureFloat((Sample(maps.climateGen, climateBlocks, x, z) >> 16) & 0xff, 0);

        /// <summary>Ocean map value 0-255 (0 = inland).</summary>
        public int Ocean(double x, double z) => Sample(maps.oceanGen, oceanBlocks, x, z);

        /// <summary>
        /// Sea: the ocean map says so and the estimated ground is below sea level. Low inland ground the estimate puts
        /// under sea level is not sea (real terrain there is land or a lake).
        /// </summary>
        public bool IsSea(int x, int z, float height)
        {
            if (height > SeaLevel - 1) return false;
            if (EndLakes != null && EndLakes(x, z)) return true;
            if (Exact != null && Exact.Ready) return Exact.Oceanicity(x, z) > 1;   // GenTerra's salt water rule
            return Ocean(x, z) > 0;
        }

        /// <summary>Estimated surface Y (top of the land, or of the sea bed) at a block position.</summary>
        public float Height(int x, int z)
        {
            long key = ((long)x << 32) ^ (uint)z;
            if (cache.TryGetValue(key, out float h)) return h;
            h = (Exact != null && Exact.Ready ? Exact.Height(x, z) : Compute(x, z)) + Offset;
            if (Shaper != null) h = Shaper.Shape(x, z, h);
            // Counted by hand: asking a concurrent dictionary for its size stops every other thread.
            if (Interlocked.Increment(ref cached) > 200000) { cache.Clear(); Interlocked.Exchange(ref cached, 0); }
            cache[key] = h;
            return h;
        }

        float Compute(int x, int z)
        {
            landforms ??= NoiseLandforms.landforms.LandFormsByIndex;
            // Landform: average the height curves of a 3x3 pixel window, like GenTerra's blurred landform weights.
            int px = (int)Math.Floor(x / lfBlocks), pz = (int)Math.Floor(z / lfBlocks);
            int[] lf;
            lf = MapLayers.Read(maps.landformsGen, px - 1, pz - 1, 3, 3);

            float ocean = Ocean(x, z) * oceanicityFac;
            float upStrength = Sample(maps.upheavelGen, upBlocks, x, z);
            float upMul = 0;
            if (upheavalNoise != null)
            {
                float n = (float)upheavalNoise.Noise(x / 400.0, z / 400.0) * 0.9f;
                upMul = Math.Min(0, 0.5f - n);
            }
            float distY = ocean + upStrength * upMul;

            // Surface: the lowest Y where the (inverted) threshold reaches the noise median of 0.5.
            float prev = 0;
            for (int y = 1; y < mapSizeY - 2; y++)
            {
                float t = Threshold(lf, y + distY);
                if (t >= 0.5f)
                {
                    float slide = (t - prev) > 1e-5f ? (0.5f - prev) / (t - prev) : 0;
                    return y - 1 + GameMath.Clamp(slide, 0, 1);
                }
                prev = t;
            }
            return mapSizeY - 2;
        }

        float Threshold(int[] lf, float y)
        {
            int yb = GameMath.Clamp((int)Math.Floor(y), 0, mapSizeY - 2);
            float slide = GameMath.Clamp(y - yb, 0, 1);
            float sum = 0;
            int n = 0;
            for (int i = 0; i < lf.Length; i++)
            {
                int idx = lf[i];
                if (idx < 0 || idx >= landforms.Length) continue;
                float[] th = landforms[idx].TerrainYThresholds;
                sum += GameMath.Lerp(th[yb], th[yb + 1], slide);
                n++;
            }
            return n == 0 ? 1 : sum / n;
        }
    }
}

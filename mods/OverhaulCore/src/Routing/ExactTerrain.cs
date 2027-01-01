using OverhaulCore.Planet;
using System;
using System.Collections.Concurrent;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.ServerMods.NoObf;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace OverhaulCore.Routing
{
    /// <summary>
    /// The height GenTerra will give a column, worked out without generating it: the same region maps (landform,
    /// ocean, upheaval), the same landform blending, distortion and 3D terrain noise, read from GenTerra's own noise
    /// objects. It leaves out chunk border smoothing (only next to chunks made by an older game version) and the
    /// forced landforms around story locations, so it matches real terrain almost everywhere.
    /// The 0.4.x estimate used the landform curves alone and was 10 or more blocks off, which buried rivers.
    /// </summary>
    public class ExactTerrain
    {
        const double TerrainDistortionMultiplier = 4.0;
        const double TerrainDistortionThreshold = 40.0;
        const double GeoDistortionMultiplier = 10.0;
        const double GeoDistortionThreshold = 10.0;
        const double MaxDistortionAmount = (55 + 40 + 30 + 10) * SimplexNoiseOctave.MAX_VALUE_2D_WARP;
        const int Cs = GlobalConstants.ChunkSize;

        readonly ICoreServerAPI sapi;
        readonly GenMaps maps;
        readonly GenTerra genTerra;
        readonly int mapSizeY, regionSize, regionChunkSize;
        readonly float oceanicityFac;
        NewNormalizedSimplexFractalNoise terrainNoise;
        SimplexNoise distortX, distortZ;
        NormalizedSimplexNoise upheavalNoise;
        int octaves;
        LandformVariant[] landforms;

        class RegionMaps
        {
            public IntDataMap2D Ocean, Upheaval, Landform;
            public LerpedWeightedIndex2DMap LandLerp;
        }

        readonly ConcurrentDictionary<long, RegionMaps> regions = new ConcurrentDictionary<long, RegionMaps>(PlaceKeys.Comparer);

        /// <summary>For World Layout up to 0.3.0, which brings its own lock. The map layers are safe without one now.</summary>
        public ExactTerrain(ICoreServerAPI sapi, GenMaps maps, object unused) : this(sapi, maps) { }

        public ExactTerrain(ICoreServerAPI sapi, GenMaps maps)
        {
            this.sapi = sapi;
            this.maps = maps;
            genTerra = sapi.ModLoader.GetModSystem<GenTerra>();
            mapSizeY = sapi.WorldManager.MapSizeY;
            regionSize = sapi.WorldManager.RegionSize;
            regionChunkSize = regionSize / Cs;
            oceanicityFac = mapSizeY / 256 * 0.33333f;
        }

        static T Field<T>(object o, string name) where T : class
            => o?.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(o) as T;

        /// <summary>True once GenTerra has set up its noise (after InitWorldGenerator).</summary>
        public bool Ready
        {
            get
            {
                if (terrainNoise != null) return true;
                if (genTerra == null || maps?.landformsGen == null || maps.oceanGen == null || maps.upheavelGen == null) return false;
                if (NoiseLandforms.landforms?.LandFormsByIndex == null) return false;
                var tn = Field<NewNormalizedSimplexFractalNoise>(genTerra, "terrainNoise");
                var dx = Field<SimplexNoise>(genTerra, "distort2dx");
                var dz = Field<SimplexNoise>(genTerra, "distort2dz");
                var up = Field<NormalizedSimplexNoise>(genTerra, "geoUpheavalNoise");
                var oct = typeof(GenTerra).GetField("terrainGenOctaves", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(genTerra);
                if (tn == null || dx == null || dz == null || up == null || !(oct is int o)) return false;
                landforms = NoiseLandforms.landforms.LandFormsByIndex;
                distortX = dx; distortZ = dz; upheavalNoise = up; octaves = o;
                terrainNoise = tn;
                return true;
            }
        }

        RegionMaps Region(int rx, int rz)
        {
            long key = ((long)rx << 32) ^ (uint)rz;
            if (regions.TryGetValue(key, out var r)) return r;
            if (regions.Count > 256) regions.Clear();

            r = new RegionMaps();
            int nsU = maps.noiseSizeUpheavel, upPad = 3;
            r.Upheaval = new IntDataMap2D
            {
                Size = nsU + 2 * upPad, TopLeftPadding = upPad, BottomRightPadding = upPad,
                Data = MapLayers.Read(maps.upheavelGen, rx * nsU - upPad, rz * nsU - upPad, nsU + 2 * upPad, nsU + 2 * upPad)
            };
            int nsO = maps.noiseSizeOcean, oPad = 5;
            r.Ocean = new IntDataMap2D
            {
                Size = nsO + 2 * oPad, TopLeftPadding = oPad, BottomRightPadding = oPad,
                Data = MapLayers.Read(maps.oceanGen, rx * nsO - oPad, rz * nsO - oPad, nsO + 2 * oPad, nsO + 2 * oPad)
            };
            int nsL = maps.noiseSizeLandform, lPad = TerraGenConfig.landformMapPadding;
            r.Landform = new IntDataMap2D
            {
                Size = nsL + 2 * lPad, TopLeftPadding = lPad, BottomRightPadding = lPad,
                Data = MapLayers.Read(maps.landformsGen, rx * nsL - lPad, rz * nsL - lPad, nsL + 2 * lPad, nsL + 2 * lPad)
            };
            r.LandLerp = new LerpedWeightedIndex2DMap(r.Landform.Data, r.Landform.Size, TerraGenConfig.landFormSmoothingRadius,
                r.Landform.TopLeftPadding, r.Landform.BottomRightPadding);
            regions[key] = r;
            return r;
        }

        void Octaves(float[] weights, double[] amps, double[] th)
        {
            for (int o = 0; o < octaves; o++)
            {
                double a = 0, t = 0;
                for (int i = 0; i < weights.Length; i++)
                {
                    float w = weights[i];
                    if (w == 0) continue;
                    a += landforms[i].TerrainOctaves[o] * w;
                    t += landforms[i].TerrainOctaveThresholds[o] * w;
                }
                amps[o] = a;
                th[o] = t;
            }
        }

        static void ApplyThreshold(ref double x, ref double z, double threshold, double maximum)
        {
            double m2 = x * x + z * z, t2 = threshold * threshold;
            if (m2 <= t2) { x = z = 0; return; }
            double baseCurve = (m2 - t2) / m2;
            double max2 = maximum * maximum;
            double slide = baseCurve * (max2 / (max2 - t2));
            slide *= slide;
            double force = slide * ((maximum - threshold) / maximum);
            x *= force; z *= force;
        }

        /// <summary>Oceanicity (GenTerra's value, more than 1 means salt water) at a column.</summary>
        public float Oceanicity(int wx, int wz)
        {
            Corner(wx, wz, out var r, out int rlX, out int rlZ, out float fx, out float fz);
            return Bilerp(r.Ocean, rlX, rlZ, fx, fz) * oceanicityFac;
        }

        void Corner(int wx, int wz, out RegionMaps r, out int rlX, out int rlZ, out float fx, out float fz)
        {
            int chunkX = wx >> 5, chunkZ = wz >> 5;
            // Rounds down below zero too: planning looks a little past the edge of the map.
            int rx = (int)Math.Floor(chunkX / (double)regionChunkSize), rz = (int)Math.Floor(chunkZ / (double)regionChunkSize);
            r = Region(rx, rz);
            rlX = chunkX - rx * regionChunkSize;
            rlZ = chunkZ - rz * regionChunkSize;
            fx = (wx & 31) * (1f / Cs);
            fz = (wz & 31) * (1f / Cs);
        }

        float Bilerp(IntDataMap2D map, int rlX, int rlZ, float fx, float fz)
        {
            float f = (float)map.InnerSize / regionChunkSize;
            int ul = map.GetUnpaddedInt((int)(rlX * f), (int)(rlZ * f));
            int ur = map.GetUnpaddedInt((int)(rlX * f + f), (int)(rlZ * f));
            int bl = map.GetUnpaddedInt((int)(rlX * f), (int)(rlZ * f + f));
            int br = map.GetUnpaddedInt((int)(rlX * f + f), (int)(rlZ * f + f));
            return GameMath.BiLerp(ul, ur, bl, br, fx, fz);
        }

        /// <summary>Top solid block GenTerra places in this column (its WorldGenTerrainHeightMap value).</summary>
        public int Height(int wx, int wz)
        {
            Corner(wx, wz, out var r, out int rlX, out int rlZ, out float fx, out float fz);
            int lX = wx & 31, lZ = wz & 31;

            float upheaval = Bilerp(r.Upheaval, rlX, rlZ, fx, fz);
            float oceanicity = Bilerp(r.Ocean, rlX, rlZ, fx, fz) * oceanicityFac;

            // Landform octaves, bilerped from the chunk corners like GenTerra.
            var lmap = r.Landform;
            float chunkPixelSize = lmap.InnerSize / regionChunkSize;   // integer division, as in GenTerra
            float baseX = rlX * chunkPixelSize, baseZ = rlZ * chunkPixelSize;
            var w = new float[landforms.Length];
            double[] a0 = new double[octaves], t0 = new double[octaves], a1 = new double[octaves], t1 = new double[octaves],
                     a2 = new double[octaves], t2 = new double[octaves], a3 = new double[octaves], t3 = new double[octaves];
            Octaves(r.LandLerp.WeightsAt(baseX, baseZ, w), a0, t0);
            Octaves(r.LandLerp.WeightsAt(baseX + chunkPixelSize, baseZ, w), a1, t1);
            Octaves(r.LandLerp.WeightsAt(baseX, baseZ + chunkPixelSize, w), a2, t2);
            Octaves(r.LandLerp.WeightsAt(baseX + chunkPixelSize, baseZ + chunkPixelSize, w), a3, t3);
            var amps = new double[octaves];
            var ths = new double[octaves];
            for (int i = 0; i < octaves; i++)
            {
                amps[i] = GameMath.BiLerp(a0[i], a1[i], a2[i], a3[i], fx, fz);
                ths[i] = GameMath.BiLerp(t0[i], t1[i], t2[i], t3[i], fx, fz);
            }
            float chunkPixelBlockStep = chunkPixelSize * (1f / Cs);
            float[] colW = r.LandLerp.WeightsAt(baseX + lX * chunkPixelBlockStep, baseZ + lZ * chunkPixelBlockStep, new float[landforms.Length]);

            // Distortion.
            Distort(wx, wz, out double tX, out double tZ, out double gX, out double gZ);

            float upNoise = (float)upheavalNoise.Noise((wx + gX) / 400.0, (wz + gZ) / 400.0) * 0.9f;
            float distY = oceanicity + upheaval * Math.Min(0, 0.5f - upNoise);

            var column = terrainNoise.ForColumn(0.5 / TerraGenConfig.terrainNoiseVerticalScale, amps, ths, wx + tX, wz + tZ);
            double boundMin = column.BoundMin, boundMax = column.BoundMax;
            int mapsizeYm2 = mapSizeY - 2;
            int taperThreshold = (int)(mapSizeY * 0.9f);
            float slideY = distY - (int)Math.Floor(distY);

            int top = 0;
            for (int posY = 1; posY <= mapsizeYm2; posY++)
            {
                int yBase = GameMath.Clamp((int)Math.Floor(posY + distY), 0, mapsizeYm2);
                double threshold = 0;
                for (int i = 0; i < colW.Length; i++)
                {
                    float wt = colW[i];
                    if (wt == 0) continue;
                    float[] yth = landforms[i].TerrainYThresholds;
                    threshold += wt * GameMath.Lerp(yth[yBase], yth[yBase + 1], slideY);
                }
                if (posY > taperThreshold && distY < -2)
                {
                    double amount = GameMath.Clamp(-distY, posY - mapSizeY, posY);
                    threshold += (posY - taperThreshold) * amount / (40.0 * 255);
                }

                if (threshold <= boundMin) top = posY;
                else if (!(threshold < boundMax)) break;
                else
                {
                    double sign = column.NoiseSign(posY, -NormalizedSimplexNoise.NoiseValueCurveInverse(threshold));
                    if (sign > 0) top = posY;
                }
            }
            return top;
        }

        /// <summary>
        /// The ground of one new chunk between whole blocks: where solid turns to air above the top block, less half a block.
        /// So the top block is the nearest whole number. NaN where the made ground is not what this class expects, such as
        /// next to a story place. Much faster than <see cref="Height(int, int)"/>, because the made ground says where to look.
        /// </summary>
        /// <param name="tops">GenTerra's height map of the chunk, before anything else changed the land.</param>
        public float[] FineHeights(int chunkX, int chunkZ, ushort[] tops)
        {
            const int halvings = 5;
            int wx0 = chunkX * Cs, wz0 = chunkZ * Cs;
            Corner(wx0, wz0, out var r, out int rlX, out int rlZ, out _, out _);
            float pixels = r.Landform.InnerSize / regionChunkSize;   // integer division, as in GenTerra
            float baseX = rlX * pixels, baseZ = rlZ * pixels, step = pixels * (1f / Cs);
            var w = new float[landforms.Length];
            var amp = new double[4][];
            var limit = new double[4][];
            for (int i = 0; i < 4; i++)
                Octaves(r.LandLerp.WeightsAt(baseX + (i & 1) * pixels, baseZ + (i >> 1) * pixels, w), amp[i] = new double[octaves], limit[i] = new double[octaves]);

            var amps = new double[octaves];
            var ths = new double[octaves];
            var used = new int[landforms.Length];
            var fine = new float[Cs * Cs];
            int highest = mapSizeY - 2, taper = (int)(mapSizeY * 0.9f);
            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    int at = lz * Cs + lx, top = tops[at];
                    fine[at] = float.NaN;
                    if (top < 1 || top >= highest) continue;
                    int wx = wx0 + lx, wz = wz0 + lz;
                    float fx = lx * (1f / Cs), fz = lz * (1f / Cs);
                    for (int i = 0; i < octaves; i++)
                    {
                        amps[i] = GameMath.BiLerp(amp[0][i], amp[1][i], amp[2][i], amp[3][i], fx, fz);
                        ths[i] = GameMath.BiLerp(limit[0][i], limit[1][i], limit[2][i], limit[3][i], fx, fz);
                    }
                    var weights = r.LandLerp.WeightsAt(baseX + lx * step, baseZ + lz * step, w);
                    int forms = 0;
                    for (int i = 0; i < weights.Length; i++) if (weights[i] != 0) used[forms++] = i;

                    Distort(wx, wz, out double tX, out double tZ, out double gX, out double gZ);
                    float upNoise = (float)upheavalNoise.Noise((wx + gX) / 400.0, (wz + gZ) / 400.0) * 0.9f;
                    float distY = Bilerp(r.Ocean, rlX, rlZ, fx, fz) * oceanicityFac + Bilerp(r.Upheaval, rlX, rlZ, fx, fz) * Math.Min(0, 0.5f - upNoise);
                    var column = terrainNoise.ForColumn(0.5 / TerraGenConfig.terrainNoiseVerticalScale, amps, ths, wx + tX, wz + tZ);

                    bool Solid(double y)
                    {
                        double level = y + distY;
                        int below = GameMath.Clamp((int)Math.Floor(level), 0, highest);
                        float part = (float)(level - Math.Floor(level));
                        double threshold = 0;
                        for (int i = 0; i < forms; i++)
                        {
                            float[] solid = landforms[used[i]].TerrainYThresholds;
                            threshold += weights[used[i]] * GameMath.Lerp(solid[below], solid[below + 1], part);
                        }
                        if (y > taper && distY < -2) threshold += (y - taper) * GameMath.Clamp(-distY, y - mapSizeY, y) / (40.0 * 255);
                        return threshold <= column.BoundMin || threshold < column.BoundMax && column.NoiseSign(y, -NormalizedSimplexNoise.NoiseValueCurveInverse(threshold)) > 0;
                    }

                    if (!Solid(top) || Solid(top + 1)) continue;
                    double low = top, high = top + 1;
                    for (int n = 0; n < halvings; n++)
                    {
                        double y = (low + high) / 2;
                        if (Solid(y)) low = y; else high = y;
                    }
                    fine[at] = (float)((low + high) / 2 - 0.5);
                }
            return fine;
        }

        void Distort(int wx, int wz, out double tX, out double tZ, out double gX, out double gZ)
        {
            SimplexNoise.NoiseFairWarpVector(distortX, distortZ, wx / 400.0, wz / 400.0, out double dX, out double dZ);
            tX = dX * TerrainDistortionMultiplier; tZ = dZ * TerrainDistortionMultiplier;
            ApplyThreshold(ref tX, ref tZ, TerrainDistortionThreshold, TerrainDistortionMultiplier * MaxDistortionAmount);
            gX = dX * GeoDistortionMultiplier; gZ = dZ * GeoDistortionMultiplier;
            ApplyThreshold(ref gX, ref gZ, GeoDistortionThreshold, GeoDistortionMultiplier * MaxDistortionAmount);
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;

namespace GeologyProspecting.Worldgen
{
    /// <summary>
    /// Decides where deposits lie, before any chunk is made. The plan only depends on the world seed and the position:
    /// how common an ore is in an area comes from the same ore maps the game uses, so an area rich in tin stays rich in tin.
    /// Within it, vein ores gather along hidden faults and run parallel to them.
    /// </summary>
    public class OrePlanner
    {
        const int Cs = GlobalConstants.ChunkSize;
        /// <summary>Deposits reach at most this many chunks from the chunk that holds their middle.</summary>
        public const int Range = 3;

        readonly long seed;
        readonly int seaLevel, regionSize, mapSizeY;
        readonly GeologyConfig config;
        readonly NormalizedSimplexNoise faultNoise;
        readonly double faultMean;
        readonly Dictionary<string, MapLayerBase> layers = new Dictionary<string, MapLayerBase>();
        readonly ConcurrentDictionary<(string code, int rx, int rz), int[]> oreMaps = new ConcurrentDictionary<(string, int, int), int[]>();
        readonly ConcurrentDictionary<long, OreBody[]> plans = new ConcurrentDictionary<long, OreBody[]>();

        public readonly OreSpec[] Specs;
        /// <summary>Shared by all deposits; read-only once made.</summary>
        public readonly NormalizedSimplexNoise ShapeNoise;

        public OrePlanner(ICoreServerAPI sapi, OreSpec[] specs, GeologyConfig config)
        {
            Specs = specs;
            this.config = config;
            seed = sapi.WorldManager.SeedWorldgen;
            seaLevel = TerraGenConfig.seaLevel;
            regionSize = sapi.WorldManager.RegionSize;
            mapSizeY = sapi.WorldManager.MapSizeY;
            faultNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1 / 420.0, 0.45, seed + 90210);
            ShapeNoise = NormalizedSimplexNoise.FromDefaultOctaves(2, 1, 0.5, seed + 90211);
            foreach (var spec in specs)
            {
                AddLayer(spec.Variant, spec.Variant);
                foreach (var child in spec.Children) AddLayer(child.Variant, spec.Variant);
            }

            // Average pull of the faults, so that gathering ore near them doesn't change how much there is.
            double sum = 0;
            const int n = 200;
            for (int i = 0; i < n; i++)
                for (int k = 0; k < n; k++) sum += RawPull(i * 97.0, k * 97.0);
            faultMean = sum / (n * n);
        }

        void AddLayer(DepositVariant v, DepositVariant scaleFrom)
        {
            if (!v.WithOreMap || layers.ContainsKey(v.Code)) return;
            // Exactly how GenDeposits sets up its ore maps. Own copies, because the game's are in use on its world generation thread.
            int s = (int)seed + v.Code.GetNonRandomizedHashCode();
            layers[v.Code] = GenMaps.GetOreMap(s + 1, new NoiseOre(s), scaleFrom.OreMapScale, scaleFrom.OreMapContrast, scaleFrom.OreMapSub);
        }

        /// <summary>0 to 1: how common the ore is in this chunk.</summary>
        public float OreMap(DepositVariant v, int cx, int cz)
        {
            if (!v.WithOreMap) return 1;
            int chunksPerRegion = regionSize / Cs, size = regionSize / TerraGenConfig.oreMapScale + 1;
            var key = (v.Code, cx / chunksPerRegion, cz / chunksPerRegion);
            if (!oreMaps.TryGetValue(key, out var map))
            {
                var layer = layers[v.Code];
                lock (layer) map = layer.GenLayer(key.Item2 * (size - 1), key.Item3 * (size - 1), size, size);
                if (oreMaps.Count > 4000) oreMaps.Clear();
                oreMaps[key] = map;
            }
            int step = Cs / TerraGenConfig.oreMapScale;
            int px = cx % chunksPerRegion * step + step / 2, pz = cz % chunksPerRegion * step + step / 2;
            return (map[pz * size + px] & 0xff) / 255f;
        }

        double RawPull(double x, double z)
        {
            double d = Math.Abs(faultNoise.Noise(x, z) - 0.5);
            return 0.35 + 2.2 * Math.Exp(-d * d / (2 * 0.035 * 0.035));
        }

        /// <summary>How much more often a deposit forms here than on average, because of a fault nearby.</summary>
        public double FaultPull(double x, double z) => RawPull(x, z) / faultMean;

        /// <summary>Direction of the nearest fault, in radians: along the lines of equal height of the fault noise.</summary>
        public double FaultStrike(double x, double z)
        {
            const double d = 6;
            double gx = faultNoise.Noise(x + d, z) - faultNoise.Noise(x - d, z);
            double gz = faultNoise.Noise(x, z + d) - faultNoise.Noise(x, z - d);
            return Math.Atan2(gx, -gz);
        }

        /// <summary>The deposits whose middle lies in this chunk.</summary>
        public OreBody[] PlanChunk(int cx, int cz)
        {
            long key = (long)cx << 32 | (uint)cz;
            if (plans.TryGetValue(key, out var plan)) return plan;
            var bodies = new List<OreBody>();
            double pull = FaultPull(cx * Cs + Cs / 2, cz * Cs + Cs / 2);
            foreach (var spec in Specs)
            {
                double map = OreMap(spec.Variant, cx, cz);
                if (map <= 0) continue;
                double count = spec.BlocksPerChunk * map * config.OreAmount * spec.Settings.Calibration / spec.BodyVolume;
                count *= GameMath.Lerp(1, pull, spec.Settings.FaultBound);
                var rand = new Hash(seed + spec.Index * 7919L, cx, cz, spec.Index);
                int n = (int)count + (rand.Next() < count - (int)count ? 1 : 0);
                for (int i = 0; i < n; i++)
                {
                    // The best of a few spots in the chunk for ores that keep to faults.
                    double x = 0, z = 0, best = -1;
                    int tries = spec.Settings.FaultBound > 0 ? 3 : 1;
                    for (int t = 0; t < tries; t++)
                    {
                        double tx = (cx + rand.Next()) * Cs, tz = (cz + rand.Next()) * Cs, p = RawPull(tx, tz);
                        if (p > best) { best = p; x = tx; z = tz; }
                    }
                    double y = GameMath.Clamp(spec.RandomY(ref rand, seaLevel), 3, mapSizeY - 2);
                    double strike = FaultStrike(x, z) + rand.Range(-0.22, 0.22) + (rand.Next() < 0.15 ? Math.PI / 2 : 0);
                    // 0.4 to 2.1 times the usual size, 1 on average.
                    double u = rand.Next(), size = 0.4 + 1.8 * u * u;
                    var body = new OreBody(spec, rand.Long(), x, y, z, strike, size, ref rand);
                    // The game's own rule: one grade up, always for ores that follow the surface, more often with depth for the others.
                    int extra = spec.DepthBonus && (spec.FollowsSurface || rand.Next() < 1 - y / seaLevel) ? 1 : 0;
                    body.BaseGrade = Math.Min(Math.Max(0, spec.Grades - 1), rand.Int(Math.Max(1, spec.Grades)) + extra);
                    body.Signs = rand.Next() < 0.7;
                    bodies.Add(body);
                }
            }
            plan = bodies.Count == 0 ? Array.Empty<OreBody>() : bodies.ToArray();
            if (plans.Count > 20000) plans.Clear();
            plans[key] = plan;
            return plan;
        }

        /// <summary>0 to 1 per ore code: how much planned ore lies within a radius. 0.5 is one ordinary deposit.</summary>
        public Dictionary<string, float> Around(int x, int z, int radius)
        {
            var blocks = new Dictionary<string, (double n, double typical)>();
            void Add(string code, double n, double typical)
            {
                blocks.TryGetValue(code, out var b);
                blocks[code] = (b.n + n, Math.Max(b.typical, typical));
            }
            for (int cx = Math.Max(0, (x - radius) / Cs); cx <= (x + radius) / Cs; cx++)
                for (int cz = Math.Max(0, (z - radius) / Cs); cz <= (z + radius) / Cs; cz++)
                    foreach (var b in PlanChunk(cx, cz))
                    {
                        if ((b.Cx - x) * (b.Cx - x) + (b.Cz - z) * (b.Cz - z) > (double)radius * radius) continue;
                        Add(b.Spec.Code, b.Volume, b.Spec.BodyVolume);
                        foreach (var child in b.Spec.Children)
                            Add(child.Variant.Code, b.Volume * child.Variant.TriesPerChunk / (Cs * Cs) * OreMap(child.Variant, cx, cz) * child.Calibration * 4, 60);
                    }
            var result = new Dictionary<string, float>();
            foreach (var kv in blocks) if (kv.Value.n > 0) result[kv.Key] = (float)(kv.Value.n / (kv.Value.n + kv.Value.typical));
            return result;
        }
    }
}

using System;
using System.Collections.Concurrent;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;
using Vintagestory.ServerMods.NoObf;

namespace RuinsOverhaul.Planning
{
    /// <summary>
    /// Climate, sea and rough ground height anywhere in the world without generating land, so towns can be planned before
    /// their chunks exist. Reads the maps the game itself makes land from, so it must not be used before every mod has had its
    /// turn in InitWorldGenerator.
    /// </summary>
    public class WorldMaps
    {
        readonly GenMaps maps;
        readonly MapCopies copies = new MapCopies();
        readonly int regionSize, mapSizeY;
        readonly NormalizedSimplexNoise upheavalNoise;
        readonly System.Func<int, int, float, float> shapeLand;
        readonly ConcurrentDictionary<(int, int), int[]> climates = new ConcurrentDictionary<(int, int), int[]>();

        public int SeaLevel { get; }

        public WorldMaps(ICoreServerAPI sapi)
        {
            regionSize = sapi.WorldManager.RegionSize;
            mapSizeY = sapi.WorldManager.MapSizeY;
            SeaLevel = TerraGenConfig.seaLevel;
            maps = sapi.ModLoader.GetModSystem<GenMaps>();

            var genTerra = sapi.ModLoader.GetModSystem<GenTerra>();
            upheavalNoise = typeof(GenTerra).GetField("geoUpheavalNoise", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(genTerra) as NormalizedSimplexNoise;
            shapeLand = LandShaper(sapi);
        }

        /// <summary>
        /// Terrain Overhaul raises mountains and plateaus on the game's own ground. It tells Overhaul Core how, for planning rivers,
        /// and that answer serves towns too. Null without them; looked up by name, so neither mod is needed.
        /// </summary>
        static System.Func<int, int, float, float> LandShaper(ICoreServerAPI sapi)
        {
            object shaper = null;
            foreach (var system in sapi.ModLoader.Systems)
                if (system.GetType().FullName == "OverhaulCore.Routing.RiverRouting") shaper = system.GetType().GetField("Shaper")?.GetValue(system);
            var shape = shaper?.GetType().GetInterface("OverhaulCore.Routing.IGroundShaper")?.GetMethod("Shape", new[] { typeof(int), typeof(int), typeof(float) });
            return shape?.ReturnType == typeof(float) ? shape.CreateDelegate<System.Func<int, int, float, float>>(shaper) : null;
        }

        int Sample(MapLayerBase layer, int perRegion, double x, double z)
        {
            double blocks = (double)regionSize / perRegion;
            return copies.Read(layer, (int)Math.Floor(x / blocks), (int)Math.Floor(z / blocks), 1, 1)[0];
        }

        /// <summary>Yearly average temperature at sea level in °C, and rainfall 0 to 255.</summary>
        public (float temp, int rain) Climate(double x, double z)
        {
            // In one piece per region, as the game does: its climate layer gives other values for a single spot.
            const int pad = 2;
            int per = maps.noiseSizeClimate, rx = (int)Math.Floor(x / regionSize), rz = (int)Math.Floor(z / regionSize), size = per + 2 * pad;
            if (!climates.TryGetValue((rx, rz), out var map))
            {
                map = copies.Read(maps.climateGen, rx * per - pad, rz * per - pad, size, size);
                if (climates.Count > 2000) climates.Clear();
                climates[(rx, rz)] = map;
            }
            double blocks = (double)regionSize / per;
            int c = map[((int)Math.Floor(z / blocks) - rz * per + pad) * size + (int)Math.Floor(x / blocks) - rx * per + pad];
            return (Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(c >> 16 & 0xff, 0), c >> 8 & 0xff);
        }

        public bool IsOcean(double x, double z) => Sample(maps.oceanGen, maps.noiseSizeOcean, x, z) > 0;

        /// <summary>Rough height of the ground, and how many blocks it may swing up and down over a short distance.</summary>
        public (double height, double rough) Ground(double x, double z)
        {
            double lfBlocks = (double)regionSize / maps.noiseSizeLandform;
            int px = (int)Math.Floor(x / lfBlocks), pz = (int)Math.Floor(z / lfBlocks);
            int[] lf = copies.Read(maps.landformsGen, px - 1, pz - 1, 3, 3);

            double shift = Sample(maps.oceanGen, maps.noiseSizeOcean, x, z) * (mapSizeY / 256 * 0.33333);
            if (upheavalNoise != null)
                shift += Sample(maps.upheavelGen, maps.noiseSizeUpheavel, x, z) * Math.Min(0, 0.5 - upheavalNoise.Noise(x / 400.0, z / 400.0) * 0.9);

            // The ground lies where the height curve passes the middle of the terrain noise, and swings between the outer thirds.
            double low = Crossing(lf, shift, 0.3), mid = Crossing(lf, shift, 0.5), high = Crossing(lf, shift, 0.7);
            // Pillars and pits are only in the tails, but nobody builds a town between them.
            double tails = Crossing(lf, shift, 0.9) - Crossing(lf, shift, 0.1);
            if (shapeLand != null) mid = shapeLand((int)Math.Floor(x), (int)Math.Floor(z), (float)mid);
            return (mid, (high - low) + Math.Max(0, tails - 30) * 0.4);
        }

        double Crossing(int[] lf, double shift, double level)
        {
            double prev = 0;
            for (int y = 1; y < mapSizeY - 2; y++)
            {
                double t = Threshold(lf, y + shift);
                if (t >= level) return y - 1 + (t - prev > 1e-5 ? GameMath.Clamp((level - prev) / (t - prev), 0, 1) : 0);
                prev = t;
            }
            return mapSizeY - 2;
        }

        double Threshold(int[] lf, double y)
        {
            var landforms = NoiseLandforms.landforms.LandFormsByIndex;
            int yb = GameMath.Clamp((int)Math.Floor(y), 0, mapSizeY - 2), n = 0;
            double slide = GameMath.Clamp(y - yb, 0, 1), sum = 0;
            foreach (int index in lf)
            {
                if (index < 0 || index >= landforms.Length) continue;
                float[] th = landforms[index].TerrainYThresholds;
                sum += th[yb] + (th[yb + 1] - th[yb]) * slide;
                n++;
            }
            return n == 0 ? 1 : sum / n;
        }
    }
}

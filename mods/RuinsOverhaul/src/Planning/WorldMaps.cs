using System;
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
    /// their chunks exist. Works on its own copy of the game's map layers: those keep state while they run and the game
    /// uses them on another thread.
    /// </summary>
    public class WorldMaps
    {
        readonly GenMaps own, game;
        readonly int regionSize, mapSizeY;
        readonly LandformVariant[] landforms;
        readonly NormalizedSimplexNoise upheavalNoise;
        readonly object gate = new object();

        public int SeaLevel { get; }

        public WorldMaps(ICoreServerAPI sapi)
        {
            regionSize = sapi.WorldManager.RegionSize;
            mapSizeY = sapi.WorldManager.MapSizeY;
            SeaLevel = TerraGenConfig.seaLevel;
            landforms = NoiseLandforms.landforms.LandFormsByIndex;
            game = sapi.ModLoader.GetModSystem<GenMaps>();

            own = new GenMaps();
            typeof(GenMaps).GetField("sapi", BindingFlags.NonPublic | BindingFlags.Instance).SetValue(own, sapi);
            var latitude = sapi.World.Calendar.OnGetLatitude;
            own.initWorldGen();
            sapi.World.Calendar.OnGetLatitude = latitude;

            var genTerra = sapi.ModLoader.GetModSystem<GenTerra>();
            upheavalNoise = typeof(GenTerra).GetField("geoUpheavalNoise", BindingFlags.NonPublic | BindingFlags.Instance)?.GetValue(genTerra) as NormalizedSimplexNoise;
        }

        /// <summary>Story places force land around them; they are added to the game's list after its maps are set up.</summary>
        void CopyForcedLand()
        {
            if (own.requireLandAt.Count == game.requireLandAt.Count) return;
            own.requireLandAt.Clear();
            own.requireLandAt.AddRange(game.requireLandAt);
        }

        int Sample(MapLayerBase layer, int perRegion, double x, double z)
        {
            double blocks = (double)regionSize / perRegion;
            lock (gate)
            {
                CopyForcedLand();
                return layer.GenLayer((int)Math.Floor(x / blocks), (int)Math.Floor(z / blocks), 1, 1)[0];
            }
        }

        /// <summary>Yearly average temperature at sea level in °C, and rainfall 0 to 255.</summary>
        public (float temp, int rain) Climate(double x, double z)
        {
            int c = Sample(own.climateGen, own.noiseSizeClimate, x, z);
            return (Vintagestory.API.Common.Climate.GetScaledAdjustedTemperatureFloat(c >> 16 & 0xff, 0), c >> 8 & 0xff);
        }

        public bool IsOcean(double x, double z) => Sample(own.oceanGen, own.noiseSizeOcean, x, z) > 0;

        /// <summary>Rough height of the ground, and how many blocks it may swing up and down over a short distance.</summary>
        public (double height, double rough) Ground(double x, double z)
        {
            double lfBlocks = (double)regionSize / own.noiseSizeLandform;
            int px = (int)Math.Floor(x / lfBlocks), pz = (int)Math.Floor(z / lfBlocks);
            int[] lf;
            lock (gate) lf = own.landformsGen.GenLayer(px - 1, pz - 1, 3, 3);

            double shift = Sample(own.oceanGen, own.noiseSizeOcean, x, z) * (mapSizeY / 256 * 0.33333);
            if (upheavalNoise != null)
                shift += Sample(own.upheavelGen, own.noiseSizeUpheavel, x, z) * Math.Min(0, 0.5 - upheavalNoise.Noise(x / 400.0, z / 400.0) * 0.9);

            // The ground lies where the height curve passes the middle of the terrain noise, and swings between the outer thirds.
            double low = Crossing(lf, shift, 0.3), mid = Crossing(lf, shift, 0.5), high = Crossing(lf, shift, 0.7);
            // Pillars and pits are only in the tails, but nobody builds a town between them.
            double tails = Crossing(lf, shift, 0.9) - Crossing(lf, shift, 0.1);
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

using System;
using OverhaulCore.Planet;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.ServerMods;
using WorldLayout.Plan;
using GameClimate = Vintagestory.API.Common.Climate;

namespace WorldLayout.Worldgen
{
    /// <summary>The game's climate map, read from the plan: temperature, rain and volcanic activity.</summary>
    public class ClimateLayer : MapLayerBase
    {
        readonly PlanetPlan plan;
        readonly float tempMul, rainMul, activityPower;

        public ClimateLayer(PlanetPlan plan, ITreeAttribute config) : base(plan.Seed)
        {
            this.plan = plan;
            tempMul = config.GetString("globalTemperature", "1").ToFloat(1);
            rainMul = config.GetString("globalPrecipitation", "1").ToFloat(1);
            float activity = config.GetString("geologicActivity", "0.05").ToFloat(0.05f);
            activityPower = activity <= 0 ? float.PositiveInfinity : 1 / activity;
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int scale = TerraGenConfig.climateMapScale;
            var result = new int[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                    result[z * sizeX + x] = At(xCoord + x, zCoord + z, scale);
            return result;
        }

        int At(int px, int pz, int scale)
        {
            var p = plan.At(px * (double)scale, pz * (double)scale);
            int temp = Math.Clamp((int)(GameClimate.DescaleTemperature(Math.Clamp(p.Temperature, -20, 40)) * tempMul), 0, 255);
            // The game fills in shallow water where rain is under a half, which would turn the sea off dry coasts into land.
            float rain = p.IsLand ? p.Rain * rainMul : Math.Max(p.Rain * rainMul, 0.51f);
            return temp << 16 | Math.Clamp((int)(rain * 255), 0, 255) << 8 | Activity(px, pz, p);
        }

        /// <summary>Rare hot spots anywhere, as in the game, and many along rifts. They bring lava and hot springs.</summary>
        int Activity(int px, int pz, in PlanetSpot p)
        {
            const int cell = 16;
            int cx = (int)Math.Floor(px / (double)cell), cz = (int)Math.Floor(pz / (double)cell);
            float fx = px / (float)cell - cx, fz = pz / (float)cell - cz;
            fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            float quiet = 1 - 0.85f * Math.Clamp(p.Rift, 0, 1);
            float a = Spot(cx, cz), b = Spot(cx + 1, cz), c = Spot(cx, cz + 1), d = Spot(cx + 1, cz + 1);
            a += (b - a) * fx; c += (d - c) * fx;
            return Math.Clamp((int)(255 * (a + (c - a) * fz)), 0, 255);

            float Spot(int x, int z) => (float)Math.Pow(1 - (1 - PlanHash.Float(plan.Seed + 7, x, z)) * quiet, activityPower);
        }
    }
}

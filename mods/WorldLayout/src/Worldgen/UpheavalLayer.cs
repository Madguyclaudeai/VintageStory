using System;
using Vintagestory.ServerMods;
using WorldLayout.Plan;

namespace WorldLayout.Worldgen
{
    /// <summary>The game's own upheaval (broad lifts of the land), kept out of the sea and stronger in the plan's mountains.</summary>
    public class UpheavalLayer : MapLayerBase
    {
        readonly PlanetPlan plan;
        readonly MapLayerBase inner;

        public UpheavalLayer(PlanetPlan plan, MapLayerBase inner) : base(plan.Seed)
        {
            this.plan = plan;
            this.inner = inner;
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            int scale = TerraGenConfig.climateMapScale;
            var result = inner.GenLayer(xCoord, zCoord, sizeX, sizeZ);
            for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                {
                    int i = z * sizeX + x;
                    if (result[i] == 0) continue;
                    var p = plan.At((xCoord + x) * (double)scale, (zCoord + z) * (double)scale);
                    float inland = Math.Clamp((p.Shore - 60) / 500, 0, 1);
                    result[i] = (int)(result[i] * inland * Math.Min(1.1f, 0.35f + p.Mountain));
                }
            return result;
        }
    }
}

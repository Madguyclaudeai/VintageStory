using System;
using System.Collections.Generic;
using Vintagestory.API.MathTools;
using Vintagestory.ServerMods;
using WorldLayout.Plan;

namespace WorldLayout.Worldgen
{
    /// <summary>The game's ocean map, read from the plan: 0 on land, higher for deeper sea.</summary>
    public class OceanLayer : MapLayerBase
    {
        readonly PlanetPlan plan;
        readonly List<XZ> landAt;
        HashSet<long> forced = new HashSet<long>();
        int forcedCount;

        public OceanLayer(PlanetPlan plan, List<XZ> landAt) : base(plan.Seed)
        {
            this.plan = plan;
            this.landAt = landAt;
        }

        public override int[] GenLayer(int xCoord, int zCoord, int sizeX, int sizeZ)
        {
            // Places the game or another mod needs dry ground at, such as story locations.
            if (forcedCount != landAt.Count)
            {
                var set = new HashSet<long>();
                int n = landAt.Count;
                for (int i = 0; i < n; i++) set.Add(Key(landAt[i].X, landAt[i].Z));
                forced = set;
                forcedCount = n;
            }
            int scale = TerraGenConfig.oceanMapScale;
            var result = new int[sizeX * sizeZ];
            for (int z = 0; z < sizeZ; z++)
                for (int x = 0; x < sizeX; x++)
                {
                    int px = xCoord + x, pz = zCoord + z;
                    result[z * sizeX + x] = forced.Contains(Key(px, pz)) ? 0 : (int)Math.Round(plan.At(px * scale, pz * scale).Ocean);
                }
            return result;
        }

        static long Key(int x, int z) => ((long)x << 32) ^ (uint)z;
    }
}

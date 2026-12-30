using System;
using OverhaulCore.Planet;
using Vintagestory.API.Datastructures;
using WorldLayout.Plan;

namespace WorldLayout.Start
{
    /// <summary>Finds a good place to start, from the plan alone.</summary>
    static class StartFinder
    {
        /// <summary>The world's default start: the kind of land and climate the world settings ask for.</summary>
        public static (int X, int Z) Default(PlanetPlan plan, ITreeAttribute config)
        {
            // The game's own starting climates, in degrees C.
            (float min, float max) = config.GetString("startingClimate") switch
            {
                "hot" => (28f, 32f), "warm" => (19f, 23f), "cool" => (-5f, 1f), "icy" => (-15f, -10f), _ => (6f, 14f)
            };
            string land = config.GetString("planetStart", "mainland");
            var random = new PlanRandom(plan.Seed, 300);
            (int, int) best = (plan.SizeX / 2, plan.SizeZ / 2);
            float bestScore = float.MinValue;
            for (int n = 0; n < 20000; n++)
            {
                int x = random.Int(plan.SizeX), z = random.Int(plan.SizeZ);
                var p = plan.At(x, z);
                if (!p.IsLand || p.Landmass == 0) continue;
                var type = plan.Landmasses[p.Landmass - 1].Type;
                if (type == LandType.Polar) continue;
                float score = 0;
                bool wanted = land switch
                {
                    "island" => type == LandType.Island,
                    "archipelago" => type == LandType.Archipelago || type == LandType.OceanIsland,
                    "any" => true,
                    _ => type == LandType.Compact || type == LandType.Broken
                };
                if (!wanted) score -= 40;
                // Climate comes first: a spot outside the range loses 2 points per degree.
                float off = Math.Max(0, Math.Max(min - p.Temperature, p.Temperature - max));
                score -= off * 2;
                score += Fair(p, plan.SizeZ);
                if (score > bestScore) { bestScore = score; best = (x, z); }
            }
            return best;
        }

        /// <summary>The best start near a spot picked on the map, or null when there is only sea or polar ice around it.</summary>
        public static (int X, int Z)? Near(PlanetPlan plan, double x, double z)
        {
            (int, int)? best = null;
            float bestScore = float.MinValue;
            // One click on the map covers about a thousand blocks, so stay close to it.
            double reach = plan.SizeZ / 60.0;
            for (int n = 0; n < 1500; n++)
            {
                double r = reach * Math.Sqrt(n / 1500.0), a = n * 2.399963;
                double px = x + r * Math.Cos(a), pz = z + r * Math.Sin(a);
                if (px < 0 || pz < 0 || px >= plan.SizeX || pz >= plan.SizeZ) continue;
                var p = plan.At(px, pz);
                if (!p.IsLand || p.Shore < 40 || (p.Landmass > 0 && plan.Landmasses[p.Landmass - 1].Type == LandType.Polar)) continue;
                float score = Fair(p, plan.SizeZ) * 0.5f - (float)(r / reach) * 4;
                if (score > bestScore) { bestScore = score; best = ((int)px, (int)pz); }
            }
            return best;
        }

        /// <summary>Not in a range or on the beach, but within reach of the sea, and with rain enough to farm.</summary>
        static float Fair(in PlanetSpot p, int sizeZ)
        {
            float score = 0;
            if (p.Mountain > 0.25f) score -= (p.Mountain - 0.25f) * 14;
            if (p.Shore < 300) score -= (300 - p.Shore) / 40;
            float far = sizeZ * 0.01f;
            if (p.Shore > far) score -= Math.Min(4, (p.Shore - far) / far);
            score -= Math.Abs(p.Rain - 0.55f) * 8;
            return score;
        }
    }
}

using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverFishing
{
    /// <summary>
    /// What the water round a place is like for fishing. Read from the blocks, so any water with a current counts:
    /// vanilla flowing water, rapid water, and the rivers of River Currents.
    /// </summary>
    public class RiverSpot
    {
        private const int Radius = 10, RapidsReach = 8, RapidsDrop = 3;
        private const float RapidsPush = 0.003f, CalmPush = 0.001f;
        // A bucket poured down a hill is not a river.
        private const int MinRunning = 20, MinRapids = 4, OpenWater = 150;

        /// <summary>Codes of what makes it good: pool, shelter, mouth, deep. Lang keys riverfishing:spot-*.</summary>
        public readonly List<string> Kinds = new List<string>();
        public bool InWater, Fresh, River;
        public int Depth;
        public float Bonus = 1;

        public static RiverSpot Read(IBlockAccessor ba, BlockPos at)
        {
            var spot = new RiverSpot();
            var surface = at.Copy();
            if (!IsWater(ba, surface)) surface.Down();
            if (!IsWater(ba, surface)) return spot;
            while (surface.Y < at.Y + 32 && IsWater(ba, surface.UpCopy())) surface.Up();

            spot.InWater = true;
            spot.Fresh = ba.GetBlock(surface, BlockLayersAccess.Fluid).LiquidCode == "water";
            var pos = surface.Copy();
            while (spot.Depth < 12 && IsWater(ba, pos))
            {
                spot.Depth++;
                pos.Down();
            }

            int running = 0, rapids = 0, still = 0;
            var flow = new Vec3f();
            for (int dx = -Radius; dx <= Radius; dx++)
            {
                for (int dz = -Radius; dz <= Radius; dz++)
                {
                    int distSq = dx * dx + dz * dz;
                    if (distSq > Radius * Radius) continue;
                    for (int dy = 0; dy <= RapidsDrop; dy++)
                    {
                        pos.Set(surface.X + dx, surface.Y + dy, surface.Z + dz);
                        if (!IsWater(ba, pos)) continue;
                        Vec3f push = PushAt(ba, pos);
                        float strength = Strength(push);
                        if (strength >= RapidsPush && distSq <= RapidsReach * RapidsReach) rapids++;
                        if (strength > 0) running++;
                        else if (dy == 0) still++;
                        if (dy == 0 && distSq <= 9) flow.Add(push.X, 0, push.Z);
                    }
                }
            }
            spot.River = running >= MinRunning;
            float here = Strength(PushAt(ba, surface));

            if (rapids >= MinRapids && here < CalmPush && spot.Depth >= 2) spot.Add("pool", 0.6f);
            else if (spot.River && here == 0 && still >= OpenWater) spot.Add("mouth", 0.4f);
            if (spot.River && IsSheltered(ba, surface, flow)) spot.Add("shelter", 0.3f);
            if (spot.River && spot.Depth >= 4) spot.Add("deep", 0.2f);
            return spot;
        }

        private void Add(string kind, float bonus)
        {
            Kinds.Add(kind);
            Bonus *= 1 + bonus * RiverFishingModSystem.Config.SpotBonus;
        }

        /// <summary>True behind a rock: something solid up to three blocks upstream, with the river running past on both sides.</summary>
        private static bool IsSheltered(IBlockAccessor ba, BlockPos surface, Vec3f flow)
        {
            float strongest = Strength(flow);
            if (strongest <= 0) return false;
            int stepX = (int)Math.Round(flow.X / strongest), stepZ = (int)Math.Round(flow.Z / strongest);
            for (int n = 1; n <= 3; n++)
            {
                BlockPos rock = surface.AddCopy(-stepX * n, 0, -stepZ * n);
                if (IsWater(ba, rock)) continue;
                return RunsPast(ba, rock, -stepZ, stepX) && RunsPast(ba, rock, stepZ, -stepX);
            }
            return false;
        }

        private static bool RunsPast(IBlockAccessor ba, BlockPos rock, int dirX, int dirZ)
        {
            for (int n = 1; n <= 4; n++)
            {
                if (Strength(PushAt(ba, rock.AddCopy(dirX * n, 0, dirZ * n))) > 0) return true;
            }
            return false;
        }

        public static bool IsWater(IBlockAccessor ba, BlockPos pos)
        {
            Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            return fluid.Id != 0 && fluid.IsLiquid() && fluid.LiquidCode != "lava";
        }

        public static Vec3f PushAt(IBlockAccessor ba, BlockPos pos)
        {
            if (!IsWater(ba, pos) || ba.GetBlock(pos, BlockLayersAccess.Fluid) is not IBlockFlowing flowing || flowing.IsStill) return new Vec3f();
            FastVec3f push = flowing.GetPushVector(pos);
            return new Vec3f(push.X, 0, push.Z);
        }

        public static float Strength(Vec3f push) => Math.Max(Math.Abs(push.X), Math.Abs(push.Z));
    }
}

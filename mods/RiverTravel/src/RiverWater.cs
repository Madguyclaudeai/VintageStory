using System;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;

namespace RiverTravel
{
    /// <summary>Reads the current from the water blocks, so vanilla flowing water, rapid water and River Currents all count.</summary>
    public static class RiverWater
    {
        /// <summary>Push of the water at a position (per axis, as in the block's pushVector); zero for still water.</summary>
        public static Vec3d PushAt(IBlockAccessor ba, BlockPos pos)
        {
            Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (fluid.Id == 0 || !fluid.IsLiquid() || fluid is not IBlockFlowing flowing || flowing.IsStill) return new Vec3d();
            FastVec3f push = flowing.GetPushVector(pos);
            return new Vec3d(push.X, 0, push.Z);
        }

        /// <summary>Average push under a boat: its middle and a block and a half towards either end.</summary>
        public static Vec3d PushUnder(Entity boat)
        {
            IBlockAccessor ba = boat.World.BlockAccessor;
            var sum = new Vec3d();
            var pos = new BlockPos(boat.Pos.Dimension);
            double alongX = Math.Sin(boat.Pos.Yaw) * 1.5, alongZ = Math.Cos(boat.Pos.Yaw) * 1.5;
            for (int i = -1; i <= 1; i++)
            {
                pos.Set((int)Math.Floor(boat.Pos.X + alongX * i), (int)Math.Floor(boat.Pos.Y + 0.1), (int)Math.Floor(boat.Pos.Z + alongZ * i));
                sum.Add(PushAt(ba, pos));
            }
            return sum.Mul(1 / 3.0);
        }

        /// <summary>Strongest axis; a diagonal flow is no stronger than a straight one.</summary>
        public static double Strength(Vec3d push) => Math.Max(Math.Abs(push.X), Math.Abs(push.Z));

        public const double RapidsPush = 0.003;

        /// <summary>
        /// How fast that water carries a boat, in blocks per second: slow river 0.3, calm 0.7, vanilla flowing water 1.5,
        /// rapids 2.6. A raft paddles about 3, so rapids can still be fought upstream, slowly.
        /// </summary>
        public static Vec3d DriftSpeed(Vec3d push)
        {
            double strength = Strength(push);
            if (strength <= 0) return new Vec3d();
            double speed = Math.Min(strength * 1000, 2.6);
            double length = Math.Sqrt(push.X * push.X + push.Z * push.Z);
            return new Vec3d(push.X / length * speed, 0, push.Z / length * speed);
        }
    }
}

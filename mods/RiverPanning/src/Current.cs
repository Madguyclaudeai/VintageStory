using System;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace RiverPanning
{
    /// <summary>
    /// Reads moving water from the blocks themselves, so any water with a current counts: vanilla flowing water,
    /// rapid water, or the rivers of River Currents.
    /// </summary>
    public static class Current
    {
        /// <summary>Horizontal push of the water at a position, or zero where it is still, frozen or absent.</summary>
        public static Vec3f PushAt(IBlockAccessor ba, BlockPos pos)
        {
            Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            if (fluid.Id == 0 || !fluid.IsLiquid() || fluid.LiquidCode == "lava") return Vec3f.Zero;
            if (fluid is not IBlockFlowing flowing || flowing.IsStill) return Vec3f.Zero;
            FastVec3f push = flowing.GetPushVector(pos);
            return new Vec3f(push.X, 0, push.Z);
        }

        /// <summary>Strongest axis of a push vector; a diagonal flow is no stronger than a straight one.</summary>
        public static float Strength(Vec3f push) => Math.Max(Math.Abs(push.X), Math.Abs(push.Z));

        /// <summary>Unit step along a flow, one of eight directions.</summary>
        public static Vec2i Step(Vec3f push) => new Vec2i(Math.Sign(push.X), Math.Sign(push.Z));
    }
}

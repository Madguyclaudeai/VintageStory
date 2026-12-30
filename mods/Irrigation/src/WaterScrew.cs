using System;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Vintagestory.GameContent.Mechanics;

namespace Irrigation
{
    /// <summary>Placement and axle connections come from vanilla's (item-lifting) Archimedes screw; it just never joins chutes.</summary>
    public class BlockWaterScrew : BlockArchimedesScrew, IBlockItemFlow
    {
        bool IBlockItemFlow.HasItemFlowConnectorAt(BlockFacing facing) => false;

        /// <summary>The side the outlet opens to, or null for a plain segment.</summary>
        public BlockFacing Outlet
        {
            get
            {
                string type = Variant["type"];
                return type.StartsWith("ported-") ? BlockFacing.FromCode(type.Substring(7)) : null;
            }
        }
    }

    /// <summary>The outlet segment does the work: with water at the foot of the stack and enough speed, it fills the channel in front of it.</summary>
    public class BlockEntityWaterScrew : BlockEntity, IWaterLift
    {
        /// <summary>For the console test, which has no axle: pretend the screw turns at this speed.</summary>
        public static float TestSpeed = -1;

        public bool Running { get; private set; }
        string problem = "screw-nowater";

        BlockWaterScrew Screw => (BlockWaterScrew)Block;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server && Screw.Outlet != null) RegisterGameTickListener(_ => Check(), 2000, api.World.Rand.Next(2000));
        }

        public bool Fills(BlockPos channel) => Running && channel.Equals(Pos.AddCopy(Screw.Outlet));

        public void Check()
        {
            string why = Problem();
            if (why == problem) return;
            bool was = Running;
            problem = why;
            Running = why == null;
            MarkDirty();
            if (was != Running) NotifyChannel();
        }

        string Problem()
        {
            IBlockAccessor ba = Api.World.BlockAccessor;
            BlockPos foot = Pos.Copy();
            int segments = 1;
            int max = IrrigationModSystem.Config.MaxScrewSegments;
            while (ba.GetBlock(foot.DownCopy(), BlockLayersAccess.Solid) is BlockWaterScrew)
            {
                foot.Down();
                if (++segments > max) return "screw-toohigh";
            }
            // Full water only: a trickle can't keep a screw supplied.
            if (!FullWater(ba, foot) && !FullWater(ba, foot.DownCopy())) return "screw-nowater";
            BEBehaviorMPBase mp = GetBehavior<BEBehaviorMPBase>();
            float speed = TestSpeed >= 0 ? TestSpeed : Math.Abs((mp?.Network?.Speed ?? 0) * (mp?.GearedRatio ?? 0));
            return speed < IrrigationModSystem.Config.MinScrewSpeed ? "screw-slow" : null;
        }

        static bool FullWater(IBlockAccessor ba, BlockPos pos)
        {
            // Screws let water into their own cell, one level lower than the source beside it.
            Block b = ba.GetBlock(pos, BlockLayersAccess.Fluid);
            return b.LiquidCode == "water" && b.LiquidLevel >= 6;
        }

        void NotifyChannel() => Api.ModLoader.GetModSystem<ChannelNetwork>().Changed(Pos.AddCopy(Screw.Outlet));

        public override void OnBlockRemoved()
        {
            if (Api.Side == EnumAppSide.Server && Running) { Running = false; NotifyChannel(); }
            base.OnBlockRemoved();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetBool("running", Running);
            tree.SetString("problem", problem ?? "");
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldAccessForResolve)
        {
            base.FromTreeAttributes(tree, worldAccessForResolve);
            Running = tree.GetBool("running");
            problem = tree.GetString("problem");
            if (problem == "") problem = null;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            if (Screw.Outlet == null)
            {
                BlockPos p = Pos.UpCopy();
                while (Api.World.BlockAccessor.GetBlock(p) is BlockWaterScrew s)
                {
                    if (s.Outlet != null)
                    {
                        Api.World.BlockAccessor.GetBlockEntity<BlockEntityWaterScrew>(p)?.GetBlockInfo(forPlayer, dsc);
                        return;
                    }
                    p.Up();
                }
                dsc.AppendLine(Lang.Get("irrigation:screw-notop"));
                return;
            }
            dsc.AppendLine(Running ? Lang.Get("irrigation:screw-running") : Lang.Get("irrigation:" + (problem ?? "screw-slow"), IrrigationModSystem.Config.MaxScrewSegments));
        }
    }
}

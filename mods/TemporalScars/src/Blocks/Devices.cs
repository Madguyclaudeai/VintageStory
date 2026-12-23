using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent.Mechanics;

namespace TemporalScars
{
    /// <summary>Holds time steady around it, for good. It needs no fuel.</summary>
    public class BlockAnchor : Block { }

    public class BlockEntityAnchor : BlockEntity
    {
        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) ScarSystem.Server?.SetAnchor(Pos, true);
        }

        public override void OnBlockRemoved()
        {
            base.OnBlockRemoved();
            if (Api?.Side == EnumAppSide.Server) ScarSystem.Server?.SetAnchor(Pos, false);
        }
    }

    /// <summary>What condensers and engines have in common: they draw on a caged heart close by.</summary>
    public static class Harness
    {
        /// <summary>Three blocks clear of the cage.</summary>
        public const int Reach = Cage.Radius + 3;

        public static bool HasPower(ICoreAPI api, BlockPos pos) => ScarSystem.For(api)?.ScarByHeart(pos, Reach)?.Contained == true;

        public static void Placed(IWorldAccessor world, IPlayer player, BlockPos pos)
        {
            if (world.Side == EnumAppSide.Server && player != null && HasPower(world.Api, pos)) ScarSystem.Server.Learn(player, "process:temporalscar", "harnessed", "yes");
        }

        public static void Describe(ICoreAPI api, BlockPos pos, StringBuilder dsc) => dsc.AppendLine(Lang.Get(HasPower(api, pos) ? "temporalscars:harness-on" : "temporalscars:harness-off"));
    }

    public class BlockCondenser : Block
    {
        public override bool DoPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ItemStack byItemStack)
        {
            if (!base.DoPlaceBlock(world, byPlayer, blockSel, byItemStack)) return false;
            Harness.Placed(world, byPlayer, blockSel.Position);
            return true;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            return (world.BlockAccessor.GetBlockEntity(blockSel.Position) as BlockEntityCondenser)?.Take(byPlayer) == true || base.OnBlockInteractStart(world, byPlayer, blockSel);
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[] { new WorldInteraction { ActionLangCode = "temporalscars:help-takegears", MouseButton = EnumMouseButton.Right } };
        }
    }

    /// <summary>Slowly makes temporal gears out of a caged heart, also while nobody is near, until it is full.</summary>
    public class BlockEntityCondenser : BlockEntity
    {
        private const int Full = 8;

        private double gears;
        private double lastDays;

        public int Ready => (int)gears;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            if (lastDays == 0) lastDays = api.World.Calendar.TotalDays;
            RegisterGameTickListener(_ => Update(), 5000);
        }

        public void Update()
        {
            double now = Api.World.Calendar.TotalDays, passed = now - lastDays;
            lastDays = now;
            if (passed <= 0 || gears >= Full || !Harness.HasPower(Api, Pos)) return;
            gears = Math.Min(Full, gears + passed / Math.Max(0.01, ScarSystem.Server.Config.CondenserDaysPerGear));
            MarkDirty();
        }

        public bool Take(IPlayer player)
        {
            if (Ready == 0) return false;
            if (Api.Side == EnumAppSide.Client) return true;
            var stack = new ItemStack(Api.World.GetItem(new AssetLocation("gear-temporal")), Ready);
            gears -= Ready;
            if (!player.InventoryManager.TryGiveItemstack(stack, true)) Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 1, 0.5));
            Api.World.PlaySoundAt(new AssetLocation("sounds/effect/latch"), Pos, 0);
            MarkDirty();
            return true;
        }

        public override void OnBlockBroken(IPlayer byPlayer = null)
        {
            if (Ready > 0 && Api.Side == EnumAppSide.Server) Api.World.SpawnItemEntity(new ItemStack(Api.World.GetItem(new AssetLocation("gear-temporal")), Ready), Pos.ToVec3d().Add(0.5, 0.5, 0.5));
            base.OnBlockBroken(byPlayer);
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            Harness.Describe(Api, Pos, dsc);
            dsc.AppendLine(Lang.Get("temporalscars:condenser-ready", Ready, Full));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("gears", gears);
            tree.SetDouble("lastDays", lastDays);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            gears = tree.GetDouble("gears");
            lastDays = tree.GetDouble("lastDays");
        }
    }

    /// <summary>Turns an axle with the power of a caged heart.</summary>
    public class BlockEngine : BlockMPBase, IMPPowered
    {
        private BlockFacing outFacing;

        public override void OnLoaded(ICoreAPI api)
        {
            outFacing = BlockFacing.FromCode(Variant["side"]).Opposite;
            base.OnLoaded(api);
        }

        public override void DidConnectAt(IWorldAccessor world, BlockPos pos, BlockFacing face) { }

        public override bool HasMechPowerConnectorAt(IWorldAccessor world, BlockPos pos, BlockFacing face, BlockMPBase forBlock) => face == outFacing;

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            var pos = blockSel.Position;
            foreach (var face in BlockFacing.HORIZONTALS)
            {
                var beside = pos.AddCopy(face);
                if (world.BlockAccessor.GetBlock(beside) is not IMechanicalPowerBlock axle || axle is IMPPowered || !axle.HasMechPowerConnectorAt(world, beside, face.Opposite, this)) continue;
                world.BlockAccessor.SetBlock(world.GetBlock(CodeWithVariant("side", face.Opposite.Code)).Id, pos);
                axle.DidConnectAt(world, beside, face.Opposite);
                WasPlaced(world, pos, face);
                Harness.Placed(world, byPlayer, pos);
                return true;
            }
            if (!base.TryPlaceBlock(world, byPlayer, itemstack, blockSel, ref failureCode)) return false;
            WasPlaced(world, pos, null);
            Harness.Placed(world, byPlayer, pos);
            return true;
        }
    }

    /// <summary>The engine's axle: as fast as a windmill in a gale, and it never slows down.</summary>
    public class BEBehaviorEngineRotor : BEBehaviorMPRotor
    {
        private bool powered;

        public BEBehaviorEngineRotor(BlockEntity blockentity) : base(blockentity) { }

        protected override AssetLocation Sound => null;
        protected override float Resistance => 0.1f;
        protected override double AccelerationFactor => 0.05;
        protected override float TargetSpeed => powered ? 0.6f : 0;
        protected override float TorqueFactor => powered ? 4f : 0;

        public override void Initialize(ICoreAPI api, JsonObject properties)
        {
            powered = Harness.HasPower(api, Blockentity.Pos);
            base.Initialize(api, properties);
            Blockentity.RegisterGameTickListener(_ => powered = Harness.HasPower(Api, Blockentity.Pos), 2000);
        }

        protected override CompositeShape GetShape()
        {
            var shape = Block.Shape.Clone();
            shape.Base = new AssetLocation("temporalscars:block/engine-axle");
            return shape;
        }

        /// <summary>Only the axle turns; the housing is an ordinary block.</summary>
        public override bool OnTesselation(ITerrainMeshPool mesher, ITesselatorAPI tesselator)
        {
            base.OnTesselation(mesher, tesselator);
            return false;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder sb)
        {
            base.GetBlockInfo(forPlayer, sb);
            Harness.Describe(Api, Blockentity.Pos, sb);
        }
    }
}

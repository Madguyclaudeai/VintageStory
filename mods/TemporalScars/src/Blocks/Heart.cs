using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace TemporalScars
{
    /// <summary>The epicentre of a scar. It can't be broken, only caged.</summary>
    public class BlockHeart : Block
    {
        public override void OnBlockBroken(IWorldAccessor world, BlockPos pos, IPlayer byPlayer, float dropQuantityMultiplier = 1)
        {
            if (byPlayer == null || byPlayer.WorldData.CurrentGameMode == EnumGameMode.Creative) base.OnBlockBroken(world, pos, byPlayer, dropQuantityMultiplier);
        }

        public override void OnBlockExploded(IWorldAccessor world, BlockPos pos, BlockPos explosionCenter, EnumBlastType blastType, string ignitedByPlayerUid) { }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            BlockCage.ShowMissing(api, byPlayer, blockSel.Position);
            return true;
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[] { new WorldInteraction { ActionLangCode = "temporalscars:help-showcage", MouseButton = EnumMouseButton.Right } };
        }
    }

    /// <summary>Notices when the cage around it is closed or broken open.</summary>
    public class BlockEntityHeart : BlockEntity
    {
        private int[] missing = { 0, 0, 0 };
        private SimpleParticleProperties sparks;

        public bool Contained { get; private set; }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) RegisterGameTickListener(_ => CheckCage(), 2000);
            else
            {
                sparks = new SimpleParticleProperties(2, 5, ColorUtil.ToRgba(200, 90, 220, 190), new Vec3d(), new Vec3d(5, 5, 5), new Vec3f(-0.2f, -0.2f, -0.2f), new Vec3f(0.4f, 0.4f, 0.4f), 1.2f, 0, 0.1f, 0.35f, EnumParticleModel.Quad)
                {
                    VertexFlags = 200,
                    WithTerrainCollision = false,
                    OpacityEvolve = EvolvingNatFloat.create(EnumTransformFunction.LINEAR, -180)
                };
                RegisterGameTickListener(OnClientTick, 60);
            }
        }

        public void CheckCage()
        {
            var now = Cage.CountMissing(Api.World.BlockAccessor, Pos);
            if (now == null) return;
            bool contained = now.Sum() == 0;
            if (contained == Contained && now.SequenceEqual(missing)) return;
            missing = now;
            Contained = contained;
            MarkDirty(true);
            var scars = ScarSystem.Server;
            var scar = scars?.ScarAt(Pos.X, Pos.Z);
            // Hearts placed in creative mode away from a scar have nothing to calm.
            if (scar != null && scar.HeartY == Pos.Y && scar.X == Pos.X && scar.Z == Pos.Z) scars.SetContained(scar, contained);
        }

        private void OnClientTick(float dt)
        {
            if (Contained && Api.World.Rand.NextDouble() < 0.8) return;
            // Drawn in from all around.
            for (int i = 0; i < 3; i++)
            {
                double x = Api.World.Rand.NextDouble() * 6 - 3, y = Api.World.Rand.NextDouble() * 6 - 3, z = Api.World.Rand.NextDouble() * 6 - 3;
                sparks.MinQuantity = 1;
                sparks.AddQuantity = 0;
                sparks.MinPos.Set(Pos.X + 0.5 + x, Pos.Y + 0.5 + y, Pos.Z + 0.5 + z);
                sparks.AddPos.Set(0, 0, 0);
                sparks.MinVelocity.Set((float)(-x / 1.2), (float)(-y / 1.2), (float)(-z / 1.2));
                sparks.AddVelocity.Set(0, 0, 0);
                Api.World.SpawnParticles(sparks);
            }
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            if (Contained) { dsc.AppendLine(Lang.Get("temporalscars:cage-closed")); return; }
            int total = Cage.Shell.Count, left = missing.Sum();
            if (left == 0 || left == total) { dsc.AppendLine(Lang.Get("temporalscars:cage-none")); return; }
            dsc.AppendLine(Lang.Get("temporalscars:cage-progress", 100 * (total - left) / total));
            dsc.AppendLine(Lang.Get("temporalscars:cage-missing", missing[(int)Cage.Part.Regulator], missing[(int)Cage.Part.Rib], missing[(int)Cage.Part.Panel]));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetBool("contained", Contained);
            for (int i = 0; i < 3; i++) tree.SetInt("missing" + i, missing[i]);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            Contained = tree.GetBool("contained");
            for (int i = 0; i < 3; i++) missing[i] = tree.GetInt("missing" + i);
        }
    }

    /// <summary>A rib, panel or regulator of the cage.</summary>
    public class BlockCage : Block
    {
        private const int HighlightSlot = 7301;
        private const int HighlightMs = 15000;

        public Cage.Part Part { get; private set; }

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Part = System.Enum.Parse<Cage.Part>(Variant["part"], true);
        }

        private static BlockPos HeartNear(BlockPos pos)
        {
            var scar = ScarSystem.Any?.ScarByHeart(pos, Cage.Radius + 3);
            return scar?.HeartPos;
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!byPlayer.InventoryManager.ActiveHotbarSlot.Empty) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            var heart = HeartNear(blockSel.Position);
            if (heart == null) return base.OnBlockInteractStart(world, byPlayer, blockSel);
            ShowMissing(api, byPlayer, heart);
            return true;
        }

        /// <summary>Marks the places that are still open for a while.</summary>
        public static void ShowMissing(ICoreAPI api, IPlayer player, BlockPos heart)
        {
            if (api.Side != EnumAppSide.Client) return;
            var places = new List<BlockPos>();
            var colors = new List<int>();
            Cage.CountMissing(api.World.BlockAccessor, heart, places, colors);
            api.World.HighlightBlocks(player, HighlightSlot, places, colors);
            api.World.RegisterCallback(_ => api.World.HighlightBlocks(player, HighlightSlot, new List<BlockPos>()), HighlightMs);
        }

        public override string GetPlacedBlockInfo(IWorldAccessor world, BlockPos pos, IPlayer forPlayer)
        {
            var info = new StringBuilder(base.GetPlacedBlockInfo(world, pos, forPlayer));
            var heart = HeartNear(pos);
            if (heart != null) (world.BlockAccessor.GetBlockEntity(heart) as BlockEntityHeart)?.GetBlockInfo(forPlayer, info);
            return info.ToString();
        }

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            return new[] { new WorldInteraction { ActionLangCode = "temporalscars:help-showcage", MouseButton = EnumMouseButton.Right, RequireFreeHand = true } };
        }
    }
}

using System.Collections.Generic;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace StoneAge
{
    /// <summary>
    /// The main block of a tent, tipi or lean-to. It holds the model; <see cref="BlockShelterPart"/> fills the other cells and
    /// passes everything on to it. Placing pitches the whole shelter in the direction the player looks.
    /// </summary>
    public class BlockShelter : Block, IMultiBlockColSelBoxes, IMultiBlockBlockProperties
    {
        public ShelterLayout Layout { get; private set; }
        public BlockFacing Side { get; private set; }
        bool canPackUp;

        public override void OnLoaded(ICoreAPI api)
        {
            base.OnLoaded(api);
            Side = BlockFacing.FromCode(Variant["side"]) ?? BlockFacing.NORTH;
            Layout = ShelterLayout.Load(api, Code, Attributes["layout"].AsString(Variant["type"]), Side);
            canPackUp = Attributes["canPackUp"].AsBool(true);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            BlockFacing look = SuggestedHVOrientation(byPlayer, blockSel)[0];
            return Pitch(world, byPlayer, itemstack, FrontAgainstSupport(world, blockSel.Position, look), look, ref failureCode);
        }

        /// <summary>
        /// A shelter that leans on a tree goes up against it wherever the player points: at the ground before it, or at the trunk.
        /// </summary>
        public BlockPos FrontAgainstSupport(IWorldAccessor world, BlockPos aimed, BlockFacing look)
        {
            if (Layout.Support == null || world.GetBlock(CodeWithVariant("side", look.Opposite.Code)) is not BlockShelter shelter) return aimed;
            for (int down = 0; down <= 2; down++)
            {
                for (int back = 0; back < BackSteps; back++)
                {
                    BlockPos front = aimed.DownCopy(down).AddCopy(look, -back);
                    if (!world.BlockAccessor.GetBlock(front.DownCopy()).SideSolid[BlockFacing.UP.Index]) continue;
                    if (shelter.HasSupport(world.BlockAccessor, front)) return front;
                }
            }
            return aimed;
        }

        const int BackSteps = 2;

        bool HasSupport(IBlockAccessor ba, BlockPos front)
            => Layout.Support == null || ba.GetBlock(front.AddCopy(Layout.Support)).SideSolid[Side.Index];

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            if (world.Side == EnumAppSide.Server && !HasSupport(world.BlockAccessor, pos.AddCopy(-Layout.Controller.X, -Layout.Controller.Y, -Layout.Controller.Z))) world.BlockAccessor.BreakBlock(pos, null);
        }

        /// <summary>Pitches the shelter with the middle of its entrance at <paramref name="front"/>, reaching away in the direction of <paramref name="look"/>.</summary>
        public bool Pitch(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockPos front, BlockFacing look, ref string failureCode)
        {
            if (world.GetBlock(CodeWithVariant("side", look.Opposite.Code)) is not BlockShelter shelter) return false;
            ShelterLayout layout = shelter.Layout;
            IBlockAccessor ba = world.BlockAccessor;
            if (!shelter.HasSupport(ba, front))
            {
                failureCode = "stoneage-nosupport";
                return false;
            }

            var parts = new List<(BlockPos pos, Block block)>();
            var clear = new List<BlockPos>();
            foreach (ShelterCell cell in layout.Cells)
            {
                BlockPos pos = front.AddCopy(cell.X, cell.Y, cell.Z);
                if (byPlayer != null && !world.Claims.TryAccess(byPlayer, pos, EnumBlockAccessFlags.BuildOrBreak))
                {
                    byPlayer.InventoryManager.ActiveHotbarSlot?.MarkDirty();
                    failureCode = "claimed";
                    return false;
                }

                bool isController = cell.X == layout.Controller.X && cell.Y == layout.Controller.Y && cell.Z == layout.Controller.Z;
                Block present = ba.GetBlock(pos);
                if (!present.IsReplacableBy(this) || ba.GetBlock(pos, BlockLayersAccess.Fluid).IsLiquid())
                {
                    // The foot of a wall may be dug into a bank
                    if (cell.IsWall && cell.Y == 0 && !isController && present.SideSolid.All) continue;
                    failureCode = "stoneage-noroom";
                    return false;
                }
                if (cell.Y == 0 && !cell.IsWall && !ba.GetBlock(pos.DownCopy()).SideSolid[BlockFacing.UP.Index])
                {
                    failureCode = "stoneage-uneven";
                    return false;
                }
                if (cell.IsWall && world.GetIntersectingEntities(pos, cell.Boxes, (Entity e) => e.IsInteractable).Length > 0)
                {
                    failureCode = "entityintersecting";
                    return false;
                }

                if (present.Id != 0) clear.Add(pos);
                if (cell.IsInside || isController) continue;
                Block part = BlockShelterPart.For(world, Code.Domain, cell.X - layout.Controller.X, cell.Y - layout.Controller.Y, cell.Z - layout.Controller.Z);
                if (part == null) return false;
                parts.Add((pos, part));
            }

            // Grass, flowers and snow lie flat under the shelter
            foreach (BlockPos pos in clear) ba.SetBlock(0, pos);
            ba.SetBlock(shelter.BlockId, front.AddCopy(layout.Controller), itemstack);
            foreach ((BlockPos pos, Block block) in parts) ba.SetBlock(block.BlockId, pos);
            return true;
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            base.OnBlockRemoved(world, pos);
            IBlockAccessor ba = world.BlockAccessor;
            foreach (ShelterCell cell in Layout.Cells)
            {
                if (cell.IsInside) continue;
                BlockPos at = pos.AddCopy(cell.X - Layout.Controller.X, cell.Y - Layout.Controller.Y, cell.Z - Layout.Controller.Z);
                if (ba.GetBlock(at) is BlockShelterPart part && part.GetControlBlockPos(at).Equals(pos)) ba.SetBlock(0, at);
            }
        }

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!canPackUp || !byPlayer.Entity.Controls.ShiftKey || !byPlayer.InventoryManager.ActiveHotbarSlot.Empty)
            {
                return base.OnBlockInteractStart(world, byPlayer, blockSel);
            }
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.BuildOrBreak)) return false;
            if (world.Side == EnumAppSide.Server) PackUp(world, byPlayer, blockSel.Position);
            return true;
        }

        void PackUp(IWorldAccessor world, IPlayer byPlayer, BlockPos pos)
        {
            ItemStack stack = OnPickBlock(world, pos);
            world.PlaySoundAt(Sounds.Break, pos, 0);
            world.BlockAccessor.SetBlock(0, pos);
            if (!byPlayer.InventoryManager.TryGiveItemstack(stack, true)) world.SpawnItemEntity(stack, byPlayer.Entity.Pos.XYZ);
        }

        public override ItemStack OnPickBlock(IWorldAccessor world, BlockPos pos)
            => new ItemStack(world.GetBlock(CodeWithVariant("side", "north")));

        public override WorldInteraction[] GetPlacedBlockInteractionHelp(IWorldAccessor world, BlockSelection selection, IPlayer forPlayer)
        {
            WorldInteraction[] help = base.GetPlacedBlockInteractionHelp(world, selection, forPlayer);
            if (!canPackUp) return help;
            var list = new List<WorldInteraction>
            {
                new WorldInteraction { ActionLangCode = "stoneage:blockhelp-packup", HotKeyCode = "shift", MouseButton = EnumMouseButton.Right, RequireFreeHand = true }
            };
            list.AddRange(help);
            return list.ToArray();
        }

        // Rooms: walls and entrance close the room. A lean-to is open.
        int Retention(EnumRetentionType type) => Layout.Enclosed && type == EnumRetentionType.Heat ? 1 : 0;

        static readonly Cuboidf[] NoBoxes = new Cuboidf[0];
        Cuboidf[] BoxesAt(Vec3i fromController) => Layout.CellAt(fromController)?.Boxes ?? NoBoxes;

        public override Cuboidf[] GetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos) => BoxesAt(Vec3i.Zero);
        public override Cuboidf[] GetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos) => BoxesAt(Vec3i.Zero);
        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type) => Retention(type);
        public override bool CanAttachBlockAt(IBlockAccessor blockAccessor, Block block, BlockPos pos, BlockFacing blockFace, Cuboidi attachmentArea = null) => false;

        public Cuboidf[] MBGetCollisionBoxes(IBlockAccessor blockAccessor, BlockPos pos, Vec3i offsetInv) => BoxesAt(-offsetInv);
        public Cuboidf[] MBGetSelectionBoxes(IBlockAccessor blockAccessor, BlockPos pos, Vec3i offsetInv) => BoxesAt(-offsetInv);
        public int MBGetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type, Vec3i offsetInv) => Retention(type);
        public bool MBCanAttachBlockAt(IBlockAccessor blockAccessor, Block block, BlockPos pos, BlockFacing blockFace, Cuboidi attachmentArea, Vec3i offsetInv) => false;
        public float MBGetLiquidBarrierHeightOnSide(BlockFacing face, BlockPos pos, Vec3i offsetInv) => 0;
        public JsonObject MBGetAttributes(IBlockAccessor blockAccessor, BlockPos pos) => Attributes;
    }
}

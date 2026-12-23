using System.Linq;
using Magic.Alchemy;
using Magic.Ley;
using Magic.Spells;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Energy
{
    /// <summary>Carries ley energy. Grows an arm toward everything it connects to.</summary>
    public class BlockLeyConduit : Block, ILeyConnectable
    {
        public bool ConnectsTo(BlockFacing face) => true;

        AssetLocation ShapeAt(IBlockAccessor accessor, BlockPos pos)
        {
            string arms = string.Concat(BlockFacing.ALLFACES.Where(f => accessor.GetBlock(pos.AddCopy(f)) is ILeyConnectable other && other.ConnectsTo(f.Opposite)).Select(f => f.Code[0]));
            return CodeWithVariant("arms", arms.Length == 0 ? "none" : arms);
        }

        public override bool TryPlaceBlock(IWorldAccessor world, IPlayer byPlayer, ItemStack itemstack, BlockSelection blockSel, ref string failureCode)
        {
            if (!CanPlaceBlock(world, byPlayer, blockSel, ref failureCode)) return false;
            return world.GetBlock(ShapeAt(world.BlockAccessor, blockSel.Position)).DoPlaceBlock(world, byPlayer, blockSel, itemstack);
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            base.OnNeighbourBlockChange(world, pos, neibpos);
            var block = world.GetBlock(ShapeAt(world.BlockAccessor, pos));
            if (block != null && block != this) world.BlockAccessor.ExchangeBlock(block.Id, pos);
        }

        public override void OnBlockPlaced(IWorldAccessor world, BlockPos blockPos, ItemStack byItemStack = null)
        {
            base.OnBlockPlaced(world, blockPos, byItemStack);
            Changed(world);
        }

        public override void OnBlockRemoved(IWorldAccessor world, BlockPos pos)
        {
            base.OnBlockRemoved(world, pos);
            Changed(world);
        }

        internal static void Changed(IWorldAccessor world)
        {
            if (world.Side == EnumAppSide.Server) world.Api.ModLoader.GetModSystem<LeyNetworks>()?.Changed();
        }
    }

    /// <summary>Stands on ley crystal and draws from it.</summary>
    public class BlockLeyTap : Block, ILeyConnectable
    {
        public bool ConnectsTo(BlockFacing face) => face != BlockFacing.DOWN;

        /// <summary>Share of the energy this tap gets out of a line.</summary>
        public double Efficiency => Attributes?["efficiency"].AsDouble(0.5) ?? 0.5;

        static bool OnCrystal(IBlockAccessor accessor, BlockPos pos) => accessor.GetBlock(pos.DownCopy()).Code?.PathStartsWith("leycrystal-") == true;

        public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode)
        {
            if (OnCrystal(world.BlockAccessor, blockSel.Position)) return base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode);
            failureCode = "magic-needsleycrystal";
            return false;
        }
    }

    /// <summary>A machine that runs on ley energy. Its block entity decides what a click does.</summary>
    public class BlockLeyDevice : Block, ILeyConnectable
    {
        public bool ConnectsTo(BlockFacing face) => face != BlockFacing.UP;

        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityRefiner refiner && world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use) && refiner.OnInteract(byPlayer)) return true;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntitySpellTable table && world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use) && table.OnInteract(byPlayer)) return true;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityCauldron cauldron && world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use) && cauldron.OnInteract(byPlayer)) return true;
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }
    }
}

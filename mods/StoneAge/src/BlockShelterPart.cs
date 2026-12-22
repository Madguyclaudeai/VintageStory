using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace StoneAge
{
    /// <summary>
    /// A cell of a shelter other than its main block. The game's own multiblock parts let light through, which would leave
    /// tents as bright inside as outside, so this is a block of its own.
    /// </summary>
    public class BlockShelterPart : BlockMultiblock
    {
        public static Block For(IWorldAccessor world, string domain, int dx, int dy, int dz)
            => world.GetBlock(CodeFor(domain, new Vec3i(dx, dy, dz)));

        static AssetLocation CodeFor(string domain, Vec3i offset)
            => new AssetLocation(domain, "shelterpart-" + Part(offset.X) + "-" + Part(offset.Y) + "-" + Part(offset.Z));

        static string Part(int n) => n < 0 ? "n" + -n : n > 0 ? "p" + n : "0";

        // GetRetention in the base class asks for heat whatever it was asked for
        public override int GetRetention(BlockPos pos, BlockFacing facing, EnumRetentionType type)
            => api.World.BlockAccessor.GetBlock(GetControlBlockPos(pos)) is BlockShelter shelter ? shelter.MBGetRetention(pos, facing, type, OffsetInv) : 0;

        public override void OnBlockExploded(IWorldAccessor world, BlockPos pos, BlockPos explosionCenter, EnumBlastType blastType, string ignitedByPlayerUid)
        {
            BlockPos control = GetControlBlockPos(pos);
            if (world.BlockAccessor.GetBlock(control) is BlockShelter) world.BlockAccessor.BreakBlock(control, null);
            else base.OnBlockExploded(world, pos, explosionCenter, blastType, ignitedByPlayerUid);
        }

        public override AssetLocation GetRotatedBlockCode(int angle) => ((angle / 90 % 4 + 4) % 4) switch
        {
            1 => CodeFor(Code.Domain, new Vec3i(-Offset.Z, Offset.Y, Offset.X)),
            2 => CodeFor(Code.Domain, new Vec3i(-Offset.X, Offset.Y, -Offset.Z)),
            3 => CodeFor(Code.Domain, new Vec3i(Offset.Z, Offset.Y, -Offset.X)),
            _ => Code
        };
    }
}

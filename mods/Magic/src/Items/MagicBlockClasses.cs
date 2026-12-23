using System.Linq;
using Magic.Shaping;
using Magic.Creatures;
using Magic.Ley;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Items
{
    /// <summary>Glowing plants and small crystals: they stand on anything solid and fall off when it goes.</summary>
    public class BlockMagicGrowth : Block
    {
        static bool Stands(IBlockAccessor accessor, BlockPos pos)
        {
            var below = pos.DownCopy();
            return accessor.GetBlock(below).CanAttachBlockAt(accessor, null, below, BlockFacing.UP);
        }

        public override bool CanPlaceBlock(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel, ref string failureCode)
        {
            if (Stands(world.BlockAccessor, blockSel.Position)) return base.CanPlaceBlock(world, byPlayer, blockSel, ref failureCode);
            failureCode = "requiresolidground";
            return false;
        }

        public override void OnNeighbourBlockChange(IWorldAccessor world, BlockPos pos, BlockPos neibpos)
        {
            if (!Stands(world.BlockAccessor, pos)) world.BlockAccessor.BreakBlock(pos, null);
            else base.OnNeighbourBlockChange(world, pos, neibpos);
        }
    }

    /// <summary>The middle of a nexus. Touching it tells what collides here.</summary>
    public class BlockNexusHeart : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (byPlayer is IServerPlayer player)
            {
                var magic = api.ModLoader.GetModSystem<MagicModSystem>();
                var pos = blockSel.Position;
                const double reach = 40;
                var nexus = magic.Leylines?.NexusesBetween(pos.X - reach, pos.Z - reach, pos.X + reach, pos.Z + reach)
                    .OrderBy(n => (n.X - pos.X) * (n.X - pos.X) + (n.Z - pos.Z) * (n.Z - pos.Z)).FirstOrDefault();
                if (nexus != null && api.ModLoader.GetModSystem<LeyShaping>().TouchHeart(player, nexus, pos)) return true;
                string text = nexus == null ? Lang.GetL(player.LanguageCode, "magic:read-nothing")
                    : LeyText.Describe(player.LanguageCode, nexus, api.ModLoader.GetModSystem<MagicWorldgen>().Themes.For(nexus), magic.Leylines, api.ModLoader.GetModSystem<GuardianKeeper>().IsRestored(nexus));
                player.SendMessage(GlobalConstants.InfoLogChatGroup, text, EnumChatType.Notification);
                if (nexus != null) magic.Learn(player, "nexus:" + nexus.TierCode, "touched", 5);
            }
            return true;
        }
    }
}

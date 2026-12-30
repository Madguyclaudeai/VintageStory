using System;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;

namespace RoomsAndCellars
{
    /// <summary>Takes ice and snow by right click. The block is "icepit-empty" or "icepit-full".</summary>
    public class BlockIcePit : Block
    {
        public override bool OnBlockInteractStart(IWorldAccessor world, IPlayer byPlayer, BlockSelection blockSel)
        {
            if (!world.Claims.TryAccess(byPlayer, blockSel.Position, EnumBlockAccessFlags.Use)) return false;
            if (world.BlockAccessor.GetBlockEntity(blockSel.Position) is BlockEntityIcePit pit && pit.TryAdd(byPlayer)) return true;
            return base.OnBlockInteractStart(world, byPlayer, blockSel);
        }
    }

    public class BlockEntityIcePit : BlockEntity
    {
        private double meltsAtHours;

        private double HoursPerYear => Api.World.Calendar.DaysPerYear * Api.World.Calendar.HoursPerDay;
        private double HoursLeft => Math.Max(0, meltsAtHours - Api.World.Calendar.TotalHours);

        public bool HasIce => Api != null && HoursLeft > 0;

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side == EnumAppSide.Server) RegisterGameTickListener(_ => ShowFill(), 10000);
        }

        /// <summary>Adds one item from the player's hand. A full pit lasts a year.</summary>
        public bool TryAdd(IPlayer player)
        {
            ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
            double share = YearShare(slot?.Itemstack);
            if (share <= 0) return false;

            // Snowballs may round it up a little past full.
            int room = (int)Math.Ceiling((HoursPerYear - HoursLeft) / (share * HoursPerYear) - 0.01);
            int wanted = player.Entity.Controls.CtrlKey ? slot.StackSize : 1;
            int added = Math.Min(room, wanted);
            if (added <= 0)
            {
                (Api as ICoreClientAPI)?.TriggerIngameError(this, "icepitfull", Lang.Get("roomsandcellars:icepit-isfull"));
                return true;
            }
            if (Api.Side == EnumAppSide.Client) return true;

            Fill(added * share);
            if (player.WorldData.CurrentGameMode != EnumGameMode.Creative)
            {
                slot.TakeOut(added);
                slot.MarkDirty();
            }
            Api.World.PlaySoundAt(new AssetLocation("game:sounds/block/snow"), Pos, 0.5, player);
            return true;
        }

        /// <summary>Adds ice for part of a year, up to a full year.</summary>
        public void Fill(double shareOfYear)
        {
            double now = Api.World.Calendar.TotalHours;
            meltsAtHours = now + Math.Min(HoursPerYear, HoursLeft + shareOfYear * HoursPerYear);
            ShowFill();
            MarkDirty();
        }

        private static double YearShare(ItemStack stack)
        {
            string code = stack?.Collectible.FirstCodePart();
            return code switch
            {
                "packedglacierice" => 1 / 4.0,
                "lakeice" or "glacierice" => 1 / 8.0,
                "snowblock" or "meltablesnowblock" => 1 / 16.0,
                "snowball" => 1 / 64.0,
                _ => 0
            };
        }

        private void ShowFill()
        {
            Block shown = Api.World.GetBlock(Block.CodeWithVariant("fill", HasIce ? "full" : "empty"));
            if (shown != null && shown.Id != Block.Id) Api.World.BlockAccessor.ExchangeBlock(shown.Id, Pos);
        }

        public override void OnExchanged(Block block)
        {
            base.OnExchanged(block);
            Block = block;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            base.GetBlockInfo(forPlayer, dsc);
            int days = (int)Math.Ceiling(HoursLeft / Api.World.Calendar.HoursPerDay);
            dsc.AppendLine(days > 0 ? Lang.Get("roomsandcellars:icepit-days", days) : Lang.Get("roomsandcellars:icepit-empty"));
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("meltsAtHours", meltsAtHours);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor world)
        {
            base.FromTreeAttributes(tree, world);
            meltsAtHours = tree.GetDouble("meltsAtHours");
        }
    }
}

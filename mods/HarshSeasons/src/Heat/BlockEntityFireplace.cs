using System;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace HarshSeasons
{
    /// <summary>Holds one load of fuel and burns it slowly. RoomHeatSystem decides how hard it burns.</summary>
    public class BlockEntityFireplace : BlockEntityContainer, IRoomFire, IHeatSource
    {
        /// <summary>Seconds a piece of fuel burns in a firepit, per hour it lasts here. A load is eight pieces of firewood.</summary>
        private const float FirewoodSeconds = 24f;
        private const float FirewoodPerLoad = 8f;
        private const float MinBurnTemperature = 600f;

        private readonly InventoryGeneric inventory = new InventoryGeneric(1, "fireplace-0", null);
        private RoomHeatSystem heat;
        private double lastHours;
        private float hoursLeftOfPiece;

        // Shown in the tooltip; worked out on the server.
        private bool vented = true;
        private float holdHours, roomTemperature;
        private bool inRoom, openDoor;

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "fireplace";

        public bool Burning { get; private set; }
        public bool CanIgnite => !Burning && !Fuel.Empty;
        public BlockPos RoomPos => Pos.AddCopy((Block as BlockFireplace)?.Front ?? BlockFacing.NORTH);
        public float HeatPower => 3000f;
        public float SmokePower => 80f;
        public bool BurnsWhileAway => true;
        BlockPos IRoomFire.Pos => Pos;

        public ItemSlot Fuel => inventory[0];

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            heat = api.ModLoader.GetModSystem<RoomHeatSystem>();
            if (lastHours == 0) lastHours = api.World.Calendar.TotalHours;
            heat.AddFire(this);
            RegisterGameTickListener(_ => UpdateInfo(), 3000);
        }

        public bool OnInteract(IPlayer player)
        {
            ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;
            if (hand?.Itemstack == null) return false;
            float pieceHours = HoursPerPiece(hand.Itemstack);
            if (pieceHours <= 0 || (!Fuel.Empty && !Fuel.Itemstack.Equals(Api.World, hand.Itemstack, GlobalConstants.IgnoredStackAttributes))) return false;

            int room = (int)Math.Ceiling(LoadHours / pieceHours - 0.01) - Fuel.StackSize;
            int count = Math.Min(room, player.Entity.Controls.CtrlKey ? hand.StackSize : 1);
            if (count <= 0) return true;

            if (Api.Side == EnumAppSide.Server)
            {
                int moved = hand.TryPutInto(Api.World, Fuel, count);
                if (moved == 0) return false;
                hand.MarkDirty();
                Api.World.PlaySoundAt(new AssetLocation("sounds/block/planks"), Pos, 0, null, true, 16);
                MarkDirty(true);
            }
            return true;
        }

        private float LoadHours => Api.ModLoader.GetModSystem<HarshSeasonsModSystem>().Config.FireplaceLoadHours;

        /// <summary>Hours one piece of this burns at full heat, or 0 if it's no fuel for a fireplace.</summary>
        public float HoursPerPiece(ItemStack stack)
        {
            CombustibleProperties props = stack?.Collectible.GetCombustibleProperties(Api.World, stack, null);
            if (props == null || props.BurnTemperature < MinBurnTemperature || props.BurnDuration <= 0) return 0;
            return props.BurnDuration / FirewoodSeconds * LoadHours / FirewoodPerLoad;
        }

        public void Ignite()
        {
            if (Api.Side != EnumAppSide.Server || !CanIgnite) return;
            lastHours = Api.World.Calendar.TotalHours;
            SetBurning(true);
        }

        public void PutOut()
        {
            Api.World.PlaySoundAt(new AssetLocation("sounds/effect/extinguish"), Pos, 0, null, false, 16);
            SetBurning(false);
        }

        /// <param name="hours">Hours to burn, or NaN when not in a room and it has to keep its own time.</param>
        public void Burn(double hours, float intensity)
        {
            double now = Api.World.Calendar.TotalHours;
            if (double.IsNaN(hours)) hours = Math.Max(0, now - lastHours);
            lastHours = now;
            if (!Burning) return;

            double burn = hours * intensity;
            while (burn > 0)
            {
                if (hoursLeftOfPiece <= 0)
                {
                    if (Fuel.Empty)
                    {
                        SetBurning(false);
                        return;
                    }
                    hoursLeftOfPiece = HoursPerPiece(Fuel.Itemstack);
                    Fuel.TakeOut(1);
                    Fuel.MarkDirty();
                    MarkDirty(true);
                    if (hoursLeftOfPiece <= 0) continue;
                }
                float used = (float)Math.Min(burn, hoursLeftOfPiece);
                hoursLeftOfPiece -= used;
                burn -= used;
            }
        }

        private void SetBurning(bool burning)
        {
            Burning = burning;
            Block now = Api.World.GetBlock(Block.CodeWithVariant("state", burning ? "lit" : "unlit"));
            if (now != null && now.Id != Block.Id)
            {
                Api.World.BlockAccessor.ExchangeBlock(now.Id, Pos);
                Block = now;
            }
            MarkDirty(true);
        }

        public float GetHeatStrength(IWorldAccessor world, BlockPos heatSourcePos, BlockPos heatReceiverPos) => Burning ? 10f : 0f;

        private void UpdateInfo()
        {
            HeatedRoom room = heat.FindRoom(RoomPos);
            vented = Chimney.IsVented(Api.World.BlockAccessor, Pos);
            inRoom = room?.Envelope != null;
            if (inRoom)
            {
                roomTemperature = room.Temperature;
                holdHours = room.Envelope.HoldHours;
                openDoor = room.Envelope.OpenDoorFaces > 0;
            }
            MarkDirty();
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            float hours = hoursLeftOfPiece + (Fuel.Empty ? 0 : HoursPerPiece(Fuel.Itemstack) * Fuel.StackSize);
            if (!Fuel.Empty) dsc.AppendLine(Lang.Get("harshseasons:fireplace-fuel", Fuel.StackSize, Fuel.Itemstack.GetName()));
            if (hours > 0) dsc.AppendLine(Lang.Get("harshseasons:fireplace-hours", Math.Round(hours)));
            if (!vented) dsc.AppendLine(Lang.Get("harshseasons:fireplace-nochimney"));
            if (inRoom)
            {
                dsc.AppendLine(Lang.Get("harshseasons:fireplace-room", Math.Round(roomTemperature)));
                dsc.AppendLine(Lang.Get("harshseasons:fireplace-hold", Math.Round(holdHours, 1)));
                if (openDoor) dsc.AppendLine(Lang.Get("harshseasons:open-door"));
            }
            else if (Burning) dsc.AppendLine(Lang.Get("harshseasons:room-open"));
        }

        public override void OnBlockRemoved()
        {
            heat?.RemoveFire(this);
            base.OnBlockRemoved();
        }

        public override void OnBlockUnloaded()
        {
            heat?.RemoveFire(this);
            base.OnBlockUnloaded();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetBool("burning", Burning);
            tree.SetDouble("lastHours", lastHours);
            tree.SetFloat("pieceHours", hoursLeftOfPiece);
            tree.SetBool("vented", vented);
            tree.SetBool("inRoom", inRoom);
            tree.SetBool("openDoor", openDoor);
            tree.SetFloat("holdHours", holdHours);
            tree.SetFloat("roomTemperature", roomTemperature);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            Burning = tree.GetBool("burning");
            lastHours = tree.GetDouble("lastHours");
            hoursLeftOfPiece = tree.GetFloat("pieceHours");
            vented = tree.GetBool("vented", true);
            inRoom = tree.GetBool("inRoom");
            openDoor = tree.GetBool("openDoor");
            holdHours = tree.GetFloat("holdHours");
            roomTemperature = tree.GetFloat("roomTemperature");
        }
    }
}

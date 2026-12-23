using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace RiverPanning
{
    /// <summary>
    /// Pans the gravel and sand put into it for as long as water runs past. Counts game time, so what happened while
    /// nobody was near is caught up when the chunk loads. When it is empty or full it simply waits.
    /// </summary>
    public class BlockEntitySluiceBox : BlockEntityContainer
    {
        public const int PansPerBlock = 8;      // the same as a player gets from a full block
        private const int OutputSlots = 16;
        private const int TickMs = 3000;

        private readonly InventoryGeneric inventory;
        private double lastHours = -1;
        private double progress;                // blocks' worth of washing done, 0 to 1
        private float speed;                    // synced for the block info

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "sluicebox";
        public ItemSlot InputSlot => inventory[0];
        public IEnumerable<ItemSlot> OutputsInUse => inventory.Skip(1).Where(slot => !slot.Empty);

        public BlockEntitySluiceBox()
        {
            inventory = new InventoryGeneric(1 + OutputSlots, null, null, (id, inv) => id == 0 ? new ItemSlotPannable(inv) : new ItemSlotOutput(inv));
            inventory.OnGetAutoPushIntoSlot = (face, from) => InputSlot;
            inventory.OnGetAutoPullFromSlot = face => OutputsInUse.FirstOrDefault();
        }

        public override void Initialize(ICoreAPI api)
        {
            base.Initialize(api);
            if (api.Side != EnumAppSide.Server) return;
            if (lastHours < 0) lastHours = api.World.Calendar.TotalHours;
            RegisterGameTickListener(_ => Work(), TickMs);
        }

        /// <summary>How fast the water here washes gravel: 0 still or frozen, 0.5 a trickle, 1 a calm river, 2 rapids.</summary>
        public float WaterSpeed()
        {
            float strongest = 0;
            IBlockAccessor ba = Api.World.BlockAccessor;
            strongest = Math.Max(strongest, Current.Strength(Current.PushAt(ba, Pos)));
            foreach (BlockFacing face in BlockFacing.HORIZONTALS)
            {
                strongest = Math.Max(strongest, Current.Strength(Current.PushAt(ba, Pos.AddCopy(face))));
            }
            if (strongest <= 0) return 0;
            if (strongest >= 0.003f) return 2;
            return strongest >= 0.0005f ? 1 : 0.5f;
        }

        public void Work()
        {
            double now = Api.World.Calendar.TotalHours;
            double hours = Math.Max(0, now - lastHours);
            lastHours = now;

            float before = speed;
            speed = WaterSpeed();
            bool changed = speed != before;

            if (InputSlot.Empty) progress = 0;
            else if (HasRoom()) progress += hours * speed / RiverPanningModSystem.Config.SluiceHoursPerBlock;

            while (progress >= 1 && !InputSlot.Empty && HasRoom())
            {
                progress -= 1;
                WashOneBlock();
                changed = true;
            }
            // Idle time does not count towards gravel added later.
            if (InputSlot.Empty) progress = 0;
            else if (!HasRoom()) progress = Math.Min(progress, 1);
            if (changed) MarkDirty(true);
        }

        /// <summary>One free slot is not enough for a lucky block, but what does not fit lands in the water beside it.</summary>
        private bool HasRoom() => inventory.Skip(1).Any(slot => slot.Empty);

        private void WashOneBlock()
        {
            string material = InputSlot.Itemstack.Collectible.Code.ToShortString();
            InputSlot.TakeOut(1);
            InputSlot.MarkDirty();

            UpstreamOres upstream = Api.ModLoader.GetModSystem<RiverPanningModSystem>().Upstream;
            for (int i = 0; i < PansPerBlock; i++)
            {
                foreach (ItemStack stack in PanLoot.Roll(Api, material, Pos, upstream)) Store(stack);
            }
        }

        private void Store(ItemStack stack)
        {
            foreach (ItemSlot slot in inventory.Skip(1))
            {
                if (slot.Empty)
                {
                    slot.Itemstack = stack;
                    slot.MarkDirty();
                    return;
                }
                int room = slot.Itemstack.Collectible.GetMergableQuantity(slot.Itemstack, stack, EnumMergePriority.AutoMerge);
                if (room < stack.StackSize || !slot.Itemstack.Equals(Api.World, stack, GlobalConstants.IgnoredStackAttributes)) continue;
                slot.Itemstack.StackSize += stack.StackSize;
                slot.MarkDirty();
                return;
            }
            Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.9, 0.5));
        }

        public bool OnPlayerInteract(IPlayer player)
        {
            ItemSlot held = player.InventoryManager.ActiveHotbarSlot;
            if (held?.Empty == false)
            {
                if (!ItemSlotPannable.IsPannable(held.Itemstack)) return false;
                int amount = player.Entity.Controls.CtrlKey ? held.StackSize : 1;
                if (Api.Side == EnumAppSide.Server && held.TryPutInto(Api.World, InputSlot, amount) > 0)
                {
                    held.MarkDirty();
                    Api.World.PlaySoundAt(new AssetLocation("sounds/block/gravel"), Pos, 0, null);
                    MarkDirty(true);
                }
                return true;
            }

            if (Api.Side == EnumAppSide.Server)
            {
                foreach (ItemSlot slot in OutputsInUse.ToArray())
                {
                    ItemStack stack = slot.TakeOutWhole();
                    if (!player.InventoryManager.TryGiveItemstack(stack, true))
                    {
                        Api.World.SpawnItemEntity(stack, Pos.ToVec3d().Add(0.5, 0.9, 0.5));
                    }
                    slot.MarkDirty();
                }
                MarkDirty(true);
            }
            return true;
        }

        public override void GetBlockInfo(IPlayer forPlayer, StringBuilder dsc)
        {
            string state = InputSlot.Empty ? "empty" : speed <= 0 ? "nocurrent" : !HasRoom() ? "full" : "working";
            dsc.AppendLine(Lang.Get("riverpanning:sluice-" + state));
            if (!InputSlot.Empty) dsc.AppendLine(Lang.Get("riverpanning:sluice-gravel", InputSlot.StackSize, InputSlot.Itemstack.GetName()));
            foreach (ItemSlot slot in OutputsInUse) dsc.AppendLine(slot.StackSize + "x " + slot.Itemstack.GetName());
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetDouble("lastHours", lastHours);
            tree.SetDouble("progress", progress);
            tree.SetFloat("speed", speed);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            lastHours = tree.GetDouble("lastHours", -1);
            progress = tree.GetDouble("progress");
            speed = tree.GetFloat("speed");
        }
    }

    /// <summary>Takes full blocks of gravel, sand and bar gravel.</summary>
    public class ItemSlotPannable : ItemSlotSurvival
    {
        public ItemSlotPannable(InventoryBase inventory) : base(inventory) { }

        /// <summary>Loose layers can't be carried, and bony soil is dug from graves, not rivers.</summary>
        public static bool IsPannable(ItemStack stack)
        {
            return stack?.Block?.Attributes?.IsTrue("pannable") == true && !stack.Block.Code.Path.StartsWith("bonysoil");
        }

        public override bool CanHold(ItemSlot sourceSlot) => IsPannable(sourceSlot.Itemstack) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return IsPannable(sourceSlot.Itemstack) && base.CanTakeFrom(sourceSlot, priority);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    /// <summary>Slots 0-5 hold ingredients, 6 the knife, 7 the finished food.</summary>
    public class BlockEntityPrepTable : BlockEntityOpenableContainer
    {
        public const int IngredientSlots = 6;
        public const int KnifeSlotId = 6;
        public const int OutputSlotId = 7;

        public const int PacketSetJob = 5101;
        public const int PacketPrepare = 5102;

        private readonly InventoryGeneric inventory;
        private GuiDialogPrepTable dialog;

        public string Job { get; private set; } = PrepRecipes.Jobs[0];

        public override InventoryBase Inventory => inventory;
        public override string InventoryClassName => "preptable";

        private PrepRecipes Recipes => Api.ModLoader.GetModSystem<FoodSystem>().Prep;
        private ItemSlot KnifeSlot => inventory[KnifeSlotId];
        private ItemSlot OutputSlot => inventory[OutputSlotId];

        public BlockEntityPrepTable()
        {
            inventory = new InventoryGeneric(8, "preptable-0", null, (id, inv) => id switch
            {
                KnifeSlotId => new ItemSlotKnife(inv),
                OutputSlotId => new ItemSlotOutput(inv),
                _ => new ItemSlotSurvival(inv)
            });
        }

        public static bool IsKnife(ItemSlot slot)
        {
            CollectibleObject tool = slot?.Itemstack?.Collectible;
            return tool != null && (tool.GetTool(slot) == EnumTool.Knife || tool.FirstCodePart() == "cleaver");
        }

        private List<ItemSlot> Filled => inventory.Take(IngredientSlots).Where(s => !s.Empty).ToList();

        /// <summary>What the chosen job would make now, for how many batches there is food and room, and why not if none.</summary>
        public PrepRecipe Current(out ItemSlot[] assigned, out int batches, out string problem)
        {
            PrepRecipe recipe = Recipes.Find(Job, Filled, out assigned, out batches);
            problem = null;
            if (recipe == null) problem = Filled.Count == 0 ? "empty" : "nomatch";
            else if (recipe.NeedsKnife && !IsKnife(KnifeSlot)) problem = "needsknife";
            else
            {
                batches = Math.Min(batches, RoomInOutput(recipe.ResolvedOutput) / recipe.Quantity);
                if (batches == 0) problem = "full";
            }
            return recipe;
        }

        private int RoomInOutput(ItemStack stack)
        {
            if (OutputSlot.Empty) return stack.Collectible.MaxStackSize;
            return OutputSlot.Itemstack.Collectible == stack.Collectible ? stack.Collectible.MaxStackSize - OutputSlot.StackSize : 0;
        }

        /// <summary>Makes as many batches as fit. Returns how many.</summary>
        public int Prepare(Entity byEntity)
        {
            PrepRecipe recipe = Current(out ItemSlot[] assigned, out int batches, out string problem);
            if (problem != null) return 0;

            ItemStack made = recipe.ResolvedOutput.Clone();
            made.StackSize = recipe.Quantity * batches;

            // Old ingredients make old food: preparing something never makes it fresh again.
            TransitionableProperties perish = made.Collectible.GetTransitionableProperties(Api.World, made, null)?.FirstOrDefault(p => p.Type == EnumTransitionType.Perish);
            if (perish != null) CollectibleObject.CarryOverFreshness(Api, Perishable(assigned), new[] { made }, perish);

            for (int i = 0; i < assigned.Length; i++) recipe.Ingredients[i].Take(assigned[i], batches);

            // Set directly: output slots refuse everything that is put in the normal way.
            if (OutputSlot.Empty) OutputSlot.Itemstack = made;
            else
            {
                // Merged outside the slot for the same reason; this averages the freshness of both stacks.
                var sink = new DummySlot(OutputSlot.Itemstack);
                var op = new ItemStackMergeOperation(Api.World, EnumMouseButton.Left, 0, EnumMergePriority.DirectMerge, made.StackSize)
                {
                    SourceSlot = new DummySlot(made),
                    SinkSlot = sink
                };
                sink.Itemstack.Collectible.TryMergeStacks(op);
                OutputSlot.Itemstack = sink.Itemstack;
            }
            OutputSlot.MarkDirty();

            if (recipe.NeedsKnife)
            {
                KnifeSlot.Itemstack.Collectible.DamageItem(Api.World, byEntity, KnifeSlot, Math.Max(1, batches / 4));
                KnifeSlot.MarkDirty();
            }
            MarkDirty();
            return batches;
        }

        /// <summary>Salt and oil never spoil, so they must not make old meat count as half fresh.</summary>
        private ItemSlot[] Perishable(ItemSlot[] slots)
        {
            return slots.Where(s => s.Itemstack.Collectible.UpdateAndGetTransitionState(Api.World, s, EnumTransitionType.Perish) != null).ToArray();
        }

        public void SetJob(string job)
        {
            if (!PrepRecipes.Jobs.Contains(job)) return;
            Job = job;
            MarkDirty();
        }

        public override bool OnPlayerRightClick(IPlayer byPlayer, BlockSelection blockSel)
        {
            if (Api is ICoreClientAPI capi)
            {
                toggleInventoryDialogClient(byPlayer, () => dialog = new GuiDialogPrepTable(Lang.Get("foodandcooking:block-preptable-north"), this, capi));
            }
            return true;
        }

        public override void OnReceivedClientPacket(IPlayer player, int packetid, byte[] data)
        {
            if (packetid != PacketSetJob && packetid != PacketPrepare)
            {
                base.OnReceivedClientPacket(player, packetid, data);
                return;
            }

            // Opening it already checked the claim; this makes sure it was opened.
            if (!inventory.HasOpened(player)) return;
            if (packetid == PacketSetJob) SetJob(SerializerUtil.Deserialize<string>(data));
            else if (Prepare(player.Entity) > 0) Api.World.PlaySoundAt(new AssetLocation("game:sounds/player/build"), Pos, 0.5, null);
        }

        public override void FromTreeAttributes(ITreeAttribute tree, IWorldAccessor worldForResolving)
        {
            base.FromTreeAttributes(tree, worldForResolving);
            Job = tree.GetString("job", PrepRecipes.Jobs[0]);
            if (Api?.Side == EnumAppSide.Client) dialog?.Refresh();
        }

        public override void ToTreeAttributes(ITreeAttribute tree)
        {
            base.ToTreeAttributes(tree);
            tree.SetString("job", Job);
        }
    }

    public class ItemSlotKnife : ItemSlotSurvival
    {
        public ItemSlotKnife(InventoryBase inventory) : base(inventory) { }

        public override bool CanHold(ItemSlot sourceSlot) => BlockEntityPrepTable.IsKnife(sourceSlot) && base.CanHold(sourceSlot);

        public override bool CanTakeFrom(ItemSlot sourceSlot, EnumMergePriority priority = EnumMergePriority.AutoMerge)
        {
            return BlockEntityPrepTable.IsKnife(sourceSlot) && base.CanTakeFrom(sourceSlot, priority);
        }
    }
}

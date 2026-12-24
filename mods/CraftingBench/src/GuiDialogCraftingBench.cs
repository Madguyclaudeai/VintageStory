using System.Linq;
using System.Text;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CraftingBench
{
    /// <summary>The player's own crafting grid on the left, the hanging tools on the right, the bench's storage below.</summary>
    public class GuiDialogCraftingBench : GuiDialogBlockEntity
    {
        const int Columns = 9, ToolColumns = 4;

        readonly BenchSession session;

        public GuiDialogCraftingBench(string title, InventoryCraftingBench inventory, BlockPos pos, ICoreClientAPI capi, BenchSession session) : base(title, inventory, pos, capi)
        {
            this.session = session;
            if (IsDuplicate || session == null) return;
            capi.World.Player.InventoryManager.OpenInventory(inventory);
            Compose();
            session.Changed += Update;
        }

        void Compose()
        {
            double pad = GuiElementItemSlotGridBase.unscaledSlotPadding, slot = GuiElementPassiveItemSlot.unscaledSlotSize + pad;
            const double top = 30, labelHeight = 22;
            double gridTop = top + labelHeight, outputX = 3 * slot + 24, toolsX = (Columns - ToolColumns) * slot;
            double noteTop = gridTop + 3 * slot + 4, storageTop = noteTop + 26 + labelHeight;

            ElementBounds grid = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, gridTop, 3, 3);
            ElementBounds output = ElementStdBounds.SlotGrid(EnumDialogArea.None, outputX, gridTop + slot, 1, 1);
            ElementBounds previous = ElementBounds.Fixed(outputX - 10, gridTop + 2 * slot + 6, 22, 22);
            ElementBounds count = ElementBounds.Fixed(outputX + 12, gridTop + 2 * slot + 9, 26, 20);
            ElementBounds next = ElementBounds.Fixed(outputX + 38, gridTop + 2 * slot + 6, 22, 22);
            ElementBounds tools = ElementStdBounds.SlotGrid(EnumDialogArea.None, toolsX, gridTop, ToolColumns, 2);
            ElementBounds storage = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, storageTop, Columns, InventoryCraftingBench.StorageSlots / Columns);

            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            background.WithChildren(grid, output, tools, storage);
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0);

            CairoFont label = CairoFont.WhiteDetailText();
            // Same spots as on the wall: the left rack's two rows, then the right rack's
            int[] toolSlots = new[] { 0, 1, 4, 5, 2, 3, 6, 7 }.Select(spot => InventoryCraftingBench.StorageSlots + spot).ToArray();

            ClearComposers();
            SingleComposer = capi.Gui.CreateCompo("craftingbench" + BlockEntityPosition, dialog)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(DialogTitle, CloseIconPressed)
                .BeginChildElements(background)
                    .AddStaticText(Lang.Get("craftingbench:label-surface"), label, ElementBounds.Fixed(0, top, 3 * slot, labelHeight))
                    .AddItemSlotGrid(session.Grid, SendGridPacket, 3, Enumerable.Range(0, 9).ToArray(), grid, "grid")
                    .AddItemSlotGrid(session.Grid, SendGridPacket, 1, [9], output, "output")
                    .AddSmallButton("<", () => Step(-1), previous, EnumButtonStyle.Small, "previous")
                    .AddDynamicText("", label.Clone().WithOrientation(EnumTextOrientation.Center), count, "count")
                    .AddSmallButton(">", () => Step(1), next, EnumButtonStyle.Small, "next")
                    .AddStaticText(Lang.Get("craftingbench:label-tools"), label, ElementBounds.Fixed(toolsX, top, ToolColumns * slot, labelHeight))
                    .AddItemSlotGrid(Inventory, DoSendPacket, ToolColumns, toolSlots, tools, "tools")
                    .AddDynamicText("", label, ElementBounds.Fixed(0, noteTop, Columns * slot, 24), "note")
                    .AddStaticText(Lang.Get("craftingbench:label-storage"), label, ElementBounds.Fixed(0, storageTop - labelHeight, Columns * slot, labelHeight))
                    .AddItemSlotGrid(Inventory, DoSendPacket, Columns, Enumerable.Range(0, InventoryCraftingBench.StorageSlots).ToArray(), storage, "storage")
                .EndChildElements()
                .Compose();
            Update();
        }

        void SendGridPacket(object packet) => capi.Network.SendPacketClient(packet);

        void Update()
        {
            if (SingleComposer == null) return;
            int options = session.Matches.Count;
            SingleComposer.GetButton("previous").Enabled = options > 1;
            SingleComposer.GetButton("next").Enabled = options > 1;
            SingleComposer.GetDynamicText("count").SetNewText(options > 1 ? session.Matches.IndexOf(session.Current) + 1 + "/" + options : "");
            var used = session.Current?.HangingTools;
            SingleComposer.GetDynamicText("note").SetNewText(used?.Count > 0 ? Lang.Get("craftingbench:note-uses", string.Join(", ", used.Select(slot => slot.Itemstack?.GetName()))) : "");
        }

        /// <summary>Saw or axe on the same log: the player picks which of the possible results they mean.</summary>
        bool Step(int by)
        {
            int options = session.Matches.Count;
            if (options < 2) return true;
            string key = session.Matches[GameMath.Mod(session.Matches.IndexOf(session.Current) + by, options)].Key;
            session.Choose(key);
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityCraftingBench.ChoosePacket, Encoding.UTF8.GetBytes(key));
            return true;
        }

        public override bool TryOpen() => session != null && base.TryOpen();

        public override void OnGuiClosed()
        {
            session.Changed -= Update;
            foreach (string key in new[] { "grid", "output", "tools", "storage" }) SingleComposer?.GetSlotGrid(key)?.OnGuiClosed(capi);
            base.OnGuiClosed();
        }
    }
}

using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;

namespace SawmillRebuild
{
    /// <summary>The window, on the grid of the blueprint: 12 wide, 7 tall, each square one item slot.</summary>
    public class SawmillDialog : GuiDialogBlockEntity
    {
        const double cell = 51;
        const int columns = 12, rows = 7;
        float progress, drawn = -1;

        protected override double FloatyDialogPosition => 0.75;

        public SawmillDialog(string title, InventoryBase inventory, BlockPos pos, ICoreClientAPI capi) : base(title, inventory, pos, capi)
        {
            if (IsDuplicate) return;
            capi.World.Player.InventoryManager.OpenInventory(inventory);
            Compose();
        }

        /// <summary>Left top corner of a square. The map counts from 1.</summary>
        static double at(int n) => (n - 1) * cell;

        void Compose()
        {
            // Row 1 is the title bar with the close button at its right end.
            ElementBounds panel = ElementBounds.Fixed(0, 0, columns * cell, rows * cell);
            ElementBounds arrow = ElementBounds.Fixed(at(5), at(4), 4 * cell, cell);
            ElementBounds input = ElementStdBounds.SlotGrid(EnumDialogArea.None, at(3), at(4), 1, 1);
            ElementBounds output = ElementStdBounds.SlotGrid(EnumDialogArea.None, at(10), at(4), 1, 1);
            ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            SingleComposer = capi.Gui.CreateCompo("sawmillrebuild" + BlockEntityPosition, window)
                .AddShadedDialogBG(panel)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(panel)
                    .AddDynamicCustomDraw(arrow, drawArrow, "arrow")
                    .AddItemSlotGrid(Inventory, sendPacket, 1, new[] { 0 }, input, "input")
                    .AddItemSlotGrid(Inventory, sendPacket, 1, new[] { 1 }, output, "output")
                .EndChildElements()
                .Compose();
        }

        public void Update(float value)
        {
            progress = value;
            if (SingleComposer == null || !IsOpened() || Math.Abs(progress - drawn) < 0.005f) return;
            SingleComposer.GetCustomDraw("arrow")?.Redraw();
        }

        void drawArrow(Context ctx, ImageSurface surface, ElementBounds bounds)
        {
            drawn = progress;
            double w = bounds.InnerWidth, h = bounds.InnerHeight;
            path(ctx, w, h);
            ctx.SetSourceRGBA(0, 0, 0, 0.35);
            ctx.Fill();

            ctx.Save();
            ctx.Rectangle(0, 0, w * progress, h);
            ctx.Clip();
            path(ctx, w, h);
            ctx.SetSourceRGBA(0.35, 0.6, 0.25, 1);
            ctx.Fill();
            ctx.Restore();

            path(ctx, w, h);
            ctx.SetSourceRGBA(0, 0, 0, 0.6);
            ctx.LineWidth = GuiElement.scaled(2);
            ctx.Stroke();
        }

        static void path(Context ctx, double w, double h)
        {
            double pad = GuiElement.scaled(5), head = w - h * 0.7;
            ctx.NewPath();
            ctx.MoveTo(pad, h * 0.36);
            ctx.LineTo(head, h * 0.36);
            ctx.LineTo(head, h * 0.12);
            ctx.LineTo(w - pad, h * 0.5);
            ctx.LineTo(head, h * 0.88);
            ctx.LineTo(head, h * 0.64);
            ctx.LineTo(pad, h * 0.64);
            ctx.ClosePath();
        }

        void sendPacket(object packet) => capi.Network.SendBlockEntityPacket(BlockEntityPosition.X, BlockEntityPosition.Y, BlockEntityPosition.Z, packet);

        public override void OnGuiClosed()
        {
            SingleComposer?.GetSlotGrid("input")?.OnGuiClosed(capi);
            SingleComposer?.GetSlotGrid("output")?.OnGuiClosed(capi);
            base.OnGuiClosed();
        }
    }
}

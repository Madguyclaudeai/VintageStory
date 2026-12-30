using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace FoodAndCooking
{
    public class GuiDialogPrepTable : GuiDialogBlockEntity
    {
        private const double Width = 440;

        private readonly BlockEntityPrepTable table;

        protected override double FloatyDialogPosition => 0.75;

        public GuiDialogPrepTable(string title, BlockEntityPrepTable table, ICoreClientAPI capi)
            : base(title, table.Inventory, table.Pos, capi)
        {
            this.table = table;
            if (IsDuplicate) return;

            capi.World.Player.InventoryManager.OpenInventory(Inventory);
            Compose();
        }

        private void Compose()
        {
            ElementBounds jobs = ElementBounds.Fixed(0, 30, Width, 30);
            ElementBounds ingredients = ElementStdBounds.SlotGrid(EnumDialogArea.None, 0, 80, 3, 2);
            ElementBounds knife = ElementStdBounds.SlotGrid(EnumDialogArea.None, 190, 105, 1, 1);
            ElementBounds knifeLabel = ElementBounds.Fixed(180, 80, 80, 22);
            ElementBounds output = ElementStdBounds.SlotGrid(EnumDialogArea.None, 330, 105, 1, 1);
            ElementBounds outputLabel = ElementBounds.Fixed(320, 80, 100, 22);
            ElementBounds status = ElementBounds.Fixed(0, 195, Width, 44);
            ElementBounds prepare = ElementBounds.Fixed(0, 245, 140, 28);

            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            background.WithChildren(jobs, ingredients, knife, output, status, prepare);

            ClearComposers();
            GuiComposer composer = capi.Gui
                .CreateCompo("foodandcooking-preptable" + BlockEntityPosition,
                    ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.RightMiddle).WithFixedAlignmentOffset(-GuiStyle.DialogToScreenPadding, 0))
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(DialogTitle, () => TryClose())
                .BeginChildElements(background);

            double buttonWidth = Width / PrepRecipes.Jobs.Length;
            for (int i = 0; i < PrepRecipes.Jobs.Length; i++)
            {
                string job = PrepRecipes.Jobs[i];
                composer.AddToggleButton(Lang.Get("foodandcooking:job-" + job), CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Center),
                    _ => ChooseJob(job), ElementBounds.Fixed(i * buttonWidth, 30, buttonWidth - 6, 28), "job-" + job);
            }

            SingleComposer = composer
                    .AddItemSlotGrid(Inventory, SendInvPacket, 3, Enumerable.Range(0, BlockEntityPrepTable.IngredientSlots).ToArray(), ingredients, "ingredients")
                    .AddStaticText(Lang.Get("foodandcooking:label-knife"), CairoFont.WhiteDetailText(), knifeLabel)
                    .AddItemSlotGrid(Inventory, SendInvPacket, 1, new[] { BlockEntityPrepTable.KnifeSlotId }, knife, "knife")
                    .AddStaticText(Lang.Get("foodandcooking:label-output"), CairoFont.WhiteDetailText(), outputLabel)
                    .AddItemSlotGrid(Inventory, SendInvPacket, 1, new[] { BlockEntityPrepTable.OutputSlotId }, output, "output")
                    .AddDynamicText("", CairoFont.WhiteSmallText(), status, "status")
                    .AddSmallButton(Lang.Get("foodandcooking:button-prepare"), Prepare, prepare, EnumButtonStyle.Normal, "prepare")
                .EndChildElements()
                .Compose();

            Refresh();
        }

        public void Refresh()
        {
            if (SingleComposer == null) return;

            foreach (string job in PrepRecipes.Jobs) SingleComposer.GetToggleButton("job-" + job).SetValue(job == table.Job);

            PrepRecipe recipe = table.Current(out _, out int batches, out string problem);
            string made = recipe == null ? "" : recipe.ResolvedOutput.GetName();
            string text = problem == null
                ? Lang.Get("foodandcooking:prep-makes", recipe.Quantity * batches, made)
                : Lang.Get("foodandcooking:prep-" + problem + (problem is "empty" or "nomatch" ? "-" + table.Job : ""), made);
            SingleComposer.GetDynamicText("status").SetNewText(text);
            SingleComposer.GetButton("prepare").Enabled = problem == null;
        }

        private void ChooseJob(string job)
        {
            table.SetJob(job);
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityPrepTable.PacketSetJob, SerializerUtil.Serialize(job));
            Refresh();
        }

        private bool Prepare()
        {
            capi.Network.SendBlockEntityPacket(BlockEntityPosition, BlockEntityPrepTable.PacketPrepare);
            return true;
        }

        private void SendInvPacket(object packet)
        {
            capi.Network.SendBlockEntityPacket(BlockEntityPosition.X, BlockEntityPosition.Y, BlockEntityPosition.Z, packet);
        }

        // Refreshing inside the slot event could change the composer while it is being used.
        private void OnSlotModified(int slot) => capi.Event.EnqueueMainThreadTask(Refresh, "foodandcooking-preptable");

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            Inventory.SlotModified += OnSlotModified;
        }

        public override void OnGuiClosed()
        {
            Inventory.SlotModified -= OnSlotModified;
            foreach (string grid in new[] { "ingredients", "knife", "output" }) SingleComposer.GetSlotGrid(grid)?.OnGuiClosed(capi);
            base.OnGuiClosed();
        }
    }
}

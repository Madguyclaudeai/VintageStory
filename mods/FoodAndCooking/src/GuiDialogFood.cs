using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace FoodAndCooking
{
    /// <summary>Shows running perks, dishes eaten and the next reward.</summary>
    public class GuiDialogFood : GuiDialog
    {
        private readonly FoodSystem food;
        private long listener;

        public override string ToggleKeyCombinationCode => "foodandcooking-perks";

        public GuiDialogFood(ICoreClientAPI capi, FoodSystem food) : base(capi)
        {
            this.food = food;
        }

        public override void OnGuiOpened()
        {
            Compose();
            listener = capi.Event.RegisterGameTickListener(_ => SingleComposer?.GetDynamicText("text").SetNewText(Text()), 1000);
            base.OnGuiOpened();
        }

        public override void OnGuiClosed()
        {
            capi.Event.UnregisterGameTickListener(listener);
            base.OnGuiClosed();
        }

        private string Text() => food.Summary(capi.World.Player.Entity);

        private void Compose()
        {
            ElementBounds text = ElementBounds.Fixed(0, GuiStyle.TitleBarHeight, 460, 340);
            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            background.WithChildren(text);

            SingleComposer = capi.Gui
                .CreateCompo("foodandcooking-perks", ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle))
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(Lang.Get("foodandcooking:dialog-perks"), () => TryClose())
                .BeginChildElements(background)
                    .AddDynamicText(Text(), CairoFont.WhiteSmallText(), text, "text")
                .EndChildElements()
                .Compose();
        }
    }
}

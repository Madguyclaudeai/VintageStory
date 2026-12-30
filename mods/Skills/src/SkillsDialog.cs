using System;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Skills
{
    /// <summary>The skills window: a tab for every skill and a card for every perk.</summary>
    public class SkillsDialog : GuiDialog
    {
        const int Columns = 2, Rows = 3, PerPage = Columns * Rows;
        const double CardWidth = 350, CardHeight = 128, Gap = 10;
        const double Width = Columns * CardWidth + (Columns - 1) * Gap;
        const double TabsWidth = 210, HeaderHeight = 62, FooterHeight = 40, TitleBar = 30;

        readonly SkillsClient skills;
        readonly SkillsView view;

        public override string ToggleKeyCombinationCode => null;

        public SkillsDialog(ICoreClientAPI capi, SkillsClient skills, SkillsView view) : base(capi)
        {
            this.skills = skills;
            this.view = view;
        }

        public override void OnGuiOpened()
        {
            view.Reset();
            Compose();
            base.OnGuiOpened();
        }

        public void Refresh()
        {
            if (IsOpened()) Compose();
        }

        void Compose()
        {
            if (!view.Prepare(PerPage)) return;

            double height = Math.Max(HeaderHeight + Rows * (CardHeight + Gap) + FooterHeight, skills.Content.Categories.Count * 30);
            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            ElementBounds content = ElementBounds.Fixed(0, TitleBar, Width, height);
            background.WithChildren(content);
            ElementBounds dialog = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);
            ElementBounds tabs = ElementBounds.Fixed(-TabsWidth - GuiStyle.ElementToDialogPadding, TitleBar + 10, TabsWidth, height);

            SingleComposer?.Dispose();
            GuiComposer composer = capi.Gui.CreateCompo("skills", dialog)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(Lang.Get("skills:title"), () => TryClose())
                .BeginChildElements(background);

            GuiTab[] categoryTabs = skills.Content.Categories.Select((def, index) => new GuiTab { Name = Lang.Get(def.Name), DataInt = index }).ToArray();
            composer.AddVerticalTabs(categoryTabs, tabs, (index, _) => view.Choose(skills.Content.Categories[index].Code), "tabs");

            composer.AddStaticText(view.OwnXp, CairoFont.WhiteSmallishText(), ElementBounds.Fixed(0, TitleBar, Width * 0.6, 28));
            composer.AddStaticText(view.GeneralXp, CairoFont.WhiteSmallishText().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(Width * 0.6, TitleBar, Width * 0.4, 28));
            composer.AddStaticText(Lang.Get("skills:xp-explained"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, TitleBar + 30, Width, 24));
            for (int i = 0; i < view.Shown.Length; i++)
            {
                double x = i % Columns * (CardWidth + Gap), y = TitleBar + HeaderHeight + i / Columns * (CardHeight + Gap);
                composer.AddInset(ElementBounds.Fixed(x, y, CardWidth, CardHeight), 2, skills.Book.RankOf(view.Shown[i].Code) > 0 ? 0.6f : 0.85f);
                view.AddCard(composer, view.Shown[i], x, y + 8, CardWidth, 64);
            }
            view.AddFooter(composer, 0, TitleBar + HeaderHeight + Rows * (CardHeight + Gap) + 5, Width);

            SingleComposer = composer.EndChildElements().Compose();
            SingleComposer.GetVerticalTab("tabs").SetValue(skills.Content.Categories.FindIndex(def => def.Code == view.Category), false);
            view.Composed(SingleComposer);
        }
    }
}

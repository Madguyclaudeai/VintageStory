using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Skills
{
    /// <summary>The skills window: a tab for every skill and a card for every perk.</summary>
    public class SkillsDialog : GuiDialog
    {
        const int Columns = 2, Rows = 3, PerPage = Columns * Rows;
        const double CardWidth = 350, CardHeight = 128, Gap = 10, Padding = 10;
        const double Width = Columns * CardWidth + (Columns - 1) * Gap;
        const double TabsWidth = 210, HeaderHeight = 62, FooterHeight = 40, TitleBar = 30;

        readonly SkillsClient skills;
        string category;
        int page;
        bool confirmUnlearn;

        public override string ToggleKeyCombinationCode => null;

        public SkillsDialog(ICoreClientAPI capi, SkillsClient skills) : base(capi)
        {
            this.skills = skills;
            category = skills.Content.Categories.FirstOrDefault()?.Code;
        }

        public static string Number(double value) => (value < 10 ? Math.Floor(value * 10) / 10 : Math.Floor(value)).ToString("0.#", CultureInfo.InvariantCulture);

        public override void OnGuiOpened()
        {
            confirmUnlearn = false;
            Compose();
            base.OnGuiOpened();
        }

        public void Refresh()
        {
            if (IsOpened()) Compose();
        }

        void Compose()
        {
            if (category == null) return;
            var perks = skills.Content.PerksOf(category).ToList();
            int pages = Math.Max(1, (perks.Count + PerPage - 1) / PerPage);
            page = Math.Clamp(page, 0, pages - 1);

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
            composer.AddVerticalTabs(categoryTabs, tabs, OnTab, "tabs");

            AddHeader(composer);
            for (int i = 0; i < PerPage && page * PerPage + i < perks.Count; i++)
            {
                AddCard(composer, perks[page * PerPage + i], i % Columns * (CardWidth + Gap), TitleBar + HeaderHeight + i / Columns * (CardHeight + Gap));
            }
            AddFooter(composer, TitleBar + HeaderHeight + Rows * (CardHeight + Gap) + 5, pages);

            SingleComposer = composer.EndChildElements().Compose();
            SingleComposer.GetVerticalTab("tabs").SetValue(skills.Content.Categories.FindIndex(def => def.Code == category), false);
            foreach (PerkDef perk in perks.Skip(page * PerPage).Take(PerPage))
            {
                GuiElementTextButton button = SingleComposer.GetButton("learn-" + perk.Code);
                if (button != null) button.Enabled = skills.Book.CanLearn(skills.Content, perk.Code, out _, out _) == LearnResult.Learned;
            }
        }

        void AddHeader(GuiComposer composer)
        {
            composer.AddStaticText(Lang.Get("skills:xp-own", skills.CategoryName(category), Number(skills.Book.XpIn(category))), CairoFont.WhiteSmallishText(), ElementBounds.Fixed(0, TitleBar, Width * 0.6, 28));
            composer.AddStaticText(Lang.Get("skills:xp-general", Number(skills.Book.General)), CairoFont.WhiteSmallishText().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(Width * 0.6, TitleBar, Width * 0.4, 28));
            composer.AddStaticText(Lang.Get("skills:xp-explained"), CairoFont.WhiteDetailText(), ElementBounds.Fixed(0, TitleBar + 30, Width, 24));
        }

        void AddCard(GuiComposer composer, PerkDef perk, double x, double y)
        {
            int rank = skills.Book.RankOf(perk.Code);
            LearnResult state = skills.Book.CanLearn(skills.Content, perk.Code, out int cost, out double fromGeneral);
            double inner = CardWidth - 2 * Padding;

            composer.AddInset(ElementBounds.Fixed(x, y, CardWidth, CardHeight), 2, rank > 0 ? 0.6f : 0.85f);
            composer.AddStaticText(Lang.Get(perk.Name), CairoFont.WhiteSmallText().WithWeight(Cairo.FontWeight.Bold), ElementBounds.Fixed(x + Padding, y + 8, inner * 0.68, 22));
            composer.AddStaticText(Lang.Get("skills:rank", rank, perk.Ranks), CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(x + Padding + inner * 0.68, y + 9, inner * 0.32, 20));
            composer.AddStaticText(Describe(perk), CairoFont.WhiteDetailText(), ElementBounds.Fixed(x + Padding, y + 32, inner, 56));

            ElementBounds bottom = ElementBounds.Fixed(x + Padding, y + CardHeight - 32, inner, 24);
            if (state == LearnResult.MaxRank)
            {
                composer.AddStaticText(Lang.Get("skills:rank-max"), CairoFont.WhiteDetailText(), bottom);
            }
            else if (state == LearnResult.NeedsPerk)
            {
                composer.AddStaticText(Lang.Get("skills:needs-perk", Lang.Get(skills.Content.Perks[perk.Requires].Name), perk.RequiresRank), CairoFont.WhiteDetailText(), bottom);
            }
            else
            {
                string price = state == LearnResult.Learned && fromGeneral > 0
                    ? Lang.Get("skills:learn-general", cost, Number(Math.Ceiling(fromGeneral)))
                    : Lang.Get("skills:learn", cost);
                composer.AddSmallButton(price, () => OnLearn(perk), bottom, EnumButtonStyle.Small, "learn-" + perk.Code);
            }
        }

        public static string Describe(PerkDef perk) =>
            Lang.Get(perk.Text, perk.Stats.Values.Select(value => (object)(perk.Flat ? Math.Abs(value).ToString("0.##", CultureInfo.InvariantCulture) : Math.Round(Math.Abs(value) * 100) + "%")).ToArray());

        void AddFooter(GuiComposer composer, double y, int pages)
        {
            if (skills.Book.Perks.Values.Any(perk => perk.Category == category))
            {
                composer.AddSmallButton(Lang.Get(confirmUnlearn ? "skills:unlearn-confirm" : "skills:unlearn"), OnUnlearn, ElementBounds.Fixed(0, y, 330, 24), EnumButtonStyle.Small, "unlearn");
            }
            if (pages < 2) return;
            composer.AddSmallButton("<", () => OnPage(-1), ElementBounds.Fixed(Width - 150, y, 40, 24), EnumButtonStyle.Small, "previous");
            composer.AddStaticText(page + 1 + " / " + pages, CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(Width - 105, y + 4, 60, 20));
            composer.AddSmallButton(">", () => OnPage(1), ElementBounds.Fixed(Width - 40, y, 40, 24), EnumButtonStyle.Small, "next");
        }

        // ---- Input. The window is rebuilt afterwards, since it can't be while one of its elements is handling a click ----

        void Later(Action change)
        {
            change();
            capi.Event.EnqueueMainThreadTask(Refresh, "skills-refresh");
        }

        void OnTab(int index, GuiTab tab) => Later(() =>
        {
            category = skills.Content.Categories[index].Code;
            page = 0;
            confirmUnlearn = false;
        });

        bool OnPage(int step)
        {
            Later(() => page += step);
            return true;
        }

        bool OnLearn(PerkDef perk)
        {
            skills.Learn(perk);
            return true;
        }

        bool OnUnlearn()
        {
            if (confirmUnlearn) skills.Unlearn(category);
            Later(() => confirmUnlearn = !confirmUnlearn);
            return true;
        }
    }
}

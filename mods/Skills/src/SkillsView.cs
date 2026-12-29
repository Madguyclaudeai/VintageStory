using System;
using System.Globalization;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Config;

namespace Skills
{
    /// <summary>What the skills window and the skills tab in the Research journal have in common: what is chosen, the perk cards and the buttons.</summary>
    public class SkillsView
    {
        public const double Padding = 10, FooterHeight = 24;

        readonly ICoreClientAPI capi;
        readonly SkillsClient skills;
        /// <summary>Lays out whichever of the two is open.</summary>
        readonly Action redraw;
        int page;
        bool confirmUnlearn;

        public string Category { get; private set; }
        public PerkDef[] Shown { get; private set; } = Array.Empty<PerkDef>();
        int pages = 1;

        public SkillsView(ICoreClientAPI capi, SkillsClient skills, Action redraw)
        {
            this.capi = capi;
            this.skills = skills;
            this.redraw = redraw;
        }

        public static string Number(double value) => (value < 10 ? Math.Floor(value * 10) / 10 : Math.Floor(value)).ToString("0.#", CultureInfo.InvariantCulture);

        public static string Describe(PerkDef perk) =>
            Lang.Get(perk.Text, perk.Stats.Values.Select(value => (object)(perk.Flat ? Math.Abs(value).ToString("0.##", CultureInfo.InvariantCulture) : Math.Round(Math.Abs(value) * 100) + "%")).ToArray());

        public string OwnXp => Lang.Get("skills:xp-own", skills.CategoryName(Category), Number(skills.Book.XpIn(Category)));
        public string GeneralXp => Lang.Get("skills:xp-general", Number(skills.Book.General));

        /// <summary>A click that was meant to confirm doesn't count after the window was closed.</summary>
        public void Reset() => confirmUnlearn = false;

        /// <summary>Works out what to show. Returns false if there are no skills at all.</summary>
        public bool Prepare(int perPage)
        {
            Category ??= skills.Content.Categories.FirstOrDefault()?.Code;
            if (Category == null) return false;
            var perks = skills.Content.PerksOf(Category).ToList();
            pages = Math.Max(1, (perks.Count + perPage - 1) / perPage);
            page = Math.Clamp(page, 0, pages - 1);
            Shown = perks.Skip(page * perPage).Take(perPage).ToArray();
            return true;
        }

        /// <param name="textHeight">Room for the description.</param>
        public void AddCard(GuiComposer composer, PerkDef perk, double x, double y, double width, double textHeight)
        {
            int rank = skills.Book.RankOf(perk.Code);
            LearnResult state = skills.Book.CanLearn(skills.Content, perk.Code, out int cost, out double fromGeneral);
            double inner = width - 2 * Padding;

            composer.AddStaticText(Lang.Get(perk.Name), CairoFont.WhiteSmallText().WithWeight(Cairo.FontWeight.Bold), ElementBounds.Fixed(x + Padding, y, inner * 0.68, 22));
            composer.AddStaticText(Lang.Get("skills:rank", rank, perk.Ranks), CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(x + Padding + inner * 0.68, y + 1, inner * 0.32, 20));
            composer.AddStaticText(Describe(perk), CairoFont.WhiteDetailText(), ElementBounds.Fixed(x + Padding, y + 24, inner, textHeight));

            ElementBounds bottom = ElementBounds.Fixed(x + Padding, y + 24 + textHeight, inner, 24);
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

        /// <summary>Unlearning on the left, pages on the right.</summary>
        public void AddFooter(GuiComposer composer, double x, double y, double width)
        {
            if (skills.Book.Perks.Values.Any(perk => perk.Category == Category))
            {
                composer.AddSmallButton(Lang.Get(confirmUnlearn ? "skills:unlearn-confirm" : "skills:unlearn"), OnUnlearn, ElementBounds.Fixed(x, y, 330, FooterHeight), EnumButtonStyle.Small, "unlearn");
            }
            if (pages < 2) return;
            composer.AddSmallButton("<", () => OnPage(-1), ElementBounds.Fixed(x + width - 150, y, 40, FooterHeight), EnumButtonStyle.Small, "previous");
            composer.AddStaticText(page + 1 + " / " + pages, CairoFont.WhiteDetailText().WithOrientation(EnumTextOrientation.Center), ElementBounds.Fixed(x + width - 105, y + 4, 60, 20));
            composer.AddSmallButton(">", () => OnPage(1), ElementBounds.Fixed(x + width - 40, y, 40, FooterHeight), EnumButtonStyle.Small, "next");
        }

        /// <summary>What can only be set once everything is laid out.</summary>
        public void Composed(GuiComposer composer)
        {
            foreach (PerkDef perk in Shown)
            {
                GuiElementTextButton button = composer.GetButton("learn-" + perk.Code);
                if (button != null) button.Enabled = skills.Book.CanLearn(skills.Content, perk.Code, out _, out _) == LearnResult.Learned;
            }
        }

        // ---- Input. It is laid out anew afterwards, since that can't be done while one of its elements is handling a click ----

        void Later(Action change)
        {
            change();
            capi.Event.EnqueueMainThreadTask(redraw, "skills-refresh");
        }

        public void Choose(string category) => Later(() =>
        {
            Category = category;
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
            if (confirmUnlearn) skills.Unlearn(Category);
            Later(() => confirmUnlearn = !confirmUnlearn);
            return true;
        }
    }
}

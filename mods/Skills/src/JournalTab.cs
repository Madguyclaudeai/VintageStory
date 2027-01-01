using System;
using System.Collections.Generic;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;

namespace Skills
{
    /// <summary>
    /// The skills as a tab in the open book of the Research mod: the skills on the left page, the perks of the chosen one on the right.
    /// It is only left in the game's cache for that mod to find, so nothing here needs it. Without it the window is used.
    /// </summary>
    public class JournalTab
    {
        const double HeaderHeight = 36, CardHeight = 90, CardStep = 95, WidestRow = 34, NarrowestRow = 20, Numbers = 50;
        static readonly double[] Brown = { 0.36, 0.22, 0.1 };

        readonly SkillsClient skills;
        readonly SkillsView view;
        readonly Dictionary<string, object> tab;

        public bool IsOpen { get; private set; }

        public JournalTab(ICoreClientAPI capi, SkillsClient skills, SkillsView view, string hotkey, Func<GuiDialog> window)
        {
            this.skills = skills;
            this.view = view;
            tab = new()
            {
                ["name"] = Lang.Get("skills:title"),
                ["hotkey"] = hotkey,
                // Opened instead of the tab when the player takes it out of the book
                ["window"] = window,
                ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)Compose,
                ["composed"] = (Action<GuiComposer>)view.Composed,
                ["closed"] = (Action)OnClosed,
                ["visible"] = (Func<bool>)(() => skills.Content.Categories.Count > 0)
            };
            ObjectCacheUtil.GetOrCreate(capi, "journaltabs", () => new Dictionary<string, Dictionary<string, object>>())["skills"] = tab;
        }

        /// <summary>The journal puts this in the tab once the world is there.</summary>
        public void Refresh()
        {
            if (IsOpen) (tab.Get("redraw") as Action)?.Invoke();
        }

        void OnClosed()
        {
            IsOpen = false;
            view.Reset();
        }

        void Compose(GuiComposer composer, ElementBounds left, ElementBounds right)
        {
            IsOpen = true;
            // Six fit on a tall screen, which is as many as a skill usually has
            view.Prepare(Math.Max(1, (int)((right.fixedHeight - HeaderHeight - SkillsView.FooterHeight - 6) / CardStep)));
            AddSkills(composer, left.fixedX, left.fixedY, left.fixedWidth, left.fixedHeight);
            AddPerks(composer, right.fixedX, right.fixedY, right.fixedWidth, right.fixedHeight);
        }

        void AddSkills(GuiComposer composer, double x, double y, double width, double height)
        {
            CairoFont small = CairoFont.WhiteDetailText();
            string explained = Lang.Get("skills:xp-explained");
            double textHeight = new TextDrawUtil().GetMultilineTextHeight(small, explained, GuiElement.scaled(width)) / RuntimeEnv.GUIScale + 4;
            composer.AddStaticText(view.GeneralXp, Fitting(CairoFont.WhiteSmallishText(), view.GeneralXp, width), ElementBounds.Fixed(x, y, width, 28));
            composer.AddStaticText(explained, small, ElementBounds.Fixed(x, y + 30, width, textHeight));

            double top = y + 30 + textHeight + 10;
            double row = Math.Clamp((y + height - top) / skills.Content.Categories.Count, NarrowestRow, WidestRow);
            foreach (CategoryDef category in skills.Content.Categories)
            {
                ElementBounds bounds = ElementBounds.Fixed(x, top, width, row - 2);
                if (category.Code == view.Category) composer.AddStaticCustomDraw(bounds, (ctx, _, at) => Fill(ctx, at, 0.22));
                double textTop = top + (row - 2 - 18) / 2;
                string name = Lang.Get(category.Name);
                double nameWidth = width - 16 - Numbers;
                composer.AddStaticText(name, Fitting(CairoFont.WhiteSmallText(), name, nameWidth), ElementBounds.Fixed(x + 8, textTop, nameWidth, 20));
                composer.AddStaticText(SkillsView.Number(skills.Book.XpIn(category.Code)), CairoFont.WhiteSmallText().WithOrientation(EnumTextOrientation.Right), ElementBounds.Fixed(x + width - 8 - Numbers, textTop, Numbers, 20));
                composer.AddInteractiveElement(new ClickArea(composer.Api, bounds.FlatCopy(), () => view.Choose(category.Code)), "skill-" + category.Code);
                top += row;
            }
        }

        void AddPerks(GuiComposer composer, double x, double y, double width, double height)
        {
            composer.AddStaticText(view.OwnXp, CairoFont.WhiteSmallishText(), ElementBounds.Fixed(x, y, width, 28));
            double top = y + HeaderHeight;
            foreach (PerkDef perk in view.Shown)
            {
                bool learned = skills.Book.RankOf(perk.Code) > 0;
                composer.AddStaticCustomDraw(ElementBounds.Fixed(x, top, width, CardHeight), (ctx, _, at) => Fill(ctx, at, learned ? 0.2 : 0.09));
                view.AddCard(composer, perk, x, top + 4, width, 37);
                top += CardStep;
            }
            view.AddFooter(composer, x, y + height - SkillsView.FooterHeight, width);
        }

        /// <summary>Smaller letters if the text would need a second line. The left page is narrow on a small screen.</summary>
        static CairoFont Fitting(CairoFont font, string text, double width)
        {
            double needed = font.GetTextExtents(text).XAdvance / RuntimeEnv.GUIScale + 4;
            if (needed > width) font.UnscaledFontsize = Math.Max(9, font.UnscaledFontsize * width / needed);
            return font;
        }

        static void Fill(Context ctx, ElementBounds at, double strength)
        {
            ctx.SetSourceRGBA(Brown[0], Brown[1], Brown[2], strength);
            ctx.Rectangle(at.drawX, at.drawY, at.OuterWidth, at.OuterHeight);
            ctx.Fill();
        }

        /// <summary>Makes a line on the page something to click on, and darkens it under the mouse.</summary>
        class ClickArea : GuiElement
        {
            readonly Action onClick;
            LoadedTexture hover;
            bool isOver;

            public ClickArea(ICoreClientAPI capi, ElementBounds bounds, Action onClick) : base(capi, bounds)
            {
                this.onClick = onClick;
                hover = new LoadedTexture(capi);
            }

            public override void ComposeElements(Context ctxStatic, ImageSurface surface)
            {
                Bounds.CalcWorldBounds();
                using var shade = new ImageSurface(Format.Argb32, 2, 2);
                using Context ctx = genContext(shade);
                ctx.SetSourceRGBA(Brown[0], Brown[1], Brown[2], 0.15);
                ctx.Paint();
                generateTexture(shade, ref hover);
            }

            public override void RenderInteractiveElements(float deltaTime)
            {
                if (isOver) api.Render.Render2DTexturePremultipliedAlpha(hover.TextureId, Bounds);
            }

            public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
            {
                bool before = isOver;
                isOver = Bounds.PointInside(args.X, args.Y);
                if (isOver && !before) api.Gui.PlaySound("menubutton");
            }

            public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
            {
                base.OnMouseDownOnElement(api, args);
                api.Gui.PlaySound("menubutton_press");
                onClick();
            }

            public override void Dispose()
            {
                base.Dispose();
                hover.Dispose();
            }
        }
    }
}

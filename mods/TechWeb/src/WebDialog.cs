using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;


namespace TechWeb
{
    /// <summary>The web and the text beside it, for the mod's own window and for its tab in the journal of the Research mod. Both show the same place and node.</summary>
    public class WebPage
    {
        /// <summary>Colors that read well on the pages of the book.</summary>
        static readonly double[] Ink = { 0.2, 0.125, 0.07, 1 }, FadedInk = { 0.43, 0.34, 0.25, 1 };
        const double BarWidth = 16;

        readonly ICoreClientAPI capi;
        readonly WebContent web;
        readonly WebLayout layout;
        readonly Func<Progress> progress;
        readonly WebView view = new() { Zoom = 0.75 };
        /// <summary>Where it is laid out now, and whether that is on paper.</summary>
        readonly Dictionary<GuiComposer, bool> shown = new();

        public string Selected { get; private set; }

        public WebPage(ICoreClientAPI capi, WebContent web, Func<Progress> progress)
        {
            this.capi = capi;
            this.web = web;
            this.progress = progress;
            layout = new WebLayout(web);
        }

        /// <summary>Starts where the player is: at the next thing within reach.</summary>
        void Start()
        {
            if (Selected != null) return;
            Selected = (web.Nodes.Values.FirstOrDefault(node => !progress().Open.Contains(node.Code) && web.IsReachable(node, progress().Open)) ?? web.Nodes.Values.FirstOrDefault())?.Code;
            if (Selected != null) (view.X, view.Y) = layout.Positions[Selected];
        }

        /// <summary>Across both pages, except for a column on the right one for the text.</summary>
        public void AddToBook(GuiComposer gui, ElementBounds left, ElementBounds right)
        {
            const double Gap = 14, HintHeight = 40;
            double textWidth = GameMath.Clamp(right.fixedWidth * 0.62, 190, 310), end = right.fixedX + right.fixedWidth, top = left.fixedY, height = left.fixedHeight;
            ElementBounds webBounds = ElementBounds.Fixed(left.fixedX, top, end - textWidth - Gap - left.fixedX, height);
            gui.AddStaticCustomDraw(webBounds.FlatCopy(), (ctx, _, at) =>
            {
                ctx.Rectangle(at.drawX - 1, at.drawY - 1, at.OuterWidth + 2, at.OuterHeight + 2);
                ctx.SetSourceRGBA(Ink[0], Ink[1], Ink[2], 0.75);
                ctx.LineWidth = 2;
                ctx.Stroke();
            });
            Add(gui, webBounds, ElementBounds.Fixed(end - textWidth, top, textWidth, height - HintHeight - 8), true);
            gui.AddStaticText(Lang.Get("techweb:hint-short"), CairoFont.WhiteDetailText().WithColor(FadedInk), ElementBounds.Fixed(end - textWidth, top + height - HintHeight, textWidth, HintHeight));
        }

        /// <summary>Call Composed when all is laid out, and Closed at the end.</summary>
        public void Add(GuiComposer gui, ElementBounds webBounds, ElementBounds textBounds, bool paper)
        {
            Start();
            ElementBounds clip = textBounds.FlatCopy().WithFixedWidth(textBounds.fixedWidth - BarWidth - 6);
            ElementBounds text = ElementBounds.Fixed(0, 0, clip.fixedWidth, clip.fixedHeight);
            gui.AddInteractiveElement(new GuiElementWeb(capi, webBounds, web, layout, progress, view, () => Selected, Select), "web")
                .BeginClip(clip)
                .AddRichtext(Describe(paper), Font(paper), text, "text")
                .EndClip()
                .AddInteractiveElement(new QuietScrollbar(capi, value =>
                {
                    text.fixedY = -value;
                    text.CalcWorldBounds();
                }, ElementBounds.Fixed(textBounds.fixedX + textBounds.fixedWidth - BarWidth, textBounds.fixedY, BarWidth, textBounds.fixedHeight)), "scrollbar");
            shown[gui] = paper;
        }

        public void Composed(GuiComposer gui) => gui.GetScrollbar("scrollbar").SetHeights((float)gui.GetRichtext("text").Bounds.ParentBounds.fixedHeight, (float)gui.GetRichtext("text").Bounds.fixedHeight);

        public void Closed(bool paper)
        {
            foreach (GuiComposer gui in shown.Where(entry => entry.Value == paper).Select(entry => entry.Key).ToList()) shown.Remove(gui);
        }

        public void Select(string node)
        {
            Selected = node;
            Refresh();
            foreach (GuiComposer gui in shown.Keys) gui.GetScrollbar("scrollbar").SetScrollbarPosition(0);
        }

        public void Refresh()
        {
            foreach (var (gui, paper) in shown)
            {
                ((GuiElementWeb)gui.GetElement("web")).Redraw();
                gui.GetRichtext("text").SetNewText(Describe(paper), Font(paper));
                Composed(gui);
            }
        }

        static CairoFont Font(bool paper)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15);
            return paper ? font.WithColor(Ink) : font;
        }

        string Describe(bool paper) => Selected != null && web.Nodes.TryGetValue(Selected, out NodeDef node)
            ? NodeText.Of(web, node, progress(), TechWebSystem.Of(capi).GivesStats, code => (capi.World.GetItem(code) ?? (CollectibleObject)capi.World.GetBlock(code)) is CollectibleObject thing ? new ItemStack(thing).GetName() : null, paper)
            : Lang.Get("techweb:choose");
    }

    /// <summary>Only there when there is something to scroll.</summary>
    public class QuietScrollbar : GuiElementScrollbar
    {
        public QuietScrollbar(ICoreClientAPI capi, Action<float> changed, ElementBounds bounds) : base(capi, changed, bounds) { }

        public bool IsNeeded => currentHandleHeight < Bounds.InnerHeight - 1;

        public override void ComposeElements(Context ctxStatic, ImageSurface surface) => RecomposeHandle();

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (IsNeeded) base.RenderInteractiveElements(deltaTime);
        }
    }

    /// <summary>The mod's own window. The web is on the left, what is known about the chosen node on the right.</summary>
    public class WebDialog : GuiDialog
    {
        const double WebWidth = 760, WebHeight = 560, TextWidth = 340, Pad = 20;

        readonly WebPage page;

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;

        public WebDialog(ICoreClientAPI capi, WebPage page) : base(capi) => this.page = page;

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            Compose();
        }

        void Compose()
        {
            ElementBounds webBounds = ElementBounds.Fixed(0, 30, WebWidth, WebHeight);
            ElementBounds textBounds = ElementBounds.Fixed(WebWidth + Pad, 30, TextWidth, WebHeight);
            ElementBounds hintBounds = ElementBounds.Fixed(0, 30 + WebHeight + 8, WebWidth + Pad + TextWidth, 22);
            ElementBounds background = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            background.BothSizing = ElementSizing.FitToChildren;
            background.WithChildren(webBounds, textBounds, hintBounds);
            ElementBounds dialogBounds = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterMiddle);

            page.Closed(false);
            ClearComposers();
            GuiComposer composer = capi.Gui.CreateCompo("techweb", dialogBounds)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(Lang.Get("techweb:title"), () => TryClose())
                .BeginChildElements(background);
            page.Add(composer, webBounds, textBounds, false);
            SingleComposer = composer
                .AddStaticText(Lang.Get("techweb:hint"), CairoFont.WhiteDetailText(), hintBounds)
                .EndChildElements()
                .Compose();
            page.Composed(SingleComposer);
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            page.Closed(false);
        }

        public override void Dispose()
        {
            page.Closed(false);
            ClearComposers();
            base.Dispose();
        }
    }

    /// <summary>The text beside the web.</summary>
    public static class NodeText
    {
        public static string Of(WebContent web, NodeDef node, Progress progress, bool showStats, System.Func<AssetLocation, string> nameOf, bool paper = false)
        {
            bool open = progress.Open.Contains(node.Code);
            var parts = new List<string>
            {
                "<font size=\"20\"><strong>" + Lang.Get(node.Title) + "</strong></font>",
                "<i>" + Lang.Get("techweb:branch-line", Lang.Get("techweb:branch-" + node.Branch), Lang.Get(open ? "techweb:state-open" : web.IsReachable(node, progress.Open) ? "techweb:state-reachable" : "techweb:state-locked")) + "</i>",
                Lang.Get(node.Text)
            };

            if (!open)
            {
                var needs = new List<string>();
                needs.AddRange(node.Parents.Select(parent => Mark(paper, progress.Open.Contains(parent), Lang.Get("techweb:need-parent", Lang.Get(web.Nodes[parent].Title)))));
                needs.AddRange(node.Needs.Select(need =>
                {
                    int have = web.Understanding(progress.Open, need.Key);
                    return Mark(paper, have >= need.Value, Lang.Get("techweb:need-understanding", Lang.Get("techweb:branch-" + need.Key), Math.Min(have, need.Value), need.Value));
                }));
                needs.AddRange(node.Steps.Select((step, i) => Mark(paper, progress.IsDone(node, i), Lang.Get(step.Text))));
                if (needs.Count > 0) parts.Add("<strong>" + Lang.Get("techweb:needs") + "</strong>\n" + string.Join("\n", needs));
            }

            var gives = new List<string> { Lang.Get("techweb:gives-understanding", Lang.Get("techweb:branch-" + node.Branch), node.Points) };
            gives.AddRange(node.Recipes.Select(code => code.Contains('*') ? Lang.GetIfExists("techweb:recipe-" + code.Replace(":", "-").Replace("*", "any")) : nameOf(new AssetLocation(code)))
                .Where(name => name != null).Distinct().Select(name => Lang.Get("techweb:gives-recipe", name)));
            if (showStats) gives.AddRange(node.Stats.Select(stat => Lang.Get("techweb:stat-" + stat.Key, (int)Math.Round(Math.Abs(stat.Value) * 100))));
            parts.Add("<strong>" + Lang.Get("techweb:gives") + "</strong>\n" + string.Join("\n", gives.Select(line => "• " + line)));
            return string.Join("\n\n", parts);
        }

        static string Mark(bool paper, bool done, string text) => "<font color=\"" + (done ? paper ? "#2c6b32" : "#8fd694" : paper ? "#6e5740" : "#c9b89a") + "\">" + (done ? "✓ " : "○ ") + text + "</font>";
    }

    public class GuiElementWeb : GuiElement
    {
        const double MinZoom = 0.2, MaxZoom = 1.25;

        readonly WebContent web;
        readonly WebLayout layout;
        readonly Func<Progress> progress;
        readonly WebView view;
        readonly Func<string> selected;
        readonly Action<string> select;
        readonly Dictionary<string, DummySlot> icons = new();

        LoadedTexture texture;
        bool outdated = true, pressed, dragged;
        int lastX, lastY;

        public GuiElementWeb(ICoreClientAPI capi, ElementBounds bounds, WebContent web, WebLayout layout, Func<Progress> progress, WebView view, Func<string> selected, Action<string> select) : base(capi, bounds)
        {
            this.web = web;
            this.layout = layout;
            this.progress = progress;
            this.view = view;
            this.selected = selected;
            this.select = select;
            texture = new LoadedTexture(capi);
            foreach (NodeDef node in web.Nodes.Values)
            {
                if (node.Icon == null) continue;
                var code = new AssetLocation(node.Icon);
                CollectibleObject thing = capi.World.GetItem(code) ?? (CollectibleObject)capi.World.GetBlock(code);
                if (thing != null) icons[node.Code] = new DummySlot(new ItemStack(thing));
            }
        }

        public void Redraw() => outdated = true;

        /// <summary>The view with the interface scale worked in, for drawing and the mouse.</summary>
        WebView Scaled => new() { X = view.X, Y = view.Y, Zoom = scaled(view.Zoom) };

        public override void ComposeElements(Context ctxStatic, ImageSurface surface) => Bounds.CalcWorldBounds();

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (outdated) DrawTexture();
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds);

            api.Render.PushScissor(Bounds, true);
            WebView now = Scaled;
            float size = (float)(WebLayout.NodeSize * 0.42 * now.Zoom);
            foreach (var (code, slot) in icons)
            {
                var (x, y) = now.ToScreen(layout.Positions[code], Bounds.InnerWidth, Bounds.InnerHeight);
                if (x < -size || y < -size || x > Bounds.InnerWidth + size || y > Bounds.InnerHeight + size) continue;
                int color = progress().Open.Contains(code) ? ColorUtil.WhiteArgb : ColorUtil.ColorFromRgba(110, 110, 110, 255);
                api.Render.RenderItemstackToGui(slot, Bounds.renderX + x, Bounds.renderY + y, 100, size, color, true, false, false);
            }
            api.Render.PopScissor();
        }

        void DrawTexture()
        {
            outdated = false;
            using var surface = new ImageSurface(Format.Argb32, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
            using (Context ctx = genContext(surface))
            {
                WebPainter.Draw(ctx, Bounds.InnerWidth, Bounds.InnerHeight, web, layout, progress(), Scaled, selected(), branch => Lang.Get("techweb:branch-" + branch), node => Lang.Get(node.Title));
            }
            generateTexture(surface, ref texture);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            pressed = true;
            dragged = false;
            (lastX, lastY) = (args.X, args.Y);
            args.Handled = true;
        }

        public override void OnMouseMove(ICoreClientAPI api, MouseEvent args)
        {
            if (!pressed) return;
            int dx = args.X - lastX, dy = args.Y - lastY;
            if (!dragged && Math.Abs(dx) + Math.Abs(dy) < 5) return;
            dragged = true;
            (lastX, lastY) = (args.X, args.Y);
            MoveBy(-dx / scaled(view.Zoom), -dy / scaled(view.Zoom));
            args.Handled = true;
        }

        void MoveBy(double dx, double dy)
        {
            view.X = Limit(view.X + dx, layout.Positions.Values.Select(at => at.x));
            view.Y = Limit(view.Y + dy, layout.Positions.Values.Select(at => at.y));
            outdated = true;
        }

        static double Limit(double value, IEnumerable<double> all) => all.Any() ? GameMath.Clamp(value, all.Min(), all.Max()) : 0;

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
        {
            if (pressed && !dragged && IsPositionInside(args.X, args.Y))
            {
                var (x, y) = Scaled.ToWeb(args.X - Bounds.absX, args.Y - Bounds.absY, Bounds.InnerWidth, Bounds.InnerHeight);
                if (layout.NodeAt(x, y) is string node)
                {
                    api.Gui.PlaySound("menubutton_press");
                    select(node);
                }
            }
            pressed = false;
        }

        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (!IsPositionInside(api.Input.MouseX, api.Input.MouseY)) return;
            view.Zoom = GameMath.Clamp(view.Zoom * Math.Pow(1.15, Math.Sign(args.delta)), MinZoom, MaxZoom);
            outdated = true;
            args.SetHandled();
        }

        public override void Dispose()
        {
            texture?.Dispose();
            texture = null;
            base.Dispose();
        }
    }
}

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
    /// <summary>
    /// The tabs of the topics, the page of one of them and the text about a node, for the mod's own window and for its tab in the journal of the Research mod.
    /// Both show the same topic and node.
    /// </summary>
    public class WebPage
    {
        /// <summary>Colors that read well on the pages of the book.</summary>
        static readonly double[] Ink = { 0.2, 0.125, 0.07, 1 }, FadedInk = { 0.43, 0.34, 0.25, 1 }, LinkInk = { 0.5, 0.2, 0.05, 1 };
        const double BarWidth = 16, TabsGap = 8;
        public const string Protocol = "techwebnode";

        readonly ICoreClientAPI capi;
        readonly WebContent web;
        readonly Func<Progress> progress;
        /// <summary>Where it is laid out now, and whether that is in the book.</summary>
        readonly Dictionary<GuiComposer, bool> shown = new();

        public List<TopicPage> Pages { get; }
        public TopicPage Current { get; private set; }
        public string Selected { get; private set; }

        public WebPage(ICoreClientAPI capi, WebContent web, Func<Progress> progress)
        {
            this.capi = capi;
            this.web = web;
            this.progress = progress;
            Pages = Topics.All.Select(topic => new TopicPage(web, topic)).Where(page => page.Nodes.Count > 0).ToList();
            // The names of nodes in the text lead to them. Not from within the click, which the text is still working through
            capi.RegisterLinkProtocol(Protocol, link => capi.Event.EnqueueMainThreadTask(() => Select(link.Href.Substring(Protocol.Length + 3)), Protocol));
        }

        /// <summary>The next thing within reach, or else the first.</summary>
        string NextOf(IEnumerable<NodeDef> nodes) => (nodes.FirstOrDefault(node => !progress().Open.Contains(node.Code) && web.IsReachable(node, progress().Open)) ?? nodes.FirstOrDefault())?.Code;

        static double TabsHeight(int count, double width) => WebPainter.TabRows(count, width) * WebPainter.TabRow + TabsGap;

        /// <summary>Across both pages, except for a column on the right one for the text.</summary>
        public void AddToBook(GuiComposer gui, ElementBounds left, ElementBounds right)
        {
            const double Gap = 14, HintHeight = 40;
            double textWidth = GameMath.Clamp(right.fixedWidth * 0.62, 190, 310), end = right.fixedX + right.fixedWidth, width = end - left.fixedX;
            double tabs = TabsHeight(Pages.Count, width), top = left.fixedY + tabs, height = left.fixedHeight - tabs;
            // A fresh sheet over the spine, where names would be too dark to read
            gui.AddStaticCustomDraw(ElementBounds.Fixed(left.fixedX - 4, left.fixedY - 2, width + 8, left.fixedHeight + 4), (ctx, _, at) =>
            {
                GuiElement.RoundRectangle(ctx, at.drawX, at.drawY, at.OuterWidth, at.OuterHeight, 3);
                ctx.SetSourceRGBA(0.89, 0.81, 0.65, 0.82);
                ctx.Fill();
            });
            Add(gui, ElementBounds.Fixed(left.fixedX, left.fixedY, width, tabs - TabsGap), ElementBounds.Fixed(left.fixedX, top, width - textWidth - Gap, height), ElementBounds.Fixed(end - textWidth, top, textWidth, height - HintHeight - 8), true);
            gui.AddStaticText(Lang.Get("techweb:hint-short"), CairoFont.WhiteDetailText().WithColor(FadedInk), ElementBounds.Fixed(end - textWidth, top + height - HintHeight, textWidth, HintHeight));
        }

        /// <summary>For a window that has no paper of its own.</summary>
        public void AddToWindow(GuiComposer gui, ElementBounds webBounds, ElementBounds textBounds)
        {
            const double Edge = 10;
            gui.AddStaticCustomDraw(webBounds, (ctx, _, at) =>
            {
                GuiElement.RoundRectangle(ctx, at.drawX, at.drawY, at.OuterWidth, at.OuterHeight, 3);
                ctx.SetSourceRGB(0.875, 0.79, 0.625);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(Ink);
                ctx.LineWidth = 2;
                ctx.Stroke();
            });
            double width = webBounds.fixedWidth - Edge * 2, tabs = TabsHeight(Pages.Count, width);
            Add(gui, ElementBounds.Fixed(webBounds.fixedX + Edge, webBounds.fixedY + Edge, width, tabs - TabsGap), ElementBounds.Fixed(webBounds.fixedX + Edge, webBounds.fixedY + Edge + tabs, width, webBounds.fixedHeight - Edge * 2 - tabs), textBounds, false);
        }

        /// <summary>Call Composed when all is laid out, and Closed at the end.</summary>
        void Add(GuiComposer gui, ElementBounds tabBounds, ElementBounds webBounds, ElementBounds textBounds, bool book)
        {
            // Starts where the player is
            if (Selected == null) Choose(NextOf(web.Nodes.Values));
            ElementBounds clip = textBounds.FlatCopy().WithFixedWidth(textBounds.fixedWidth - BarWidth - 6);
            ElementBounds text = ElementBounds.Fixed(0, 0, clip.fixedWidth, clip.fixedHeight);
            gui.AddInteractiveElement(new GuiElementTopics(capi, tabBounds, this, progress), "topics")
                .AddInteractiveElement(new GuiElementWeb(capi, webBounds, web, this, progress), "web")
                .BeginClip(clip)
                .AddRichtext(Words(book), text, "text")
                .EndClip()
                .AddInteractiveElement(new QuietScrollbar(capi, value =>
                {
                    text.fixedY = -value;
                    text.CalcWorldBounds();
                }, ElementBounds.Fixed(textBounds.fixedX + textBounds.fixedWidth - BarWidth, textBounds.fixedY, BarWidth, textBounds.fixedHeight)), "scrollbar");
            shown[gui] = book;
        }

        public void Composed(GuiComposer gui) => gui.GetScrollbar("scrollbar").SetHeights((float)gui.GetRichtext("text").Bounds.ParentBounds.fixedHeight, (float)gui.GetRichtext("text").Bounds.fixedHeight);

        public void Closed(bool book)
        {
            foreach (GuiComposer gui in shown.Where(entry => entry.Value == book).Select(entry => entry.Key).ToList()) shown.Remove(gui);
        }

        void Choose(string node)
        {
            Selected = node;
            Current = Pages.Find(page => node != null && page.Places.ContainsKey(node)) ?? Pages.FirstOrDefault();
        }

        /// <summary>Turns to the node's page if it is on another one.</summary>
        public void Select(string node)
        {
            if (!web.Nodes.ContainsKey(node)) return;
            Choose(node);
            Refresh();
            foreach (GuiComposer gui in shown.Keys)
            {
                ((GuiElementWeb)gui.GetElement("web")).Show(node);
                gui.GetScrollbar("scrollbar").SetScrollbarPosition(0);
            }
        }

        public void TurnTo(TopicPage page) => Select(NextOf(page.Nodes));

        public void Refresh()
        {
            foreach (var (gui, book) in shown)
            {
                ((GuiElementTopics)gui.GetElement("topics")).Redraw();
                ((GuiElementWeb)gui.GetElement("web")).Redraw();
                gui.GetRichtext("text").SetNewText(Words(book));
                Composed(gui);
            }
        }

        RichTextComponentBase[] Words(bool book)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15);
            RichTextComponentBase[] words = VtmlUtil.Richtextify(capi, Describe(book), book ? font.WithColor(Ink) : font);
            // The game gives links a light color
            if (book) foreach (LinkTextComponent link in words.OfType<LinkTextComponent>()) link.Font = link.Font.Clone().WithColor(LinkInk);
            return words;
        }

        string Describe(bool book) => Selected != null && web.Nodes.TryGetValue(Selected, out NodeDef node)
            ? NodeText.Of(web, node, progress(), TechWebSystem.Of(capi).GivesStats, code => (capi.World.GetItem(code) ?? (CollectibleObject)capi.World.GetBlock(code)) is CollectibleObject thing ? new ItemStack(thing).GetName() : null, book)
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

    /// <summary>The mod's own window. The topics are on the left, what is known about the chosen node on the right.</summary>
    public class WebDialog : GuiDialog
    {
        const double TextWidth = 340, Pad = 20;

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
            // As large as the pages need, if the screen has room
            double width = GameMath.Clamp(capi.Render.FrameWidth / RuntimeEnv.GUIScale - TextWidth - 100, 480, 1000), height = GameMath.Clamp(capi.Render.FrameHeight / RuntimeEnv.GUIScale - 150, 400, 680);
            ElementBounds webBounds = ElementBounds.Fixed(0, 30, width, height);
            ElementBounds textBounds = ElementBounds.Fixed(width + Pad, 30, TextWidth, height);
            ElementBounds hintBounds = ElementBounds.Fixed(0, 30 + height + 8, width + Pad + TextWidth, 22);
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
            page.AddToWindow(composer, webBounds, textBounds);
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
                "<i>" + Lang.Get("techweb:branch-line", Lang.Get("techweb:topic-" + web.TopicOf(node)), Lang.Get(open ? "techweb:state-open" : web.IsReachable(node, progress.Open) ? "techweb:state-reachable" : "techweb:state-locked")) + "</i>",
                Lang.Get(node.Text)
            };

            if (!open)
            {
                var needs = new List<string>();
                needs.AddRange(node.Parents.Select(parent => Mark(paper, progress.Open.Contains(parent), Lang.Get("techweb:need-parent", Link(web.Nodes[parent])))));
                needs.AddRange(node.Needs.Select(need =>
                {
                    int have = web.Understanding(progress.Open, need.Key);
                    return Mark(paper, have >= need.Value, Lang.Get("techweb:need-understanding", Lang.Get("techweb:branch-" + need.Key), Math.Min(have, need.Value), need.Value));
                }));
                needs.AddRange(node.Steps.Select((step, i) => Mark(paper, progress.IsDone(node, i), Lang.Get(step.Text))));
                if (needs.Count > 0) parts.Add("<strong>" + Lang.Get("techweb:needs") + "</strong>\n" + string.Join("\n", needs));
            }

            var leads = web.Nodes.Values.Where(other => other.Parents.Contains(node.Code)).Select(Link).ToList();
            if (leads.Count > 0) parts.Add("<strong>" + Lang.Get("techweb:leads") + "</strong>\n" + string.Join(", ", leads));

            var gives = new List<string> { Lang.Get("techweb:gives-understanding", Lang.Get("techweb:branch-" + node.Branch), node.Points) };
            gives.AddRange(node.Recipes.Select(code => code.Contains('*') ? Lang.GetIfExists("techweb:recipe-" + code.Replace(":", "-").Replace("*", "any")) : nameOf(new AssetLocation(code)))
                .Where(name => name != null).Distinct().Select(name => Lang.Get("techweb:gives-recipe", name)));
            if (showStats) gives.AddRange(node.Stats.Select(stat => Lang.Get("techweb:stat-" + stat.Key, (int)Math.Round(Math.Abs(stat.Value) * 100))));
            parts.Add("<strong>" + Lang.Get("techweb:gives") + "</strong>\n" + string.Join("\n", gives.Select(line => "• " + line)));
            return string.Join("\n\n", parts);
        }

        static string Link(NodeDef node) => "<a href=\"" + WebPage.Protocol + "://" + node.Code + "\">" + Lang.Get(node.Title) + "</a>";

        static string Mark(bool paper, bool done, string text) => "<font color=\"" + (done ? paper ? "#2c6b32" : "#8fd694" : paper ? "#6e5740" : "#c9b89a") + "\">" + (done ? "✓ " : "○ ") + text + "</font>";
    }

    /// <summary>A tab for each topic, with how far the player has come in it.</summary>
    public class GuiElementTopics : GuiElement
    {
        readonly WebPage page;
        readonly Func<Progress> progress;
        LoadedTexture texture;
        bool outdated = true;

        public GuiElementTopics(ICoreClientAPI capi, ElementBounds bounds, WebPage page, Func<Progress> progress) : base(capi, bounds)
        {
            this.page = page;
            this.progress = progress;
            texture = new LoadedTexture(capi);
        }

        public void Redraw() => outdated = true;

        public override void ComposeElements(Context ctxStatic, ImageSurface surface) => Bounds.CalcWorldBounds();

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (outdated)
            {
                outdated = false;
                using var surface = new ImageSurface(Format.Argb32, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
                using (Context ctx = genContext(surface))
                {
                    ctx.Scale(scaled(1), scaled(1));
                    WebPainter.DrawTabs(ctx, Bounds.InnerWidth / scaled(1), page.Pages.Select(one => (one.Topic, Lang.Get("techweb:topic-" + one.Topic), Lang.Get("techweb:topic-count", one.Nodes.Count(node => progress().Open.Contains(node.Code)), one.Nodes.Count))).ToList(), page.Current?.Topic);
                }
                generateTexture(surface, ref texture);
            }
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            args.Handled = true;
            double x = (args.X - Bounds.absX) / scaled(1), y = (args.Y - Bounds.absY) / scaled(1);
            for (int i = 0; i < page.Pages.Count; i++)
            {
                var tab = WebPainter.TabAt(i, page.Pages.Count, Bounds.InnerWidth / scaled(1));
                if (x < tab.X || x >= tab.X + tab.Width || y < tab.Y || y >= tab.Y + WebPainter.TabRow) continue;
                if (page.Pages[i] == page.Current) return;
                api.Gui.PlaySound("menubutton_press");
                page.TurnTo(page.Pages[i]);
                return;
            }
        }

        public override void Dispose()
        {
            texture?.Dispose();
            texture = null;
            base.Dispose();
        }
    }

    /// <summary>The page of one topic. It can be moved if there isn't room for all of it.</summary>
    public class GuiElementWeb : GuiElement
    {
        const double MarkSize = 17, WheelStep = 60;

        readonly WebContent web;
        readonly WebPage page;
        readonly Func<Progress> progress;
        readonly Dictionary<string, DummySlot> icons = new();

        LoadedTexture texture, mark;
        PageView view;
        bool outdated = true, pressed, dragged;
        int lastX, lastY;

        public GuiElementWeb(ICoreClientAPI capi, ElementBounds bounds, WebContent web, WebPage page, Func<Progress> progress) : base(capi, bounds)
        {
            this.web = web;
            this.page = page;
            this.progress = progress;
            texture = new LoadedTexture(capi);
            mark = new LoadedTexture(capi);
            foreach (NodeDef node in web.Nodes.Values)
            {
                if (node.Icon == null) continue;
                var code = new AssetLocation(node.Icon);
                CollectibleObject thing = capi.World.GetItem(code) ?? (CollectibleObject)capi.World.GetBlock(code);
                if (thing != null) icons[node.Code] = new DummySlot(new ItemStack(thing));
            }
        }

        public void Redraw() => outdated = true;

        /// <summary>The topic's page at the size of this element.</summary>
        public PageView View
        {
            get
            {
                if (view?.Page == page.Current) return view;
                view = new PageView(page.Current, Bounds.InnerWidth / scaled(1), Bounds.InnerHeight / scaled(1));
                if (page.Selected != null) view.Show(page.Selected);
                return view;
            }
        }

        public void Show(string node)
        {
            View.Show(node);
            outdated = true;
        }

        public override void ComposeElements(Context ctxStatic, ImageSurface surface)
        {
            Bounds.CalcWorldBounds();
            int size = (int)Math.Ceiling(scaled(MarkSize));
            using var tick = new ImageSurface(Format.Argb32, size, size);
            using (Context ctx = genContext(tick)) WebPainter.DrawMark(ctx, size);
            generateTexture(tick, ref mark);
        }

        public override void RenderInteractiveElements(float deltaTime)
        {
            if (page.Current == null) return;
            if (outdated) DrawTexture();
            api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds);

            ElementBounds below = ElementBounds.Fixed(0, View.Top, View.Width, View.Height - View.Top).WithParent(Bounds);
            below.CalcWorldBounds();
            api.Render.PushScissor(below, true);
            float size = (float)scaled(PageView.NodeSize * 0.42);
            foreach (NodeDef node in View.Page.Nodes)
            {
                var (x, y) = View.PlaceOf(node.Code);
                if (x < -PageView.NodeSize || y < -PageView.NodeSize || x > View.Width + PageView.NodeSize || y > View.Height + PageView.NodeSize) continue;
                bool open = progress().Open.Contains(node.Code);
                int color = open || web.IsReachable(node, progress().Open) ? ColorUtil.WhiteArgb : ColorUtil.ToRgba(150, 95, 95, 95);
                if (icons.TryGetValue(node.Code, out DummySlot slot)) api.Render.RenderItemstackToGui(slot, Bounds.renderX + scaled(x), Bounds.renderY + scaled(y), 100, size, color, true, false, false);
                if (open) api.Render.Render2DTexturePremultipliedAlpha(mark.TextureId, Bounds.renderX + scaled(x + PageView.NodeSize / 2 - MarkSize * 0.6), Bounds.renderY + scaled(y - PageView.NodeSize / 2 - MarkSize * 0.4), mark.Width, mark.Height, 250);
            }
            api.Render.PopScissor();
        }

        void DrawTexture()
        {
            outdated = false;
            using var surface = new ImageSurface(Format.Argb32, Bounds.OuterWidthInt, Bounds.OuterHeightInt);
            using (Context ctx = genContext(surface))
            {
                ctx.Scale(scaled(1), scaled(1));
                WebPainter.DrawPage(ctx, web, View, progress(), page.Selected, age => Lang.Get("techweb:age-" + age), node => Lang.Get(node.Title));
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
            View.ScrollTo(View.ScrollX - dx / scaled(1), View.ScrollY - dy / scaled(1));
            outdated = true;
            args.Handled = true;
        }

        public override void OnMouseUp(ICoreClientAPI api, MouseEvent args)
        {
            if (pressed && !dragged && IsPositionInside(args.X, args.Y) && page.Current != null && View.NodeAt((args.X - Bounds.absX) / scaled(1), (args.Y - Bounds.absY) / scaled(1)) is string node)
            {
                api.Gui.PlaySound("menubutton_press");
                page.Select(node);
            }
            pressed = false;
        }

        /// <summary>Down the page, or sideways if that is where the rest of it is.</summary>
        public override void OnMouseWheel(ICoreClientAPI api, MouseWheelEventArgs args)
        {
            if (page.Current == null || !IsPositionInside(api.Input.MouseX, api.Input.MouseY)) return;
            double step = -Math.Sign(args.delta) * WheelStep;
            if (View.MostY > 0) View.ScrollTo(View.ScrollX, View.ScrollY + step);
            else View.ScrollTo(View.ScrollX + step, View.ScrollY);
            outdated = true;
            args.SetHandled();
        }

        public override void Dispose()
        {
            texture?.Dispose();
            mark?.Dispose();
            texture = mark = null;
            base.Dispose();
        }
    }
}

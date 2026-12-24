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
    /// <summary>The web on the left, what is known about the chosen node on the right.</summary>
    public class WebDialog : GuiDialog
    {
        const double WebWidth = 760, WebHeight = 560, TextWidth = 320, Pad = 20;

        readonly WebContent web;
        readonly WebLayout layout;
        readonly Func<Progress> progress;
        readonly WebView view = new() { Zoom = 0.75 };
        string selected;

        public override string ToggleKeyCombinationCode => null;
        public override bool PrefersUngrabbedMouse => true;

        public WebDialog(ICoreClientAPI capi, WebContent web, Func<Progress> progress) : base(capi)
        {
            this.web = web;
            this.progress = progress;
            layout = new WebLayout(web);
        }

        public override void OnGuiOpened()
        {
            base.OnGuiOpened();
            // Start where the player is: at the next thing within reach
            selected ??= (web.Nodes.Values.FirstOrDefault(node => !progress().Open.Contains(node.Code) && web.IsReachable(node, progress().Open)) ?? web.Nodes.Values.FirstOrDefault())?.Code;
            if (selected != null) (view.X, view.Y) = layout.Positions[selected];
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

            ClearComposers();
            GuiComposer composer = capi.Gui.CreateCompo("techweb", dialogBounds)
                .AddShadedDialogBG(background)
                .AddDialogTitleBar(Lang.Get("techweb:title"), () => TryClose())
                .BeginChildElements(background)
                .AddInteractiveElement(new GuiElementWeb(capi, webBounds, web, layout, progress, view, () => selected, Select), "web")
                .AddRichtext(Describe(), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15), textBounds, "text")
                .AddStaticText(Lang.Get("techweb:hint"), CairoFont.WhiteDetailText(), hintBounds)
                .EndChildElements();
            SingleComposer = composer.Compose();
        }

        void Select(string node)
        {
            selected = node;
            Refresh();
        }

        public void Refresh()
        {
            if (!IsOpened() || SingleComposer == null) return;
            ((GuiElementWeb)SingleComposer.GetElement("web")).Redraw();
            SingleComposer.GetRichtext("text").SetNewText(Describe(), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.15));
        }

        string Describe() => selected != null && web.Nodes.TryGetValue(selected, out NodeDef node)
            ? NodeText.Of(web, node, progress(), TechWebSystem.Of(capi).GivesStats, code => (capi.World.GetItem(code) ?? (CollectibleObject)capi.World.GetBlock(code)) is CollectibleObject thing ? new ItemStack(thing).GetName() : null)
            : Lang.Get("techweb:choose");

        public override void Dispose()
        {
            ClearComposers();
            base.Dispose();
        }
    }

    /// <summary>The text beside the web.</summary>
    public static class NodeText
    {
        public static string Of(WebContent web, NodeDef node, Progress progress, bool showStats, System.Func<AssetLocation, string> nameOf)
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
                needs.AddRange(node.Parents.Select(parent => Mark(progress.Open.Contains(parent), Lang.Get("techweb:need-parent", Lang.Get(web.Nodes[parent].Title)))));
                needs.AddRange(node.Needs.Select(need =>
                {
                    int have = web.Understanding(progress.Open, need.Key);
                    return Mark(have >= need.Value, Lang.Get("techweb:need-understanding", Lang.Get("techweb:branch-" + need.Key), Math.Min(have, need.Value), need.Value));
                }));
                needs.AddRange(node.Steps.Select((step, i) => Mark(progress.IsDone(node, i), Lang.Get(step.Text))));
                if (needs.Count > 0) parts.Add("<strong>" + Lang.Get("techweb:needs") + "</strong>\n" + string.Join("\n", needs));
            }

            var gives = new List<string> { Lang.Get("techweb:gives-understanding", Lang.Get("techweb:branch-" + node.Branch), node.Points) };
            gives.AddRange(node.Recipes.Select(code => code.Contains('*') ? Lang.GetIfExists("techweb:recipe-" + code.Replace(":", "-").Replace("*", "any")) : nameOf(new AssetLocation(code)))
                .Where(name => name != null).Distinct().Select(name => Lang.Get("techweb:gives-recipe", name)));
            if (showStats) gives.AddRange(node.Stats.Select(stat => Lang.Get("techweb:stat-" + stat.Key, (int)Math.Round(Math.Abs(stat.Value) * 100))));
            parts.Add("<strong>" + Lang.Get("techweb:gives") + "</strong>\n" + string.Join("\n", gives.Select(line => "• " + line)));
            return string.Join("\n\n", parts);
        }

        static string Mark(bool done, string text) => done ? "<font color=\"#8fd694\">✓ " + text + "</font>" : "<font color=\"#c9b89a\">○ " + text + "</font>";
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

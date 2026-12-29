using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Client to server: the player sets a bookmark, or takes one off.</summary>
    [ProtoContract]
    public class BookmarkPacket
    {
        [ProtoMember(1)] public string Page;
        [ProtoMember(2)] public bool On;
    }

    /// <summary>The pages the player marked, the same ones in the journal and in the full wiki.</summary>
    public class Bookmarks
    {
        /// <summary>The tab that lists them.</summary>
        public const string Category = "research-bookmarks";

        readonly System.Func<KnowledgeBook> book;
        readonly WikiFamilies families;
        readonly Action<BookmarkPacket> send;
        HashSet<string> pages;

        public Bookmarks(System.Func<KnowledgeBook> book, WikiFamilies families, Action<BookmarkPacket> send)
        {
            this.book = book;
            this.families = families;
            this.send = send;
        }

        /// <summary>To look again after the book has changed, or once things are sorted into pages.</summary>
        public void Outdate() => pages = null;

        /// <summary>All versions of a thing share a page, so any of them stands for it.</summary>
        string Common(string code) => families?.Of(code) is WikiFamily family ? CodeOf(family) : code;
        static string CodeOf(WikiFamily family) => GuiHandbookItemStackPage.PageCodeForStack(family.Versions[0]);

        public string CodeOf(ItemStack stack) => families?.Of(stack) is WikiFamily family ? CodeOf(family) : JournalNews.PageOf(stack.Collectible);
        public string CodeOf(GuiHandbookPage page) => page is GuiHandbookItemStackPage { Stack: not null } thing ? CodeOf(thing.Stack) : page.PageCode;

        HashSet<string> Pages => pages ??= book().Bookmarks.Select(Common).ToHashSet();
        public bool Any => Pages.Count > 0;
        public bool Has(ItemStack stack) => Any && Pages.Contains(CodeOf(stack));
        public bool Has(GuiHandbookPage page) => Any && Pages.Contains(CodeOf(page));
        public IEnumerable<string> Codes => Pages;

        /// <summary>Sets a page's bookmark, or takes it off. Returns whether it has one now.</summary>
        public bool Toggle(GuiHandbookPage page)
        {
            string code = CodeOf(page);
            bool on = !Has(page);
            // Including those set on another version of it, before a mod or an update sorted the pages in another way
            foreach (string old in on ? new[] { code } : book().Bookmarks.Where(one => Common(one) == code).ToArray())
            {
                var packet = new BookmarkPacket { Page = old, On = on };
                book().Mark(packet);
                send?.Invoke(packet);
            }
            Outdate();
            return on;
        }
    }

    /// <summary>A ribbon in the upper right corner of a page. A click sets the bookmark or takes it off.</summary>
    public class BookmarkMark : RichTextComponentBase
    {
        const double Width = 18, Height = 28, Space = 12;
        readonly ICoreClientAPI capi;
        readonly Action toggle;
        public bool On { get; }
        LoadedTexture tip;

        public BookmarkMark(ICoreClientAPI capi, bool on, Action toggle) : base(capi)
        {
            this.capi = capi;
            this.toggle = toggle;
            On = on;
            Float = EnumFloat.Right;
            BoundsPerLine = new[] { new LineRectangled(0, 0, GuiElement.scaled(Width + 2 * Space), GuiElement.scaled(Height + 4)) };
        }

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            LineRectangled bounds = BoundsPerLine[0];
            bounds.X = GetCurrentFlowPathSection(flowPath, lineY).X2 - bounds.Width;
            bounds.Y = lineY;
            nextOffsetX = offsetX;
            return EnumCalcBoundsResult.Continue;
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            ctx.Save();
            ctx.Translate(BoundsPerLine[0].X + GuiElement.scaled(Space), BoundsPerLine[0].Y);
            ctx.Scale(RuntimeEnv.GUIScale, RuntimeEnv.GUIScale);
            Draw(ctx, Width, Height, On);
            ctx.Restore();
        }

        /// <summary>Red once it is set, else only its outline.</summary>
        public static void Draw(Context ctx, double width, double height, bool on)
        {
            ctx.NewPath();
            ctx.MoveTo(1, 1);
            ctx.LineTo(width - 1, 1);
            ctx.LineTo(width - 1, height - 1);
            ctx.LineTo(width / 2, height - 1 - width * 0.4);
            ctx.LineTo(1, height - 1);
            ctx.ClosePath();
            if (on) ctx.SetSourceRGBA(0.8, 0.2, 0.16, 1); else ctx.SetSourceRGBA(1, 1, 1, 0.07);
            ctx.FillPreserve();
            if (on) ctx.SetSourceRGBA(1, 0.62, 0.5, 1); else ctx.SetSourceRGBA(1, 1, 1, 0.55);
            ctx.LineWidth = 1.5;
            ctx.Stroke();
        }

        bool Hits(double x, double y) => BoundsPerLine[0].PointInside(x, y);

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            int mouseX = api.Input.MouseX, mouseY = api.Input.MouseY;
            if (!Hits(mouseX - renderX, mouseY - renderY)) return;
            ElementBounds window = api.Render.ScissorStack.Count > 0 ? api.Render.ScissorStack.Peek() : null;
            if (window != null && (mouseY < window.renderY || mouseY > window.renderY + window.InnerHeight)) return;
            tip ??= new TextTextureUtil(capi).GenTextTexture(Lang.Get(On ? "research:bookmark-remove" : "research:bookmark-add"), CairoFont.WhiteSmallText(), new TextBackground { FillColor = GuiStyle.DialogStrongBgColor, Padding = 5, Radius = 2 });
            api.Render.Render2DTexturePremultipliedAlpha(tip.TextureId, renderX + BoundsPerLine[0].X - tip.Width, renderY + BoundsPerLine[0].Y, tip.Width, tip.Height, 200);
        }

        public override void OnMouseDown(MouseEvent args)
        {
            if (!Hits(args.X, args.Y)) return;
            args.Handled = true;
            api.Gui.PlaySound("menubutton_press");
            toggle();
        }

        public override void Dispose()
        {
            tip?.Dispose();
            tip = null;
        }

        /// <summary>Puts the ribbon on a page that is about to be shown.</summary>
        /// <param name="toggled">Shows the window anew. Called after the click is through.</param>
        public static void AddTo(GuiElementRichtext text, ICoreClientAPI capi, GuiHandbookPage page, Action<bool> toggled)
        {
            Bookmarks bookmarks = ResearchSystem.Of(capi)?.Client?.Bookmarks;
            if (bookmarks == null || text?.Components == null) return;
            var mark = new BookmarkMark(capi, bookmarks.Has(page), () => capi.Event.EnqueueMainThreadTask(() => toggled(bookmarks.Toggle(page)), "bookmark"));
            text.Components = text.Components.Prepend(mark).ToArray();
        }
    }
}

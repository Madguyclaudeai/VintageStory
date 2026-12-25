using System;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Research
{
    /// <summary>
    /// A small journal in the corner of the screen, with the key that opens it on its cover. Shows a red exclamation point when
    /// something was written in since the player last opened it, instead of a message across the screen.
    /// </summary>
    public class JournalSymbol : HudElement
    {
        /// <summary>How large it is, how far from the edges, and for how many seconds the mark hops when it appears.</summary>
        const double Size = 44, Margin = 14, HopTime = 2;
        static readonly Vec4f Quiet = new(1, 1, 1, 0.65f), Loud = new(1, 1, 1, 1);

        readonly Func<bool> shown, news;
        readonly Func<string> key;
        readonly Action open;
        readonly Func<string> corner;
        LoadedTexture book, mark;
        string drawnKey;
        float drawnScale;
        bool hadNews;
        double hopping;

        public JournalSymbol(ICoreClientAPI capi, Func<bool> shown, Func<bool> news, Func<string> key, Func<string> corner, Action open) : base(capi)
        {
            this.shown = shown;
            this.news = news;
            this.key = key;
            this.corner = corner;
            this.open = open;
            book = new LoadedTexture(capi);
            mark = new LoadedTexture(capi);
        }

        public override bool Focusable => false;
        public override double DrawOrder => 0.05;

        /// <summary>The upper left corner in pixels, or null if it is switched off.</summary>
        public static (double X, double Y)? PlaceFor(string corner, double width, double height, double scale)
        {
            string place = (corner ?? "bottomright").ToLowerInvariant();
            if (place is "off" or "none" or "false") return null;
            double size = Size * scale, margin = Margin * scale;
            return (place.EndsWith("left") ? margin : width - margin - size, place.StartsWith("top") ? margin : height - margin - size);
        }

        (double X, double Y)? Place => shown() ? PlaceFor(corner(), capi.Render.FrameWidth, capi.Render.FrameHeight, RuntimeEnv.GUIScale) : null;

        public override void OnRenderGUI(float deltaTime)
        {
            if (Place is not var (x, y)) return;
            string letter = key();
            if (letter != drawnKey || drawnScale != RuntimeEnv.GUIScale) Draw(letter);

            bool has = news();
            if (has && !hadNews) hopping = HopTime;
            hadNews = has;
            hopping = Math.Max(0, hopping - deltaTime);
            // The one time it appears it hops a few times, then stands still
            double hop = Math.Abs(Math.Sin(hopping / HopTime * Math.PI * 4)) * hopping / HopTime * GuiElement.scaled(8);

            // Behind the windows, as other parts of the screen are
            capi.Render.GlPushMatrix();
            capi.Render.GlTranslate(0, 0, -150);
            capi.Render.Render2DTexturePremultipliedAlpha(book.TextureId, x, y, book.Width, book.Height, 50, has ? Loud : Quiet);
            if (has) capi.Render.Render2DTexturePremultipliedAlpha(mark.TextureId, x + GuiElement.scaled(Size - 14), y - GuiElement.scaled(8) - hop, mark.Width, mark.Height, 51, Loud);
            capi.Render.GlPopMatrix();
        }

        public override void OnMouseDown(MouseEvent args)
        {
            double size = GuiElement.scaled(Size);
            if (args.Handled || Place is not var (x, y) || args.X < x || args.Y < y || args.X > x + size || args.Y > y + size) return;
            args.Handled = true;
            open();
        }

        void Draw(string letter)
        {
            drawnKey = letter;
            drawnScale = RuntimeEnv.GUIScale;
            Fill(ref book, Size, Size, ctx => DrawBook(ctx, letter));
            Fill(ref mark, 16, 28, DrawMark);
        }

        void Fill(ref LoadedTexture texture, double width, double height, Action<Context> draw)
        {
            using var surface = new ImageSurface(Format.Argb32, (int)Math.Ceiling(GuiElement.scaled(width)), (int)Math.Ceiling(GuiElement.scaled(height)));
            using var ctx = new Context(surface);
            ctx.Scale(RuntimeEnv.GUIScale, RuntimeEnv.GUIScale);
            draw(ctx);
            capi.Gui.LoadOrUpdateCairoTexture(surface, true, ref texture);
        }

        static void Shape(Context ctx, double x, double y, double width, double height, double radius, double red, double green, double blue)
        {
            ctx.NewPath();
            ctx.Arc(x + width - radius, y + radius, radius, -Math.PI / 2, 0);
            ctx.Arc(x + width - radius, y + height - radius, radius, 0, Math.PI / 2);
            ctx.Arc(x + radius, y + height - radius, radius, Math.PI / 2, Math.PI);
            ctx.Arc(x + radius, y + radius, radius, Math.PI, Math.PI * 1.5);
            ctx.ClosePath();
            ctx.SetSourceRGBA(red, green, blue, 1);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(0.12, 0.07, 0.04, 1);
            ctx.LineWidth = 1.5;
            ctx.Stroke();
        }

        /// <summary>A closed leather book, 44 by 44: back cover, pages, front cover with a spine, and the key.</summary>
        public static void DrawBook(Context ctx, string letter)
        {
            Shape(ctx, 7, 4, 32, 38, 3, 0.36, 0.2, 0.1);
            Shape(ctx, 9, 6, 28, 33, 1.5, 0.9, 0.84, 0.68);
            Shape(ctx, 5, 2, 31, 36, 3, 0.52, 0.3, 0.16);
            Shape(ctx, 5, 2, 7, 36, 3, 0.42, 0.23, 0.12);
            ctx.SetSourceRGBA(0.85, 0.66, 0.32, 1);
            ctx.LineWidth = 1;
            ctx.Rectangle(15, 5.5, 18, 29);
            ctx.Stroke();

            ctx.SelectFontFace(GuiStyle.StandardFontName, FontSlant.Normal, FontWeight.Bold);
            ctx.SetFontSize(16);
            TextExtents size = ctx.TextExtents(letter);
            if (size.Width > 16)
            {
                ctx.SetFontSize(16 * 16 / size.Width);
                size = ctx.TextExtents(letter);
            }
            ctx.SetSourceRGBA(0.98, 0.85, 0.52, 1);
            ctx.MoveTo(24 - size.Width / 2 - size.XBearing, 20 - size.Height / 2 - size.YBearing);
            ctx.ShowText(letter);
        }

        /// <summary>An exclamation point, 16 by 28.</summary>
        public static void DrawMark(Context ctx)
        {
            void Body()
            {
                ctx.NewPath();
                ctx.MoveTo(4, 5);
                ctx.CurveTo(4, 1.5, 12, 1.5, 12, 5);
                ctx.LineTo(10, 17);
                ctx.CurveTo(9.6, 18.6, 6.4, 18.6, 6, 17);
                ctx.ClosePath();
                ctx.NewSubPath();
                ctx.Arc(8, 23, 3, 0, Math.PI * 2);
                ctx.ClosePath();
            }
            Body();
            ctx.LineJoin = LineJoin.Round;
            ctx.LineWidth = 3;
            ctx.SetSourceRGBA(0.15, 0.02, 0.02, 1);
            ctx.Stroke();
            Body();
            ctx.SetSourceRGBA(0.93, 0.13, 0.1, 1);
            ctx.Fill();
        }

        public override void Dispose()
        {
            book?.Dispose();
            mark?.Dispose();
            base.Dispose();
        }
    }
}

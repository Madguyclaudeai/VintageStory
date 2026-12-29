using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Research
{
    public class CraftRow
    {
        public CraftOption Option;
        public string Heading, Title, Note, Place;
        /// <summary>Large and gold, or small above the things of one category. Else plain words.</summary>
        public bool Main, Small, Bookmarked;
        internal double Top, Height;
        internal string Key => string.Join('\n', Heading, Title, Note, Place, Main, Small, Bookmarked, Option?.Times > 0);
    }

    /// <summary>The list of what can be made. The words of a row are drawn once and kept for as long as it is listed.</summary>
    public class CraftList : GuiElement
    {
        const double Icon = 34, Pad = 4;
        static readonly double[] Gold = { 0.95, 0.76, 0.31, 1 }, Grey = { 0.72, 0.72, 0.72, 1 }, Amber = { 0.98, 0.7, 0.4, 1 }, Green = { 0.62, 0.86, 0.56, 1 };
        static readonly int Frame = ColorUtil.ToRgba(220, 190, 120, 20);

        readonly Action<CraftOption> onClick;
        readonly Dictionary<string, LoadedTexture> words = new();
        /// <summary>Measuring words takes longer than anything else here, so it is done once for each row.</summary>
        readonly Dictionary<string, double> heights = new();
        float measuredAt;
        readonly TextDrawUtil text = new();
        readonly DummyInventory inventory;
        readonly DummySlot slot;

        public List<CraftRow> Rows { get; private set; } = new();
        public override double DrawOrder => 0;

        public CraftList(ICoreClientAPI capi, ElementBounds bounds, Action<CraftOption> onClick) : base(capi, bounds)
        {
            this.onClick = onClick;
            inventory = new DummyInventory(capi);
            slot = new DummySlot(null, inventory);
        }

        /// <summary>Short words are on one line for certain, so they needn't be measured.</summary>
        double HeightOf(CairoFont font, string words, double room, Dictionary<double, double> lines)
        {
            if (words.Length * font.UnscaledFontsize * RuntimeEnv.GUIScale > room) return text.GetMultilineTextHeight(font, words, room);
            if (!lines.TryGetValue(font.UnscaledFontsize, out double line)) lines[font.UnscaledFontsize] = line = text.GetMultilineTextHeight(font, "x", room);
            return line;
        }
        readonly Dictionary<double, double> oneLine = new();
        readonly Dictionary<string, double> places = new();

        static CairoFont HeadingFont(CraftRow row) => row.Main ? CairoFont.WhiteSmallishText().WithColor(Gold) : row.Small ? CairoFont.WhiteDetailText().WithWeight(FontWeight.Bold).WithColor(Grey) : CairoFont.WhiteDetailText().WithColor(Grey);
        static CairoFont TitleFont => CairoFont.WhiteSmallText().WithFontSize(15);
        static CairoFont NoteFont(CraftRow row) => CairoFont.WhiteDetailText().WithColor(row.Option.Times > 0 ? Green : Amber);
        static CairoFont PlaceFont => CairoFont.WhiteDetailText().WithColor(Grey);

        double Room => Bounds.InnerWidth - scaled(Icon + 3 * Pad);
        double PlaceWidth(CraftRow row) => places.TryGetValue(row.Place, out double width) ? width : places[row.Place] = PlaceFont.GetTextExtents(row.Place).Width + scaled(Pad);

        public void Show(List<CraftRow> rows)
        {
            Rows = rows;
            double top = 0;
            if (measuredAt != RuntimeEnv.GUIScale || heights.Count > 5000)
            {
                heights.Clear();
                oneLine.Clear();
                places.Clear();
            }
            measuredAt = RuntimeEnv.GUIScale;
            foreach (CraftRow row in rows)
            {
                row.Top = top;
                if (!heights.TryGetValue(row.Key, out row.Height)) heights[row.Key] = row.Height = Math.Ceiling(row.Option == null
                    ? HeightOf(HeadingFont(row), row.Heading, Bounds.InnerWidth - scaled(4 * Pad), oneLine) + scaled(row.Main ? 10 : row.Small ? 8 : 6)
                    : Math.Max(scaled(Icon + Pad), HeightOf(TitleFont, row.Title, Room, oneLine) + HeightOf(NoteFont(row), row.Note, Room - PlaceWidth(row), oneLine) + scaled(2 * Pad)));
                top += row.Height;
            }
            Bounds.fixedHeight = top / RuntimeEnv.GUIScale;
            Bounds.CalcWorldBounds();
            var kept = rows.Select(row => row.Key).ToHashSet();
            foreach (string gone in words.Keys.Where(key => !kept.Contains(key)).ToList())
            {
                words[gone].Dispose();
                words.Remove(gone);
            }
        }

        LoadedTexture WordsOf(CraftRow row)
        {
            if (words.TryGetValue(row.Key, out LoadedTexture texture)) return texture;
            using var ink = Ink.Use();
            texture = new LoadedTexture(api);
            using var surface = new ImageSurface(Format.Argb32, Math.Max(1, (int)Bounds.InnerWidth), Math.Max(1, (int)row.Height));
            using var ctx = new Context(surface);
            if (row.Option == null)
            {
                double left = scaled(2 * Pad), top = scaled(row.Main ? 5 : row.Small ? 5 : 2);
                if (row.Main)
                {
                    Ink.Set(ctx, Gold[0], Gold[1], Gold[2], 0.17);
                    ctx.Rectangle(0, scaled(2), Bounds.InnerWidth, row.Height - scaled(4));
                    ctx.Fill();
                }
                if (row.Bookmarked)
                {
                    ctx.Save();
                    ctx.Translate(left, top + scaled(1));
                    ctx.Scale(RuntimeEnv.GUIScale, RuntimeEnv.GUIScale);
                    BookmarkMark.Draw(ctx, 9, 14, true);
                    ctx.Restore();
                    left += scaled(14);
                }
                text.AutobreakAndDrawMultilineTextAt(ctx, HeadingFont(row), row.Heading, left, top, Bounds.InnerWidth - left);
            }
            else
            {
                double left = scaled(Icon + 2 * Pad), title = text.GetMultilineTextHeight(TitleFont, row.Title, Room), note = text.GetMultilineTextHeight(NoteFont(row), row.Note, Room - PlaceWidth(row));
                double top = Math.Max(0, (row.Height - title - note) / 2);
                text.AutobreakAndDrawMultilineTextAt(ctx, TitleFont, row.Title, left, top, Room);
                text.AutobreakAndDrawMultilineTextAt(ctx, NoteFont(row), row.Note, left, top + title, Room - PlaceWidth(row));
                text.AutobreakAndDrawMultilineTextAt(ctx, PlaceFont, row.Place, left + Room - PlaceWidth(row) + scaled(Pad), top + title, PlaceWidth(row) + scaled(Pad));
            }
            api.Gui.LoadOrUpdateCairoTexture(surface, true, ref texture);
            return words[row.Key] = texture;
        }

        public override void ComposeElements(Context ctxStatic, ImageSurface surface) => Bounds.CalcWorldBounds();

        public override void RenderInteractiveElements(float deltaTime)
        {
            ElementBounds window = InsideClipBounds;
            double from = window?.renderY ?? 0, to = window == null ? api.Render.FrameHeight : from + window.InnerHeight;
            CraftRow hovered = RowAt(api.Input.MouseX, api.Input.MouseY);
            foreach (CraftRow row in Rows)
            {
                double top = Bounds.renderY + row.Top;
                if (top + row.Height < from || top > to) continue;
                if (row == hovered && row.Option != null) Mark(Bounds.renderX, top, Bounds.InnerWidth, row.Height);
                LoadedTexture texture = WordsOf(row);
                api.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, Bounds.renderX, top, texture.Width, texture.Height, 50);
                if (row.Option == null) continue;
                slot.Itemstack = row.Option.Output;
                api.Render.RenderItemstackToGui(slot, Bounds.renderX + scaled(Pad + Icon / 2), top + row.Height / 2, 100, (float)scaled(Icon * 0.58), ColorUtil.WhiteArgb, true, false, false);
            }
        }

        /// <summary>A thin frame around what a click would open.</summary>
        void Mark(double x, double y, double width, double height)
        {
            api.Render.RenderRectangle((float)x, (float)y, 45, (float)width - 1, (float)height - 1, Frame);
        }

        CraftRow RowAt(double x, double y)
        {
            if (x < Bounds.absX || x > Bounds.absX + Bounds.InnerWidth || InsideClipBounds != null && !InsideClipBounds.PointInside(x, y)) return null;
            double at = y - Bounds.absY;
            return Rows.Find(row => at >= row.Top && at < row.Top + row.Height);
        }

        public override void OnMouseDownOnElement(ICoreClientAPI api, MouseEvent args)
        {
            base.OnMouseDownOnElement(api, args);
            if (RowAt(args.X, args.Y)?.Option is not CraftOption option) return;
            args.Handled = true;
            api.Gui.PlaySound("menubutton_press");
            onClick(option);
        }

        public override void Dispose()
        {
            base.Dispose();
            foreach (LoadedTexture texture in words.Values) texture.Dispose();
            words.Clear();
        }
    }
}

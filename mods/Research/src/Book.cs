using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace Research
{
    /// <summary>
    /// The measures of the open book that the journal is drawn as, the same for all its tabs. A narrow screen gets a narrower left page.
    /// Everything counts from the upper left corner of the cover, and the game's title bar is the upper edge of it.
    /// </summary>
    /// <param name="Left">How wide what stands on the left page is. The right page is as wide as the game's handbook, except for the map.</param>
    /// <param name="Height">How tall what stands on a page is.</param>
    /// <param name="Right">How wide what stands on the right page is, without the scrollbar.</param>
    public record JournalFrame(double Left, double Height, double Right = JournalFrame.PageWidth)
    {
        public const double PageWidth = 500, TabsWidth = 200, SearchHeight = 30, Gap = 8, Bar = 20;
        /// <summary>The cover around the pages, the edge of a page, and what is left free on both sides of the spine.</summary>
        public const double Cover = 16, Margin = 20, Spine = 48, WindowTop = 40;
        const double TitleBar = 31, Buttons = 42, WidestLeft = 528;

        public const double Top = TitleBar + 12 + 14, PagesTop = TitleBar + 12, LeftX = Cover + Margin;
        public double RightX => LeftX + Left + Spine;
        /// <summary>The right end of what stands on the right page.</summary>
        public double End => RightX + Right + Gap + Bar;
        public double Width => End + Margin + Cover;
        /// <summary>Where the left page ends when it is shown alone.</summary>
        public double SingleWidth => LeftX + Left + Margin + Cover;
        public double PagesBottom => Top + Height + 14;
        public double Total => PagesBottom + Buttons;
        /// <summary>Where the buttons are, on the lower edge of the cover.</summary>
        public double Under => PagesBottom + 9;

        /// <summary>How far the window is moved to the right of the middle, because the tabs stand out on the left. Less on a narrow screen, where the names of the tabs still fit.</summary>
        public double ShiftFor(ICoreClientAPI capi) => GameMath.Clamp((capi.Render.FrameWidth / RuntimeEnv.GUIScale - Width) / 2 - 4, 0, TabsWidth / 2);

        /// <summary>As much as the screen has room for.</summary>
        public static JournalFrame For(ICoreClientAPI capi)
        {
            double screenWidth = capi.Render.FrameWidth / RuntimeEnv.GUIScale, screenHeight = capi.Render.FrameHeight / RuntimeEnv.GUIScale;
            double others = TabsWidth + 20 + new JournalFrame(0, 0).Width;
            return new(GameMath.Clamp(screenWidth - others, 200, WidestLeft), GameMath.Clamp(screenHeight - WindowTop - 8 - new JournalFrame(0, 0).Total, 400, 640));
        }
    }

    /// <summary>Paper is light, so what the game writes in light colors is written in ink there. Hues stay, only darker.</summary>
    public static class Ink
    {
        static readonly double[] Dark = { 0.2, 0.125, 0.07 }, Faded = { 0.43, 0.34, 0.25 };
        static readonly ConditionalWeakTable<GuiElementRichtext, object> written = new();
        [ThreadStatic] static bool on;

        public static bool On => on;

        /// <summary>Everything drawn until the end of the block is for paper.</summary>
        public static Scope Use(bool ink = true) => new(ink);

        public readonly struct Scope : IDisposable
        {
            readonly bool before;
            internal Scope(bool ink) { before = on; on = ink; }
            public void Dispose() => on = before;
        }

        /// <summary>This text is always written in ink.</summary>
        public static void Write(GuiElementRichtext text) => written.AddOrUpdate(text, null);
        internal static bool IsWritten(GuiElementRichtext text) => written.TryGetValue(text, out _);

        /// <summary>The color to use now for one that was made for the game's dark windows.</summary>
        public static double[] For(params double[] color) => on ? Of(color) : color;

        /// <summary>The same color as ink. What is dark already stays as it is.</summary>
        public static double[] Of(double[] color)
        {
            double r = color[0], g = color[1], b = color[2], alpha = color.Length > 3 ? color[3] : 1;
            double most = Math.Max(r, Math.Max(g, b)), least = Math.Min(r, Math.Min(g, b)), light = (most + least) / 2, strength = most - least;
            if (light < 0.36) return new[] { r, g, b, alpha };
            if (strength < 0.2)
            {
                double[] ink = light > 0.78 ? Dark : Faded;
                return new[] { ink[0], ink[1], ink[2], alpha };
            }
            // Down to a lightness that reads well on paper, with the same hue
            const double Lightness = 0.25, Saturation = 0.8;
            double low = Lightness * (1 - Saturation), high = Lightness * (1 + Saturation);
            double At(double part) => low + (part - least) / strength * (high - low);
            // Yellow turns olive when it gets darker, so it goes to brown instead
            return new[] { At(r), At(g) * (r > g && g > b ? 0.72 : 1), At(b), alpha };
        }

        /// <summary>For lines and areas.</summary>
        public static void Set(Context ctx, double r, double g, double b, double alpha)
        {
            double[] color = For(r, g, b, alpha);
            ctx.SetSourceRGBA(color[0], color[1], color[2], color[3]);
        }

        [HarmonyPatch(typeof(CairoFont), nameof(CairoFont.SetupContext))]
        static class FontPatch
        {
            static void Postfix(CairoFont __instance, Context ctx)
            {
                if (!on || __instance.Color == null) return;
                double[] ink = Of(__instance.Color);
                ctx.SetSourceRGBA(ink[0], ink[1], ink[2], ink[3]);
            }
        }

        /// <summary>The pictures of keys are made while a text is laid out, all else when it is drawn.</summary>
        [HarmonyPatch(typeof(GuiElementRichtext), nameof(GuiElementRichtext.CalcHeightAndPositions))]
        static class LayoutPatch
        {
            static void Prefix(GuiElementRichtext __instance, out bool __state)
            {
                __state = on;
                if (!IsWritten(__instance)) return;
                on = true;
                // The game writes the name of a key in white, on a plate in the color of the font
                foreach (HotkeyComponent key in __instance.Components.OfType<HotkeyComponent>()) if (key.Font?.Color != null) key.Font = key.Font.Clone().WithColor(new[] { Dark[0], Dark[1], Dark[2], 1 });
            }
            static void Finalizer(bool __state) => on = __state;
        }

        [HarmonyPatch(typeof(GuiElementRichtext), nameof(GuiElementRichtext.Compose))]
        static class DrawPatch
        {
            static void Prefix(GuiElementRichtext __instance, out bool __state)
            {
                __state = on;
                if (!IsWritten(__instance)) return;
                on = true;
                // Links underline themselves in the color of their font
                foreach (LinkTextComponent link in __instance.Components.OfType<LinkTextComponent>()) if (link.Font?.Color != null) link.Font = link.Font.Clone().WithColor(Of(link.Font.Color));
            }
            static void Finalizer(bool __state) => on = __state;
        }
    }

    /// <summary>Draws the open book. Only uses Cairo.</summary>
    public static class BookPainter
    {
        static readonly Dictionary<(int, int, int, int, float), ImageSurface> drawn = new();

        /// <summary>The background of a window of the journal.</summary>
        /// <param name="single">Only the left page.</param>
        public static GuiComposer AddBook(this GuiComposer gui, JournalFrame frame, bool single = false)
        {
            double width = single ? frame.SingleWidth : frame.Width;
            return gui.AddStaticCustomDraw(ElementBounds.Fixed(0, 0, width, frame.Total), (ctx, _, bounds) =>
            {
                ctx.SetSourceSurface(Get(frame, single), (int)bounds.drawX, (int)bounds.drawY);
                ctx.Paint();
            });
        }

        /// <summary>A dark ground for something of the game that is made for its dark windows.</summary>
        public static GuiComposer AddPlate(this GuiComposer gui, ElementBounds bounds) => gui.AddStaticCustomDraw(bounds, (ctx, _, at) =>
        {
            ctx.Rectangle(at.bgDrawX, at.bgDrawY, at.OuterWidth, at.OuterHeight);
            ctx.SetSourceRGBA(0.22, 0.14, 0.08, 0.72);
            ctx.Fill();
        });

        /// <summary>It is drawn once for each size, because the journal is laid out anew with every page that is opened.</summary>
        static ImageSurface Get(JournalFrame frame, bool single)
        {
            float scale = RuntimeEnv.GUIScale;
            var key = ((int)frame.Left, (int)frame.Right, (int)frame.Height, single ? 1 : 0, scale);
            if (drawn.TryGetValue(key, out ImageSurface book)) return book;
            // Only a few sizes are in use at a time
            if (drawn.Count >= 4)
            {
                foreach (ImageSurface old in drawn.Values) old.Dispose();
                drawn.Clear();
            }
            double width = single ? frame.SingleWidth : frame.Width;
            book = new ImageSurface(Format.Argb32, (int)Math.Ceiling(width * scale), (int)Math.Ceiling(frame.Total * scale));
            using (var ctx = new Context(book))
            {
                ctx.Scale(scale, scale);
                Draw(ctx, frame, width, single);
            }
            return drawn[key] = book;
        }

        public static void Forget()
        {
            foreach (ImageSurface old in drawn.Values) old.Dispose();
            drawn.Clear();
        }

        static void Draw(Context ctx, JournalFrame frame, double width, bool single)
        {
            double top = JournalFrame.PagesTop, bottom = frame.PagesBottom, height = frame.Total;
            double left = JournalFrame.Cover, right = width - JournalFrame.Cover, middle = JournalFrame.LeftX + frame.Left + JournalFrame.Spine / 2;
            var random = new Random(11);

            // Leather, darker towards the edges
            Rounded(ctx, 0, 0, width, height, 9);
            using (var leather = new LinearGradient(0, 0, 0, height))
            {
                leather.AddColorStop(0, new Color(0.25, 0.15, 0.09));
                leather.AddColorStop(0.5, new Color(0.32, 0.195, 0.115));
                leather.AddColorStop(1, new Color(0.22, 0.13, 0.075));
                ctx.SetSource(leather);
                ctx.FillPreserve();
            }
            ctx.Save();
            ctx.Clip();
            for (int i = 0; i < width * height / 260; i++)
            {
                double x = random.NextDouble() * width, y = random.NextDouble() * height, size = 1 + random.NextDouble() * 3.5;
                bool light = random.Next(2) == 0;
                ctx.SetSourceRGBA(light ? 0.6 : 0, light ? 0.4 : 0, light ? 0.25 : 0, 0.07);
                ctx.Rectangle(x, y, size, size * 0.6);
                ctx.Fill();
            }
            ctx.Restore();
            Rounded(ctx, 1, 1, width - 2, height - 2, 8);
            ctx.SetSourceRGBA(0.1, 0.055, 0.03, 0.9);
            ctx.LineWidth = 2;
            ctx.Stroke();
            // A seam along the cover
            Rounded(ctx, 6, 36, width - 12, height - 42, 5);
            ctx.SetSourceRGBA(0.72, 0.52, 0.31, 0.55);
            ctx.LineWidth = 1.2;
            ctx.SetDash(new double[] { 6, 4 }, 0);
            ctx.Stroke();
            ctx.SetDash(Array.Empty<double>(), 0);

            // The pages beneath, which show at the outer edges
            for (int i = 4; i > 0; i--)
            {
                double shade = 0.62 + (i % 2) * 0.1;
                Rounded(ctx, left - i * 1.2, top + i * 0.7, right - left + (single ? i * 1.2 : i * 2.4), bottom - top + i * 0.9, 4);
                ctx.SetSourceRGB(shade, shade * 0.87, shade * 0.66);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(0.2, 0.12, 0.06, 0.5);
                ctx.LineWidth = 0.6;
                ctx.Stroke();
            }
            if (single) Page(ctx, random, left, top, right, bottom, true);
            else
            {
                Page(ctx, random, left, top, middle, bottom, true);
                Page(ctx, random, middle, top, right, bottom, false);
                ctx.SetSourceRGBA(0.16, 0.09, 0.04, 0.55);
                ctx.Rectangle(middle - 0.7, top, 1.4, bottom - top);
                ctx.Fill();
            }
        }

        static void Page(Context ctx, Random random, double left, double top, double right, double bottom, bool isLeft)
        {
            double width = right - left, height = bottom - top;
            ctx.Save();
            Rounded(ctx, left, top, width, height, 3);
            ctx.Clip();
            ctx.SetSourceRGB(0.875, 0.79, 0.625);
            ctx.Paint();
            // Uneven, as old paper is
            for (int i = 0; i < 26; i++)
            {
                double x = left + random.NextDouble() * width, y = top + random.NextDouble() * height, size = 50 + random.NextDouble() * 130;
                bool light = random.Next(3) > 0;
                using var stain = new RadialGradient(x, y, 0, x, y, size);
                stain.AddColorStop(0, light ? new Color(0.96, 0.9, 0.75, 0.22) : new Color(0.62, 0.45, 0.25, 0.1));
                stain.AddColorStop(1, light ? new Color(0.96, 0.9, 0.75, 0) : new Color(0.62, 0.45, 0.25, 0));
                ctx.SetSource(stain);
                ctx.Paint();
            }
            for (int i = 0; i < width * height / 900; i++)
            {
                ctx.SetSourceRGBA(0.42, 0.28, 0.14, 0.05 + random.NextDouble() * 0.1);
                ctx.Rectangle(left + random.NextDouble() * width, top + random.NextDouble() * height, 1 + random.NextDouble() * 1.5, 1);
                ctx.Fill();
            }
            // Bends down into the spine
            double spine = isLeft ? right : left, away = isLeft ? -1 : 1;
            Shade(ctx, spine, spine + away * 42, 0.42);
            Shade(ctx, spine, spine + away * 12, 0.3);
            // Browned at the outer edges
            Shade(ctx, isLeft ? left : right, (isLeft ? left : right) - away * 26, 0.2);
            ShadeDown(ctx, top, top + 18, 0.17);
            ShadeDown(ctx, bottom, bottom - 22, 0.2);
            ctx.Restore();
        }

        static void Shade(Context ctx, double from, double to, double strength) => Shade(ctx, new LinearGradient(from, 0, to, 0), strength);
        static void ShadeDown(Context ctx, double from, double to, double strength) => Shade(ctx, new LinearGradient(0, from, 0, to), strength);
        static void Shade(Context ctx, LinearGradient shade, double strength)
        {
            using (shade)
            {
                shade.AddColorStop(0, new Color(0.3, 0.18, 0.08, strength));
                shade.AddColorStop(0.45, new Color(0.3, 0.18, 0.08, strength * 0.3));
                shade.AddColorStop(1, new Color(0.3, 0.18, 0.08, 0));
                ctx.SetSource(shade);
                ctx.Paint();
            }
        }

        static void Rounded(Context ctx, double x, double y, double width, double height, double radius)
        {
            ctx.NewPath();
            ctx.Arc(x + width - radius, y + radius, radius, -Math.PI / 2, 0);
            ctx.Arc(x + width - radius, y + height - radius, radius, 0, Math.PI / 2);
            ctx.Arc(x + radius, y + height - radius, radius, Math.PI / 2, Math.PI);
            ctx.Arc(x + radius, y + radius, radius, Math.PI, Math.PI * 1.5);
            ctx.ClosePath();
        }
    }
}

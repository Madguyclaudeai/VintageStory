using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;

namespace ResearchTests
{
    /// <summary>The game's window. The real class asks the window library for its size.</summary>
    public class WindowArea : ElementBounds
    {
        readonly int width, height;
        public WindowArea(int width, int height) { this.width = width; this.height = height; IsWindowBounds = true; Initialized = true; }
        public override double relX => 0;
        public override double relY => 0;
        public override double absX => 0;
        public override double absY => 0;
        public override double renderX => 0;
        public override double renderY => 0;
        public override double drawX => 0;
        public override double drawY => 0;
        public override double OuterWidth => width;
        public override double OuterHeight => height;
        public override double InnerWidth => width;
        public override double InnerHeight => height;
        public override int OuterWidthInt => width;
        public override int OuterHeightInt => height;
        public override bool RequiresRecalculation => false;
        public override void CalcWorldBounds() { }
    }

    /// <summary>Stands in for the graphics card: keeps the textures a window makes, and paints a frame with them. Items are boxes with their name.</summary>
    public class Screen
    {
        readonly Dictionary<int, ImageSurface> textures = new();
        readonly Stack<Rectangle?> clips = new();
        Context ctx;
        int last;
        public bool On;
        public int Width = 1920, Height = 1080;
        /// <summary>Frames drawn in the last picture: x, y, width, height.</summary>
        public readonly List<(double X, double Y, double W, double H)> Frames = new();

        public int Keep(ImageSurface surface)
        {
            if (!On) return 0;
            var copy = new ImageSurface(Format.Argb32, surface.Width, surface.Height);
            using (var onto = new Context(copy)) { onto.SetSourceSurface(surface, 0, 0); onto.Paint(); }
            textures[++last] = copy;
            return last;
        }

        public void Texture(int id, double x, double y, double width, double height)
        {
            if (ctx == null || !textures.TryGetValue(id, out ImageSurface texture) || width <= 0 || height <= 0) return;
            ctx.Save();
            ctx.Translate(x, y);
            ctx.Scale(width / texture.Width, height / texture.Height);
            ctx.SetSourceSurface(texture, 0, 0);
            ctx.Paint();
            ctx.Restore();
        }

        public void Frame(double x, double y, double width, double height, int color)
        {
            if (ctx == null) return;
            Frames.Add((x, y, width, height));
            ctx.SetSourceRGBA(((color >> 16) & 255) / 255.0, ((color >> 8) & 255) / 255.0, (color & 255) / 255.0, ((color >> 24) & 255) / 255.0);
            ctx.LineWidth = 1;
            ctx.Rectangle(x + 0.5, y + 0.5, width - 1, height - 1);
            ctx.Stroke();
        }

        public void Item(double x, double y, double size, string name, bool grey)
        {
            if (ctx == null) return;
            double s = size * 0.8;
            if (grey) ctx.SetSourceRGB(0.45, 0.45, 0.45); else ctx.SetSourceRGB(0.5, 0.42, 0.33);
            ctx.Rectangle(x - s / 2, y - s / 2, s, s);
            ctx.Fill();
            ctx.SetSourceRGB(1, 1, 1);
            ctx.SetFontSize(7);
            double line = y - s / 2 + 7;
            foreach (string word in name.Split(' ').TakeWhile(_ => line <= y + s / 2))
            {
                ctx.MoveTo(x - s / 2 + 1, line);
                ctx.ShowText(word.Length > s / 4 ? word.Substring(0, Math.Max(1, (int)(s / 4))) : word);
                line += 7;
            }
        }

        public void PushClip(ElementBounds bounds)
        {
            if (ctx == null) return;
            ctx.Save();
            ctx.Rectangle(bounds.renderX, bounds.renderY, bounds.OuterWidth, bounds.OuterHeight);
            ctx.Clip();
        }

        public void PopClip() => ctx?.Restore();

        public void Paint(string file, Action render)
        {
            using var surface = new ImageSurface(Format.Argb32, Width, Height);
            using (ctx = new Context(surface))
            {
                ctx.SetSourceRGB(0.45, 0.55, 0.42);
                ctx.Paint();
                Frames.Clear();
                render();
            }
            ctx = null;
            surface.WriteToPng(file);
        }
    }
}

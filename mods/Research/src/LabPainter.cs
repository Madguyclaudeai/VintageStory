using System;
using Cairo;

namespace Research
{
    /// <summary>Draws the tests. Uses nothing but Cairo, so it can be tried outside the game.</summary>
    public static class LabPainter
    {
        static void Color(Context ctx, double[] color, double alpha = 1) => ctx.SetSourceRGBA(color[0], color[1], color[2], alpha);
        static double Mix(double a, double b, double t) => a + (b - a) * Math.Clamp(t, 0, 1);

        static void Background(Context ctx, double width, double height)
        {
            ctx.SetSourceRGBA(0.10, 0.08, 0.065, 1);
            ctx.Rectangle(0, 0, width, height);
            ctx.Fill();
        }

        // ---- Heat ----

        static readonly (double at, double[] color)[] Glow =
        {
            (500, new[] { 0.42, 0.37, 0.33 }), (560, new[] { 0.45, 0.13, 0.08 }), (700, new[] { 0.68, 0.13, 0.05 }), (900, new[] { 0.92, 0.30, 0.08 }),
            (1100, new[] { 1.0, 0.58, 0.14 }), (1300, new[] { 1.0, 0.85, 0.40 }), (1500, new[] { 1.0, 0.97, 0.85 })
        };

        static double[] GlowAt(double temperature)
        {
            if (temperature <= Glow[0].at) return Glow[0].color;
            for (int i = 1; i < Glow.Length; i++)
            {
                if (temperature > Glow[i].at) continue;
                double t = (temperature - Glow[i - 1].at) / (Glow[i].at - Glow[i - 1].at);
                double[] a = Glow[i - 1].color, b = Glow[i].color;
                return new[] { Mix(a[0], b[0], t), Mix(a[1], b[1], t), Mix(a[2], b[2], t) };
            }
            return Glow[^1].color;
        }

        /// <param name="slump">0 a solid lump, 1 a puddle (see HeatRun.Slump).</param>
        /// <param name="fire">0 no fire, 1 to 3 from gentle to fierce.</param>
        /// <param name="time">Seconds, for the flicker.</param>
        public static void DrawHeat(Context ctx, double width, double height, bool sample, double temperature, double slump, int fire, double time)
        {
            Background(ctx, width, height);
            double scale = height / 150, middle = width / 2, floor = height - 30 * scale;
            ctx.Save();
            ctx.Translate(middle, floor);
            ctx.Scale(scale, scale);

            // Embers and flames under and behind the bowl
            for (int i = 0; i < 15; i++)
            {
                double x = -91 + i * 13, flicker = 0.5 + 0.5 * Math.Sin(time * (5 + i % 4) + i * 2.1);
                if (fire > 0)
                {
                    double tall = (12 + 15 * fire) * (0.6 + 0.4 * flicker) * (1 - Math.Abs(x) / 180);
                    ctx.SetSourceRGBA(1, 0.36 + 0.06 * fire + 0.12 * flicker, 0.10, 0.5 + 0.12 * fire);
                    ctx.MoveTo(x - 9, 14);
                    ctx.CurveTo(x - 9, 14 - tall * 0.5, x - 2, 14 - tall * 0.6, x + 3 * (flicker - 0.5), 14 - tall);
                    ctx.CurveTo(x + 3, 14 - tall * 0.6, x + 9, 14 - tall * 0.5, x + 9, 14);
                    ctx.Fill();
                }
                double ember = fire == 0 ? 0 : 0.35 + 0.15 * fire + 0.15 * flicker;
                ctx.SetSourceRGB(0.16 + 0.8 * ember, 0.13 + 0.25 * ember, 0.12);
                ctx.Arc(x, 18 + i % 3 * 2, 8, 0, 2 * Math.PI);
                ctx.Fill();
            }

            // The back rim, then what is in the bowl, then the front wall
            ctx.SetSourceRGB(0.36, 0.22, 0.16);
            Ellipse(ctx, 0, -34, 64, 11);
            ctx.Fill();

            if (sample) DrawSample(ctx, temperature, slump);

            ctx.SetSourceRGB(0.58, 0.36, 0.25);
            ctx.MoveTo(-64, -34);
            ctx.CurveTo(-60, 4, -34, 10, 0, 10);
            ctx.CurveTo(34, 10, 60, 4, 64, -34);
            ctx.CurveTo(56, -20, -56, -20, -64, -34);
            ctx.Fill();
            ctx.Restore();
        }

        static void DrawSample(Context ctx, double temperature, double slump)
        {
            double[] color = GlowAt(temperature);
            double halfWidth = Mix(33, 53, slump), top = Mix(-68, -34, slump), rough = 1 - slump, baseline = Mix(-24, -26, slump);

            if (temperature > 550)
            {
                double strength = Math.Min(0.4, (temperature - 550) / 1500);
                for (int ring = 3; ring >= 1; ring--)
                {
                    Color(ctx, color, strength / 3);
                    Ellipse(ctx, 0, (top + baseline) / 2, halfWidth + ring * 7, (baseline - top) / 2 + ring * 7);
                    ctx.Fill();
                }
            }

            // A knobbly lump that evens out as it melts
            double[] knobs = { 0, 0.62, 0.86, 1, 0.93, 0.97, 0.68, 0 };
            Color(ctx, color);
            ctx.MoveTo(-halfWidth, baseline);
            for (int i = 1; i < knobs.Length; i++)
            {
                double t = i / (knobs.Length - 1.0), smooth = Math.Sqrt(Math.Max(0, 1 - Math.Pow(2 * t - 1, 2)));
                ctx.LineTo(Mix(-halfWidth, halfWidth, t), Mix(baseline, top, Mix(smooth, knobs[i], rough)));
            }
            ctx.LineTo(halfWidth, baseline);
            if (slump > 0.15)
            {
                ctx.CurveTo(halfWidth * 0.5, baseline + 5, -halfWidth * 0.5, baseline + 5, -halfWidth, baseline);
            }
            ctx.ClosePath();
            ctx.FillPreserve();
            ctx.SetSourceRGBA(0, 0, 0, 0.25 * rough);
            ctx.LineWidth = 1.5;
            ctx.Stroke();

            // Only liquid shines
            if (slump >= 0.2)
            {
                ctx.SetSourceRGBA(1, 1, 0.92, 0.75);
                Ellipse(ctx, -halfWidth * 0.3, Mix(baseline, top, 0.65), halfWidth * 0.28, 2.5);
                ctx.Fill();
            }
        }

        static void Ellipse(Context ctx, double x, double y, double radiusX, double radiusY)
        {
            ctx.Save();
            ctx.Translate(x, y);
            ctx.Scale(radiusX, radiusY);
            ctx.NewPath();
            ctx.Arc(0, 0, 1, 0, 2 * Math.PI);
            ctx.Restore();
        }

        // ---- Bars ----

        static readonly double[] Soft = { 0.80, 0.47, 0.30 }, Hard = { 0.84, 0.78, 0.62 };

        /// <summary>A struck bar on the left and a bent one on the right. Clues count from 1; 0 means no bar yet.</summary>
        public static void DrawBars(Context ctx, double width, double height, int strike, int bend, double share)
        {
            Background(ctx, width, height);
            double scale = height / 150, t = Math.Min(1, share / 25);
            double[] metal = { Mix(Soft[0], Hard[0], t), Mix(Soft[1], Hard[1], t), Mix(Soft[2], Hard[2], t) };
            ctx.Save();
            ctx.Translate(width / 2, height / 2);
            ctx.Scale(scale, scale);

            // The striking stone
            ctx.SetSourceRGB(0.33, 0.32, 0.31);
            ctx.Rectangle(-180, 28, 150, 32);
            ctx.Fill();
            if (strike > 0)
            {
                double dent = new[] { 19.0, 10, 3, 0 }[strike - 1];
                ctx.LineWidth = 1;
                Color(ctx, metal);
                ctx.MoveTo(-165, 0);
                ctx.LineTo(-128, 0);
                ctx.CurveTo(-122, dent * 1.3, -88, dent * 1.3, -82, 0);
                ctx.LineTo(-45, 0);
                ctx.LineTo(-45, 27);
                ctx.LineTo(-165, 27);
                ctx.ClosePath();
                ctx.Fill();
            }

            // The hammer: resting in its dent, or bouncing off a bar too hard for it
            double hammer = strike == 0 ? -26 : new[] { 17.0, 9, 2, -14 }[strike - 1];
            ctx.SetSourceRGB(0.48, 0.34, 0.21);
            ctx.Rectangle(-109, hammer - 64, 8, 46);
            ctx.Fill();
            ctx.SetSourceRGB(0.55, 0.54, 0.52);
            ctx.Rectangle(-123, hammer - 26, 36, 26);
            ctx.Fill();
            if (strike == 4)
            {
                ctx.SetSourceRGBA(1, 0.9, 0.6, 0.9);
                ctx.LineWidth = 2;
                foreach (double x in new[] { -16.0, 0, 16 })
                {
                    ctx.MoveTo(-105 + x, -4);
                    ctx.LineTo(-105 + x * 1.7, -11);
                    ctx.Stroke();
                }
            }

            if (bend > 0) DrawBend(ctx, metal, bend);
            ctx.Restore();
        }

        static void DrawBend(Context ctx, double[] metal, int bend)
        {
            Color(ctx, metal);
            ctx.LineWidth = 15;
            ctx.LineCap = LineCap.Butt;
            if (bend == 1)
            {
                // Folded over and stays that way
                ctx.MoveTo(68, 48);
                ctx.LineTo(78, -18);
                ctx.CurveTo(82, -48, 124, -48, 128, -18);
                ctx.LineTo(138, 48);
                ctx.Stroke();
            }
            else if (bend < 4)
            {
                ctx.MoveTo(42, 28);
                ctx.CurveTo(76, -30, 132, -30, 166, 28);
                ctx.Stroke();
                if (bend == 2) return;
                ctx.SetSourceRGB(0.10, 0.08, 0.065);
                ctx.LineWidth = 2.5;
                foreach (double x in new[] { 88.0, 104, 120 })
                {
                    ctx.MoveTo(x, -26);
                    ctx.LineTo(x + 3, -15);
                    ctx.LineTo(x - 1, -8);
                    ctx.Stroke();
                }
            }
            else
            {
                // Two pieces with ragged ends
                foreach (int side in new[] { -1, 1 })
                {
                    ctx.MoveTo(104 + side * 66, 34);
                    ctx.LineTo(104 + side * 60, 48);
                    ctx.LineTo(104 + side * 6, 22);
                    ctx.LineTo(104 + side * 14, 17);
                    ctx.LineTo(104 + side * 8, 12);
                    ctx.LineTo(104 + side * 15, 8);
                    ctx.ClosePath();
                    ctx.Fill();
                }
            }
        }
    }
}

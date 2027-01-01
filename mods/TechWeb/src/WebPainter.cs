using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;

namespace TechWeb
{
    /// <summary>Draws the tabs of the topics and a page in ink on paper. Uses nothing but Cairo, so it can be tried outside the game.</summary>
    public static class WebPainter
    {
        static readonly double[] Ink = { 0.2, 0.125, 0.06 }, Faded = { 0.43, 0.34, 0.25 }, Pale = { 0.64, 0.545, 0.41 }, Done = { 0.25, 0.48, 0.2 };
        static readonly Dictionary<string, double[]> Colors = new()
        {
            ["metal"] = new[] { 0.60, 0.29, 0.12 },
            ["stone"] = new[] { 0.42, 0.38, 0.32 },
            ["fire"] = new[] { 0.71, 0.31, 0.11 },
            ["food"] = new[] { 0.36, 0.45, 0.14 },
            ["tools"] = new[] { 0.54, 0.35, 0.23 },
            ["machines"] = new[] { 0.48, 0.34, 0.08 },
            ["water"] = new[] { 0.17, 0.42, 0.53 },
            [Branches.Magic] = new[] { 0.16, 0.44, 0.63 },
            [Branches.Temporal] = new[] { 0.12, 0.48, 0.35 },
            [Topics.Meeting] = new[] { 0.42, 0.29, 0.58 }
        };

        static void Set(Context ctx, double[] color, double alpha = 1) => ctx.SetSourceRGBA(color[0], color[1], color[2], alpha);

        // ---- Tabs ----

        public const double TabRow = 42;
        public static int TabRows(int count, double width) => width / Math.Max(1, count) < 104 ? 2 : 1;

        /// <summary>Where a topic's tab is.</summary>
        public static (double X, double Y, double Width) TabAt(int index, int count, double width)
        {
            int perRow = (int)Math.Ceiling(count / (double)TabRows(count, width));
            return (index % perRow * width / perRow, index / perRow * TabRow, width / perRow);
        }

        public static void DrawTabs(Context ctx, double width, List<(string Topic, string Name, string Count)> tabs, string chosen)
        {
            for (int i = 0; i < tabs.Count; i++)
            {
                var (topic, name, count) = tabs[i];
                var (x, y, wide) = TabAt(i, tabs.Count, width);
                bool on = topic == chosen;
                Rounded(ctx, x + 1.5, y + 1, wide - 3, TabRow - 4, 5);
                Set(ctx, Colors[topic], on ? 1 : 0.16);
                ctx.Fill();
                double[] words = on ? new[] { 1.0, 0.97, 0.9 } : null;
                Write(ctx, name, x + wide / 2, y + 17, 12, words ?? Colors[topic], FontWeight.Bold, wide - 8);
                Write(ctx, count, x + wide / 2, y + 32, 11, words ?? Faded, FontWeight.Normal, wide - 8);
            }
        }

        // ---- A page ----

        public static void DrawPage(Context ctx, WebContent web, PageView view, Progress progress, string selected, Func<string, string> ageName, Func<NodeDef, string> nodeName)
        {
            TopicPage page = view.Page;
            double[] color = Colors[page.Topic];
            ctx.Save();
            ctx.Rectangle(0, 0, view.Width, view.Height);
            ctx.Clip();

            for (int i = 0; i < page.Ages.Count; i++)
            {
                TopicPage.Age age = page.Ages[i];
                Rounded(ctx, age.From * view.Column - view.ScrollX + 2, 0, age.Width * view.Column - 4, view.Height, 5);
                ctx.SetSourceRGBA(0.48, 0.3, 0.11, i % 2 == 0 ? 0.13 : 0.06);
                ctx.Fill();
                Write(ctx, ageName(age.Code), (age.From + age.Width / 2.0) * view.Column - view.ScrollX, 17, 13, Faded, FontWeight.Bold);
            }
            // The names of the ages stay where they are
            ctx.Rectangle(0, view.Top, view.Width, view.Height - view.Top);
            ctx.Clip();

            // The way to the chosen node stands out, on top of the other lines
            var way = new HashSet<string>();
            for (string node = selected; node != null && page.Places.ContainsKey(node); node = page.LineFrom.GetValueOrDefault(node)) way.Add(node);
            foreach (string node in page.LineFrom.Keys.OrderBy(way.Contains)) DrawLine(ctx, view.LineTo(node), way.Contains(node) || progress.Open.Contains(node) ? color : Pale, way.Contains(node) ? 4 : progress.Open.Contains(node) ? 2.6 : 2);
            foreach (NodeDef node in page.Nodes) DrawNode(ctx, web, view, progress, node, color, node.Code == selected, nodeName);
            ctx.Restore();
            DrawArrows(ctx, view);
        }

        static void DrawLine(Context ctx, (double FromX, double FromY, double TurnX, double ToX, double ToY) line, double[] color, double width)
        {
            const double Bend = 7, Tip = 6;
            double end = line.ToX - Tip;
            ctx.MoveTo(line.FromX + 1, line.FromY);
            if (line.ToY - line.FromY > Bend * 2)
            {
                ctx.LineTo(line.TurnX - Bend, line.FromY);
                ctx.Arc(line.TurnX - Bend, line.FromY + Bend, Bend, -Math.PI / 2, 0);
                ctx.LineTo(line.TurnX, line.ToY - Bend);
                ctx.ArcNegative(line.TurnX + Bend, line.ToY - Bend, Bend, Math.PI, Math.PI / 2);
            }
            ctx.LineTo(end, line.ToY);
            Set(ctx, color);
            ctx.LineWidth = width;
            ctx.Stroke();
            ctx.MoveTo(end - 1, line.ToY - 5);
            ctx.LineTo(line.ToX - 1, line.ToY);
            ctx.LineTo(end - 1, line.ToY + 5);
            ctx.ClosePath();
            ctx.Fill();
        }

        static void DrawNode(Context ctx, WebContent web, PageView view, Progress progress, NodeDef node, double[] color, bool selected, Func<NodeDef, string> nodeName)
        {
            const double Size = PageView.NodeSize;
            var (x, y) = view.PlaceOf(node.Code);
            bool open = progress.Open.Contains(node.Code), next = !open && web.IsReachable(node, progress.Open);

            if (selected)
            {
                Rounded(ctx, x - Size / 2 - 5, y - Size / 2 - 5, Size + 10, Size + 10, 10);
                Set(ctx, color, 0.35);
                ctx.Fill();
            }
            Rounded(ctx, x - Size / 2, y - Size / 2, Size, Size, 7);
            if (open) ctx.SetSourceRGB(0.93, 0.85, 0.68);
            else if (next) ctx.SetSourceRGB(0.95, 0.9, 0.78);
            else ctx.SetSourceRGB(0.82, 0.73, 0.57);
            ctx.FillPreserve();
            Set(ctx, open || next ? color : Pale);
            ctx.LineWidth = open ? 3 : 2;
            if (next) ctx.SetDash(new double[] { 5, 4 }, 0);
            ctx.Stroke();
            ctx.SetDash(Array.Empty<double>(), 0);

            double down = y + Size / 2 + 15;
            foreach (string line in Lines(ctx, nodeName(node), view.Column - 10))
            {
                Write(ctx, line, x, down, 12, open || next || selected ? Ink : Faded, open || selected ? FontWeight.Bold : FontWeight.Normal, view.Column - 6);
                down += 12.5;
            }
            if (open) return;
            foreach (string need in view.Page.AlsoNeeds[node.Code].Where(need => !progress.Open.Contains(need)))
            {
                Write(ctx, "+ " + nodeName(web.Nodes[need]), x, down, 10.5, Colors[web.TopicOf(web.Nodes[need])], FontWeight.Normal, view.Column - 4, FontSlant.Italic);
                down += 11;
            }
        }

        /// <summary>Goes on top of the picture, so it is drawn after it.</summary>
        public static void DrawMark(Context ctx, double size)
        {
            ctx.Arc(size / 2, size / 2, size / 2 - 0.5, 0, Math.PI * 2);
            Set(ctx, Done);
            ctx.Fill();
            ctx.MoveTo(size * 0.27, size * 0.52);
            ctx.LineTo(size * 0.44, size * 0.69);
            ctx.LineTo(size * 0.74, size * 0.32);
            ctx.SetSourceRGB(1, 1, 1);
            ctx.LineWidth = size * 0.13;
            ctx.Stroke();
        }

        /// <summary>At the edges beyond which there is more.</summary>
        static void DrawArrows(Context ctx, PageView view)
        {
            void Arrow(double x, double y, double turn)
            {
                ctx.Save();
                ctx.Translate(x, y);
                ctx.Rotate(turn);
                ctx.Arc(0, 0, 11, 0, Math.PI * 2);
                Set(ctx, Ink, 0.75);
                ctx.Fill();
                ctx.MoveTo(-3, -5);
                ctx.LineTo(3, 0);
                ctx.LineTo(-3, 5);
                ctx.SetSourceRGB(0.95, 0.9, 0.78);
                ctx.LineWidth = 2.2;
                ctx.Stroke();
                ctx.Restore();
            }
            if (view.ScrollX > 1) Arrow(13, view.Height / 2, Math.PI);
            if (view.ScrollX < view.MostX - 1) Arrow(view.Width - 13, view.Height / 2, 0);
            if (view.ScrollY > 1) Arrow(view.Width / 2, view.Top + 13, -Math.PI / 2);
            if (view.ScrollY < view.MostY - 1) Arrow(view.Width / 2, view.Height - 13, Math.PI / 2);
        }

        /// <summary>A name on up to two lines.</summary>
        static IEnumerable<string> Lines(Context ctx, string name, double width)
        {
            ctx.SelectFontFace("sans-serif", FontSlant.Normal, FontWeight.Bold);
            ctx.SetFontSize(12);
            string first = "", second = "";
            foreach (string word in name.Split(' '))
            {
                string longer = first == "" ? word : first + " " + word;
                if (second == "" && (first == "" || ctx.TextExtents(longer).Width <= width)) first = longer;
                else second = second == "" ? word : second + " " + word;
            }
            return new[] { first, second }.Where(line => line != "");
        }

        /// <summary>Around a point, and smaller if it would be too wide.</summary>
        static void Write(Context ctx, string text, double x, double y, double size, double[] color, FontWeight weight, double most = 1000, FontSlant slant = FontSlant.Normal)
        {
            ctx.SelectFontFace("sans-serif", slant, weight);
            ctx.SetFontSize(size);
            double width = ctx.TextExtents(text).Width;
            if (width > most)
            {
                ctx.SetFontSize(size * most / width);
                width = most;
            }
            Set(ctx, color);
            ctx.MoveTo(x - width / 2, y);
            ctx.ShowText(text);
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

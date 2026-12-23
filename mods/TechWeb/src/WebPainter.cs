using System;
using System.Collections.Generic;
using Cairo;

namespace TechWeb
{
    /// <summary>Which part of the web is on screen.</summary>
    public class WebView
    {
        /// <summary>Point of the web in the middle of the view.</summary>
        public double X, Y;
        public double Zoom = 1;

        public (double x, double y) ToScreen((double x, double y) at, double width, double height) => ((at.x - X) * Zoom + width / 2, (at.y - Y) * Zoom + height / 2);
        public (double x, double y) ToWeb(double x, double y, double width, double height) => ((x - width / 2) / Zoom + X, (y - height / 2) / Zoom + Y);
    }

    /// <summary>Draws lines, frames and branch names. Uses nothing but Cairo, so it can be tried outside the game.</summary>
    public static class WebPainter
    {
        static readonly Dictionary<string, double[]> Colors = new()
        {
            [Branches.Mundane] = new[] { 0.85, 0.60, 0.33 },
            [Branches.Magic] = new[] { 0.45, 0.78, 0.92 },
            [Branches.Temporal] = new[] { 0.36, 0.80, 0.62 },
            [Branches.Artifice] = new[] { 0.80, 0.66, 0.88 },
            [Branches.Clockwork] = new[] { 0.88, 0.80, 0.42 },
            [Branches.Chronomancy] = new[] { 0.55, 0.62, 0.95 },
            [Branches.Convergence] = new[] { 0.95, 0.93, 0.86 }
        };

        public static double[] ColorOf(string branch) => Colors[branch];

        public static void Draw(Context ctx, double width, double height, WebContent web, WebLayout layout, Progress progress, WebView view, string selected, Func<string, string> branchName)
        {
            ctx.SetSourceRGBA(0.09, 0.075, 0.06, 1);
            ctx.Rectangle(0, 0, width, height);
            ctx.Fill();

            foreach (NodeDef node in web.Nodes.Values)
            {
                foreach (string parent in node.Parents) DrawLine(ctx, width, height, layout, progress, view, web.Nodes[parent], node);
            }
            foreach (NodeDef node in web.Nodes.Values) DrawNode(ctx, width, height, web, layout, progress, view, node, node.Code == selected);
            foreach (var (branch, at) in layout.Labels) DrawLabel(ctx, view.ToScreen(at, width, height), view.Zoom, branch, branchName(branch));
        }

        static void DrawLine(Context ctx, double width, double height, WebLayout layout, Progress progress, WebView view, NodeDef from, NodeDef to)
        {
            var (x1, y1) = view.ToScreen(layout.Positions[from.Code], width, height);
            var (x2, y2) = view.ToScreen(layout.Positions[to.Code], width, height);
            bool open = progress.Open.Contains(to.Code), next = progress.Open.Contains(from.Code);
            double[] color = Colors[to.Branch];
            ctx.SetSourceRGBA(color[0], color[1], color[2], open ? 0.9 : next ? 0.45 : 0.18);
            ctx.LineWidth = (open ? 3.5 : 2) * view.Zoom;
            if (!open) ctx.SetDash(new[] { 7 * view.Zoom, 5 * view.Zoom }, 0);
            ctx.MoveTo(x1, y1);
            ctx.LineTo(x2, y2);
            ctx.Stroke();
            ctx.SetDash(Array.Empty<double>(), 0);
        }

        static void DrawNode(Context ctx, double width, double height, WebContent web, WebLayout layout, Progress progress, WebView view, NodeDef node, bool selected)
        {
            double size = WebLayout.NodeSize * view.Zoom;
            var (x, y) = view.ToScreen(layout.Positions[node.Code], width, height);
            if (x < -size || y < -size || x > width + size || y > height + size) return;

            bool open = progress.Open.Contains(node.Code), reachable = !open && web.IsReachable(node, progress.Open);
            double[] color = Colors[node.Branch];
            double left = x - size / 2, top = y - size / 2, radius = 8 * view.Zoom;

            if (selected)
            {
                RoundedRectangle(ctx, left - 5 * view.Zoom, top - 5 * view.Zoom, size + 10 * view.Zoom, radius * 1.5);
                ctx.SetSourceRGBA(1, 1, 1, 0.3);
                ctx.Fill();
            }

            double shade = open ? 0.34 : reachable ? 0.2 : 0.12;
            RoundedRectangle(ctx, left, top, size, radius);
            ctx.SetSourceRGBA(color[0] * shade, color[1] * shade, color[2] * shade, 1);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(color[0], color[1], color[2], open ? 1 : reachable ? 0.65 : 0.25);
            ctx.LineWidth = (open ? 3 : 2) * view.Zoom;
            ctx.Stroke();

            if (!open && node.Steps.Length > 0) DrawSteps(ctx, node, progress, color, left, top + size, size, view.Zoom);
        }

        /// <summary>One dot per step along the lower edge, filled when done.</summary>
        static void DrawSteps(Context ctx, NodeDef node, Progress progress, double[] color, double left, double bottom, double size, double zoom)
        {
            for (int i = 0; i < node.Steps.Length; i++)
            {
                double x = left + size / 2 + (i - (node.Steps.Length - 1) / 2.0) * 12 * zoom;
                ctx.Arc(x, bottom, 4 * zoom, 0, Math.PI * 2);
                if (progress.IsDone(node, i)) ctx.SetSourceRGBA(color[0], color[1], color[2], 1);
                else ctx.SetSourceRGBA(0.09, 0.075, 0.06, 1);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(color[0], color[1], color[2], 0.8);
                ctx.LineWidth = 1.5 * zoom;
                ctx.Stroke();
            }
        }

        static void DrawLabel(Context ctx, (double x, double y) at, double zoom, string branch, string name)
        {
            double[] color = Colors[branch];
            ctx.SelectFontFace("sans-serif", FontSlant.Normal, FontWeight.Bold);
            ctx.SetFontSize(24 * zoom);
            TextExtents size = ctx.TextExtents(name);
            ctx.SetSourceRGBA(color[0], color[1], color[2], 0.95);
            ctx.MoveTo(at.x - size.Width / 2, at.y + size.Height / 2);
            ctx.ShowText(name);
        }

        static void RoundedRectangle(Context ctx, double x, double y, double size, double radius)
        {
            ctx.NewPath();
            ctx.Arc(x + size - radius, y + radius, radius, -Math.PI / 2, 0);
            ctx.Arc(x + size - radius, y + size - radius, radius, 0, Math.PI / 2);
            ctx.Arc(x + radius, y + size - radius, radius, Math.PI / 2, Math.PI);
            ctx.Arc(x + radius, y + radius, radius, Math.PI, Math.PI * 1.5);
            ctx.ClosePath();
        }
    }
}

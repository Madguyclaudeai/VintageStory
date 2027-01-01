using System;
using System.Collections.Generic;
using System.Linq;

namespace TechWeb
{
    /// <summary>What the web is split into, a page for each. They show in this order.</summary>
    public static class Topics
    {
        public const string Meeting = "meeting";
        public static readonly string[] All = { "metal", "stone", "fire", "food", "tools", "machines", "water", Branches.Magic, Branches.Temporal, Meeting };
    }

    /// <summary>
    /// Places the nodes of one topic. They go from left to right through the ages, and each hangs on one line at most: the parent on this page that comes last.
    /// What else a node rests on is written below it. Lines never cross each other or run through a node.
    /// Columns and rows are counted from 0; how large they are is up to who draws it.
    /// </summary>
    public class TopicPage
    {
        /// <summary>A stretch of columns that belongs to one age.</summary>
        public record Age(string Code, int From, int Width);

        public string Topic { get; }
        public List<NodeDef> Nodes { get; }
        /// <summary>Empty for topics that don't go by ages.</summary>
        public List<Age> Ages { get; } = new();
        public Dictionary<string, (int Column, int Row)> Places { get; } = new();
        /// <summary>The parent that a node's line comes from.</summary>
        public Dictionary<string, string> LineFrom { get; } = new();
        /// <summary>The other parents, which are only named.</summary>
        public Dictionary<string, string[]> AlsoNeeds { get; } = new();
        public int Columns { get; }
        public int Rows { get; }

        readonly WebContent web;
        readonly bool byAge;
        readonly Dictionary<string, int> steps = new();
        readonly ILookup<string, string> children;

        public TopicPage(WebContent web, string topic)
        {
            this.web = web;
            Topic = topic;
            Nodes = web.Nodes.Values.Where(node => web.TopicOf(node) == topic).ToList();
            byAge = Nodes.Any(node => web.AgeOf(node) > 0) && Nodes.All(node => node.Branch == Branches.Mundane);

            foreach (NodeDef node in Nodes)
            {
                string from = node.Parents.Where(parent => web.TopicOf(web.Nodes[parent]) == topic).OrderByDescending(parent => AgeOf(parent)).ThenByDescending(web.DepthOf).FirstOrDefault();
                if (from != null) LineFrom[node.Code] = from;
                AlsoNeeds[node.Code] = node.Parents.Where(parent => parent != from).ToArray();
            }
            children = LineFrom.ToLookup(line => line.Value, line => line.Key);

            var columnOf = new Dictionary<int, int>();
            foreach (var age in Nodes.GroupBy(node => AgeOf(node.Code)).OrderBy(age => age.Key))
            {
                int width = 1 + age.Max(node => StepsInAge(node.Code));
                columnOf[age.Key] = Columns;
                if (byAge) Ages.Add(new Age(WebContent.Ages[age.Key], Columns, width));
                Columns += width;
            }
            int Column(string code) => columnOf[AgeOf(code)] + StepsInAge(code);

            var page = new Shape();
            foreach (string root in Nodes.Select(node => node.Code).Where(code => !LineFrom.ContainsKey(code)).OrderBy(Column).ThenByDescending(Reach))
            {
                page.Add(ShapeOf(root, Column), 0);
            }
            foreach (var (code, place) in page.Nodes) Places[code] = place;
            Rows = Places.Count == 0 ? 0 : Places.Values.Max(place => place.Row) + 1;
        }

        int AgeOf(string code) => byAge ? web.AgeOf(web.Nodes[code]) : 0;

        /// <summary>How many nodes of the same age come before it on its line.</summary>
        int StepsInAge(string code)
        {
            if (!steps.TryGetValue(code, out int count)) steps[code] = count = LineFrom.TryGetValue(code, out string from) && AgeOf(from) == AgeOf(code) ? StepsInAge(from) + 1 : 0;
            return count;
        }

        /// <summary>Length of the longest line that starts at a node.</summary>
        int Reach(string code) => 1 + children[code].Select(Reach).DefaultIfEmpty(0).Max();

        /// <summary>A node with all that hangs on it. The longest line goes straight on, the others branch off below, as high up as they fit.</summary>
        Shape ShapeOf(string code, System.Func<string, int> column)
        {
            int at = column(code), lowest = 0;
            var after = new Shape();
            foreach (string child in children[code].OrderByDescending(Reach).ThenBy(column))
            {
                Shape shape = ShapeOf(child, column);
                // The line that leads to it
                for (int i = at + 1; i < column(child); i++)
                {
                    shape.Cells.Add((i, 0));
                    shape.Gaps.Add((i, 0));
                }
                lowest = Math.Max(lowest, after.Add(shape, after.Nodes.Count == 0 ? 0 : 1));
            }
            after.Nodes[code] = (at, 0);
            after.Cells.Add((at, 0));
            if (children[code].Any()) for (int row = 0; row <= lowest; row++) after.Gaps.Add((at, row));
            return after;
        }

        /// <summary>The room that some nodes and their lines take up.</summary>
        class Shape
        {
            public readonly Dictionary<string, (int Column, int Row)> Nodes = new();
            /// <summary>Taken by a node, or by a line that passes.</summary>
            public readonly HashSet<(int Column, int Row)> Cells = new();
            /// <summary>Taken by a line in the gap after the column.</summary>
            public readonly HashSet<(int Column, int Row)> Gaps = new();

            /// <summary>Puts another one into the first row where nothing touches. Returns that row.</summary>
            public int Add(Shape other, int row)
            {
                while (other.Cells.Any(at => Cells.Contains((at.Column, at.Row + row))) || other.Gaps.Any(at => Gaps.Contains((at.Column, at.Row + row)))) row++;
                foreach (var (code, at) in other.Nodes) Nodes[code] = (at.Column, at.Row + row);
                Cells.UnionWith(other.Cells.Select(at => (at.Column, at.Row + row)));
                Gaps.UnionWith(other.Gaps.Select(at => (at.Column, at.Row + row)));
                return row;
            }
        }
    }

    /// <summary>A topic page at a size, with the part of it that shows. Units are those of the interface at scale 1.</summary>
    public class PageView
    {
        public const double NodeSize = 44, HeadHeight = 24;
        const double LeastColumn = 82, MostColumn = 150, LeastRow = 86, MostRow = 108;

        public readonly TopicPage Page;
        public readonly double Width, Height, Column, Row, Top;
        public double ScrollX { get; private set; }
        public double ScrollY { get; private set; }
        public double MostX => Math.Max(0, Page.Columns * Column - Width);
        public double MostY => Math.Max(0, Top + Page.Rows * Row - Height);

        public PageView(TopicPage page, double width, double height)
        {
            (Page, Width, Height) = (page, width, height);
            Top = page.Ages.Count > 0 ? HeadHeight : 0;
            Column = Math.Clamp(width / Math.Max(1, page.Columns), LeastColumn, MostColumn);
            Row = Math.Clamp((height - Top) / Math.Max(1, page.Rows), LeastRow, MostRow);
        }

        public void ScrollTo(double x, double y) => (ScrollX, ScrollY) = (Math.Clamp(x, 0, MostX), Math.Clamp(y, 0, MostY));

        /// <summary>Middle of a node's picture.</summary>
        public (double X, double Y) PlaceOf(string node)
        {
            var (column, row) = Page.Places[node];
            return ((column + 0.5) * Column - ScrollX, Top + row * Row + NodeSize / 2 + 8 - ScrollY);
        }

        /// <summary>Scrolls no further than it takes to have the node with its name in view.</summary>
        public void Show(string node)
        {
            if (!Page.Places.TryGetValue(node, out var place)) return;
            double left = place.Column * Column, top = place.Row * Row;
            ScrollTo(Math.Clamp(ScrollX, left + Column - Width, left), Math.Clamp(ScrollY, Math.Min(top, Top + top + Row - Height), top));
        }

        public string NodeAt(double x, double y) => Page.Places.Keys.FirstOrDefault(node => PlaceOf(node) is var at && Math.Abs(at.X - x) <= Math.Min(Column / 2, 40) && y >= at.Y - NodeSize / 2 && y <= at.Y + NodeSize / 2 + 26);

        /// <summary>The line to a node: from its parent to the turn, down or not, and on to the node.</summary>
        public (double FromX, double FromY, double TurnX, double ToX, double ToY) LineTo(string node)
        {
            var from = PlaceOf(Page.LineFrom[node]);
            var to = PlaceOf(node);
            return (from.X + NodeSize / 2, from.Y, from.X + Column / 2, to.X - NodeSize / 2, to.Y);
        }
    }
}

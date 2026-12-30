using System;
using System.Collections.Generic;
using System.Linq;

namespace TechWeb
{
    /// <summary>One stretch of a line. Lines from the same node share a stem, so a stretch can lead to several nodes.</summary>
    public class WebStretch
    {
        public (double x, double y) From, To;
        /// <summary>Leaves and arrives up or down rather than sideways.</summary>
        public bool Upright;
        public string Parent;
        /// <summary>Branch that gives the colour.</summary>
        public string Branch;
        public HashSet<string> Children { get; } = new();
    }

    /// <summary>
    /// Places the nodes and leads the lines around them. The mundane branch grows down from the top, magic and temporal grow
    /// up from the bottom corners. Artifice and Clockwork lie between them and run inward to Convergence, with Chronomancy
    /// rising to it from below. Units are pixels at zoom 1.
    /// </summary>
    public class WebLayout
    {
        public const double NodeSize = 56;
        /// <summary>Room for a node with its name underneath.</summary>
        const double CellWidth = 128, CellHeight = 138, StemWidth = 26;
        /// <summary>Wider tiers are split into several rows.</summary>
        const int MostPerRow = 9;
        const double BandGap = 190;

        public Dictionary<string, (double x, double y)> Positions { get; } = new();
        /// <summary>Where each branch's name goes, just before its first row.</summary>
        public Dictionary<string, (double x, double y)> Labels { get; } = new();
        public List<WebStretch> Stretches { get; } = new();

        readonly WebContent web;
        readonly Dictionary<string, Grid> grids = new();

        public WebLayout(WebContent web)
        {
            this.web = web;
            foreach (string branch in Branches.All)
            {
                bool pure = branch is Branches.Mundane or Branches.Magic or Branches.Temporal;
                var grid = new Grid(web, branch, branch is not (Branches.Artifice or Branches.Clockwork), pure ? MostPerRow : 100);
                if (grid.Rows.Count > 0) grids[branch] = grid;
            }

            // Top to bottom: mundane, the hybrids with Convergence in their middle, Chronomancy, then magic and temporal
            Grid Of(string branch) => grids.GetValueOrDefault(branch);
            double Deep(string branch) => Of(branch) is Grid grid ? (grid.Rows.Count - 1) * grid.RowStep : 0;
            double Wide(string branch) => Of(branch)?.Width ?? 0;

            double bandHeight = new[] { Wide(Branches.Artifice), Wide(Branches.Clockwork), CellHeight }.Max();
            double band = Deep(Branches.Mundane) + BandGap + bandHeight / 2;
            double chronomancyEnd = band + CellHeight * 1.25, chronomancyStart = chronomancyEnd + Deep(Branches.Chronomancy);
            double lowTop = Math.Max(band + bandHeight / 2 + BandGap, Of(Branches.Chronomancy) == null ? 0 : chronomancyStart + CellHeight * 0.6);
            double side = CellWidth * 1.5;

            Place(Branches.Mundane, 0, 0, 0, 1);
            Place(Branches.Artifice, -side - Deep(Branches.Artifice), band, 1, 0);
            Place(Branches.Clockwork, side + Deep(Branches.Clockwork), band, -1, 0);
            Place(Branches.Convergence, 0, band + Deep(Branches.Convergence) / 2, 0, -1);
            Place(Branches.Chronomancy, 0, chronomancyStart, 0, -1);
            Place(Branches.Magic, -Math.Max(side * 0.6 + Wide(Branches.Magic) / 2, side), lowTop + Deep(Branches.Magic), 0, -1);
            Place(Branches.Temporal, Math.Max(side * 0.6 + Wide(Branches.Temporal) / 2, side), lowTop + Deep(Branches.Temporal), 0, -1);
            Connect();
        }

        /// <summary>Puts a grid's first row at a point and lets it grow in the given direction.</summary>
        void Place(string branch, double x, double y, int growX, int growY)
        {
            if (!grids.TryGetValue(branch, out Grid grid)) return;
            foreach (Cell cell in grid.Rows.SelectMany(row => row))
            {
                double along = cell.Row * grid.RowStep;
                cell.At = growX == 0 ? (x + cell.Across, y + growY * along) : (x + growX * along, y + cell.Across);
                if (cell.IsNode) Positions[cell.Code] = cell.At;
            }
            // Below the names when growing up, beside the nodes when growing sideways
            Labels[branch] = growX != 0 ? (x, y - grid.Width / 2 - 26) : (x, growY > 0 ? y - 72 : y + 104);
        }

        void Connect()
        {
            var byEnds = new Dictionary<(Cell, Cell), WebStretch>();
            void Add(Cell from, Cell to, bool upright, string parent, string child)
            {
                if (!byEnds.TryGetValue((from, to), out WebStretch stretch))
                {
                    stretch = new WebStretch { From = from.At, To = to.At, Upright = upright, Parent = parent, Branch = web.Nodes[to.Code].Branch };
                    byEnds[(from, to)] = stretch;
                    Stretches.Add(stretch);
                }
                stretch.Children.Add(child);
            }

            foreach (NodeDef child in web.Nodes.Values)
            {
                foreach (string parent in child.Parents)
                {
                    Grid from = grids[web.Nodes[parent].Branch], to = grids[child.Branch];
                    Cell end = to.Nodes[child.Code], at = from.Nodes[parent];
                    int until = from == to ? end.Row - 1 : from.Rows.Count - 1;
                    while (at.Row < until)
                    {
                        Add(at, at.Next, from.Upright, parent, child.Code);
                        at = at.Next;
                    }
                    Add(at, end, from.Upright, parent, child.Code);
                }
            }
        }

        public string NodeAt(double x, double y)
        {
            foreach (var (code, position) in Positions)
            {
                if (Math.Abs(position.x - x) <= NodeSize / 2 && Math.Abs(position.y - y) <= NodeSize / 2) return code;
            }
            return null;
        }

        /// <summary>A node, or the place where a line passes through a row.</summary>
        class Cell
        {
            public string Code;
            public bool IsNode;
            public int Row;
            public double Across, Size;
            public (double x, double y) At;
            /// <summary>The line's place in the next row.</summary>
            public Cell Next;
            public readonly List<Cell> Before = new(), After = new();
        }

        /// <summary>One branch in rows, ordered so that few lines cross.</summary>
        class Grid
        {
            public readonly bool Upright;
            public readonly double RowStep;
            public readonly List<List<Cell>> Rows = new();
            public readonly Dictionary<string, Cell> Nodes = new();
            public double Width => Rows.Max(row => row[^1].Across + row[^1].Size / 2) - Rows.Min(row => row[0].Across - row[0].Size / 2);

            readonly double nodeSize;

            public Grid(WebContent web, string branch, bool upright, int mostPerRow)
            {
                Upright = upright;
                (RowStep, nodeSize) = upright ? (CellHeight, CellWidth) : (CellWidth * 1.08, CellHeight);
                var defs = web.Nodes.Values.Where(node => node.Branch == branch).ToDictionary(node => node.Code);
                if (defs.Count == 0) return;

                FillRows(defs, mostPerRow);
                AddLines(web, defs);
                Sort();
                Spread();
            }

            void FillRows(Dictionary<string, NodeDef> defs, int mostPerRow)
            {
                var tiers = new Dictionary<string, int>();
                int TierOf(NodeDef def)
                {
                    if (tiers.TryGetValue(def.Code, out int tier)) return tier;
                    return tiers[def.Code] = def.Parents.Where(defs.ContainsKey).Select(parent => TierOf(defs[parent]) + 1).Append(def.Tier).Max();
                }
                var children = defs.Values.SelectMany(def => def.Parents.Where(defs.ContainsKey).Select(parent => (parent, def.Code))).ToLookup(pair => pair.parent, pair => pair.Code);
                int Followers(string code) => children[code].Select(child => Followers(child) + 1).DefaultIfEmpty(0).Max();

                foreach (var tier in defs.Values.GroupBy(TierOf).OrderBy(tier => tier.Key))
                {
                    // What much else rests on comes first
                    var nodes = tier.OrderByDescending(def => Followers(def.Code)).ThenBy(def => def.Code, StringComparer.Ordinal).ToList();
                    int rows = (nodes.Count + mostPerRow - 1) / mostPerRow, perRow = (nodes.Count + rows - 1) / rows;
                    foreach (NodeDef[] part in nodes.Chunk(perRow))
                    {
                        var row = part.Select(def => new Cell { Code = def.Code, IsNode = true, Row = Rows.Count, Size = nodeSize }).ToList();
                        foreach (Cell cell in row) Nodes[cell.Code] = cell;
                        Rows.Add(row);
                    }
                }
            }

            /// <summary>Lines that skip rows, or leave for another branch, get a place of their own in every row they pass.</summary>
            void AddLines(WebContent web, Dictionary<string, NodeDef> defs)
            {
                foreach (Cell node in Nodes.Values.ToList())
                {
                    var children = web.Nodes.Values.Where(def => def.Parents.Contains(node.Code)).ToList();
                    int until = children.Select(def => defs.ContainsKey(def.Code) ? Nodes[def.Code].Row - 1 : Rows.Count - 1).DefaultIfEmpty(0).Max();
                    Cell at = node;
                    while (at.Row < until)
                    {
                        var next = new Cell { Code = node.Code, Row = at.Row + 1, Size = StemWidth };
                        Rows[next.Row].Add(next);
                        Join(at, next);
                        at = at.Next = next;
                    }
                }
                foreach (NodeDef def in defs.Values)
                {
                    foreach (string parent in def.Parents.Where(defs.ContainsKey))
                    {
                        Cell at = Nodes[parent];
                        while (at.Row < Nodes[def.Code].Row - 1) at = at.Next;
                        Join(at, Nodes[def.Code]);
                    }
                }
            }

            static void Join(Cell from, Cell to)
            {
                from.After.Add(to);
                to.Before.Add(from);
            }

            /// <summary>Each cell moves toward the middle of its neighbours in the row before, then after, and the best order is kept.</summary>
            void Sort()
            {
                var place = new Dictionary<Cell, double>();
                void Number(List<Cell> row) { for (int i = 0; i < row.Count; i++) place[row[i]] = i - (row.Count - 1) / 2.0; }
                Rows.ForEach(Number);

                int Crossings()
                {
                    int count = 0;
                    foreach (var row in Rows)
                    {
                        var lines = row.SelectMany(cell => cell.After.Select(to => (a: place[cell], b: place[to]))).ToList();
                        for (int i = 0; i < lines.Count; i++)
                            for (int j = i + 1; j < lines.Count; j++)
                                if ((lines[i].a - lines[j].a) * (lines[i].b - lines[j].b) < 0) count++;
                    }
                    return count;
                }

                var best = Rows.Select(row => row.ToList()).ToList();
                int fewest = Crossings();
                for (int round = 0; round < 40 && fewest > 0; round++)
                {
                    bool down = round % 2 == 0;
                    foreach (var row in down ? Rows : Enumerable.Reverse(Rows))
                    {
                        double Pull(Cell cell)
                        {
                            var near = down ? cell.Before : cell.After;
                            return near.Count == 0 ? place[cell] : near.Average(other => place[other]);
                        }
                        var sorted = row.Select(cell => (cell, pull: Pull(cell))).OrderBy(entry => entry.pull).Select(entry => entry.cell).ToList();
                        row.Clear();
                        row.AddRange(sorted);
                        Number(row);
                    }
                    int crossings = Crossings();
                    if (crossings >= fewest) continue;
                    fewest = crossings;
                    best = Rows.Select(row => row.ToList()).ToList();
                }
                for (int i = 0; i < Rows.Count; i++) Rows[i] = best[i];
            }

            /// <summary>Moves cells toward their neighbours without changing the order or letting them touch.</summary>
            void Spread()
            {
                foreach (var row in Rows) Settle(row, row.Select(_ => 0.0).ToArray());
                for (int round = 0; round < 60; round++)
                {
                    foreach (var row in round % 2 == 0 ? Rows : Enumerable.Reverse(Rows))
                    {
                        Settle(row, row.Select(cell =>
                        {
                            var near = cell.Before.Concat(cell.After).ToList();
                            // A slight pull to the middle keeps the branch together
                            return near.Count == 0 ? cell.Across * 0.8 : near.Average(other => other.Across) * 0.96;
                        }).ToArray());
                    }
                }
                double middle = (Rows.Max(row => row[^1].Across) + Rows.Min(row => row[0].Across)) / 2;
                foreach (Cell cell in Rows.SelectMany(row => row)) cell.Across -= middle;
            }

            /// <summary>The closest positions to the wanted ones that keep the cells apart: neighbours that would touch move as one.</summary>
            static void Settle(List<Cell> row, double[] wanted)
            {
                var offsets = new double[row.Count];
                for (int i = 1; i < row.Count; i++) offsets[i] = offsets[i - 1] + (row[i - 1].Size + row[i].Size) / 2;

                var groups = new List<(double sum, int count)>();
                for (int i = 0; i < row.Count; i++)
                {
                    groups.Add((wanted[i] - offsets[i], 1));
                    while (groups.Count > 1 && groups[^2].sum / groups[^2].count > groups[^1].sum / groups[^1].count)
                    {
                        groups[^2] = (groups[^2].sum + groups[^1].sum, groups[^2].count + groups[^1].count);
                        groups.RemoveAt(groups.Count - 1);
                    }
                }
                int at = 0;
                foreach (var (sum, count) in groups)
                {
                    for (int i = 0; i < count; i++, at++) row[at].Across = sum / count + offsets[at];
                }
            }
        }
    }
}

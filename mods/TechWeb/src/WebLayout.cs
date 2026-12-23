using System;
using System.Collections.Generic;
using System.Linq;

namespace TechWeb
{
    /// <summary>
    /// Places the nodes. The three pure branches start at the corners of a triangle and grow inward; hybrids start in the
    /// middle of the sides, between their parents, and Convergence sits in the centre. Units are pixels at zoom 1.
    /// </summary>
    public class WebLayout
    {
        public const double NodeSize = 56;
        const double Corner = 1000, TierStep = 118, Spacing = 104, SideStart = 470;

        public Dictionary<string, (double x, double y)> Positions { get; } = new();
        /// <summary>Where each branch's name goes, just outside its first tier.</summary>
        public Dictionary<string, (double x, double y)> Labels { get; } = new();

        /// <summary>Angle from the centre in degrees, up being 90, and distance of the first tier.</summary>
        static readonly Dictionary<string, (double angle, double start)> Places = new()
        {
            [Branches.Mundane] = (90, Corner),
            [Branches.Magic] = (210, Corner),
            [Branches.Temporal] = (330, Corner),
            [Branches.Artifice] = (150, SideStart),
            [Branches.Clockwork] = (30, SideStart),
            [Branches.Chronomancy] = (270, SideStart),
            [Branches.Convergence] = (90, 0)
        };

        public WebLayout(WebContent web)
        {
            foreach (var (branch, (angle, start)) in Places)
            {
                double dx = Math.Cos(angle * Math.PI / 180), dy = -Math.Sin(angle * Math.PI / 180);
                var tiers = web.Nodes.Values.Where(node => node.Branch == branch).GroupBy(node => node.Tier).OrderBy(tier => tier.Key).ToList();
                if (tiers.Count == 0) continue;

                for (int i = 0; i < tiers.Count; i++)
                {
                    double along = start - i * TierStep;
                    var row = Order(tiers[i], dx, dy);
                    for (int j = 0; j < row.Count; j++)
                    {
                        double across = (j - (row.Count - 1) / 2.0) * Spacing;
                        Positions[row[j].Code] = (dx * along - dy * across, dy * along + dx * across);
                    }
                }
                double label = start + 88;
                Labels[branch] = (dx * label, dy * label);
            }
        }

        /// <summary>Nodes line up with their parents, so that fewer lines cross.</summary>
        List<NodeDef> Order(IEnumerable<NodeDef> tier, double dx, double dy) => tier.OrderBy(node =>
        {
            var parents = node.Parents.Where(Positions.ContainsKey).Select(parent => Positions[parent]).ToList();
            return parents.Count == 0 ? 0 : parents.Average(parent => -dy * parent.x + dx * parent.y);
        }).ThenBy(node => node.Code, StringComparer.Ordinal).ToList();

        public string NodeAt(double x, double y)
        {
            foreach (var (code, position) in Positions)
            {
                if (Math.Abs(position.x - x) <= NodeSize / 2 && Math.Abs(position.y - y) <= NodeSize / 2) return code;
            }
            return null;
        }
    }
}

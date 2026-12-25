using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    public enum ToolFit { Right, Works, Useless }

    /// <summary>How one kind of tool does on a block.</summary>
    public class ToolRating
    {
        /// <summary>Null for the bare hand.</summary>
        public EnumTool? Tool;
        public ToolFit Fit;
        /// <summary>The simplest tool of its kind that breaks the block, or that there is if none does.</summary>
        public ItemStack Example;
        /// <summary>What only comes loose with another tool.</summary>
        public string Loses;
        /// <summary>Set where no tool does better than the bare hand.</summary>
        public bool HandWillDo;

        public string Name => Lang.Get(Tool == null ? "research:tool-hand" : "research:tool-" + Tool.ToString().ToLowerInvariant());
    }

    /// <summary>Works out which tools suit a block, by the same numbers the game breaks blocks with (see CollectibleObject.OnBlockBreaking).</summary>
    public static class ToolRatings
    {
        /// <summary>A tool has to be at least this fast, and about as fast as the best, to be the right one.</summary>
        const float WorthwhileSpeed = 1.5f, NearBest = 0.8f;
        /// <summary>These are always rated, so that there is something to compare with.</summary>
        static readonly EnumTool[] Usual = { EnumTool.Pickaxe, EnumTool.Axe, EnumTool.Shovel };

        static Dictionary<EnumTool, List<Item>> ToolsOf(ICoreAPI api) => ObjectCacheUtil.GetOrCreate(api, "research-tools", () =>
            api.World.Items.Where(item => item?.Code != null && item.Tool != null && item.CreativeInventoryTabs?.Length > 0).GroupBy(item => item.Tool.Value).ToDictionary(items => items.Key, // A prospecting pick counts as a pickaxe too, but isn't the first that comes to mind
                items => items.OrderBy(item => item.FirstCodePart() != items.Key.ToString().ToLowerInvariant()).ThenBy(item => item.ToolTier).ToList()));

        /// <summary>The tools without which something is lost.</summary>
        static HashSet<EnumTool> Needed(Block block)
        {
            var needed = (block.Drops ?? Array.Empty<BlockDropItemStack>()).Where(drop => drop?.Tool != null).Select(drop => drop.Tool.Value).ToHashSet();
            // Cut with a knife, reeds grow back
            if (block is BlockReeds) needed.Add(EnumTool.Knife);
            return needed;
        }

        /// <summary>The right tools first, the useless ones last.</summary>
        public static List<ToolRating> For(ICoreAPI api, Block block)
        {
            // Some blocks can't be broken at all
            if (block.Resistance > 10000 || block.BlockMaterial is EnumBlockMaterial.Water or EnumBlockMaterial.Lava or EnumBlockMaterial.Air) return new();
            EnumBlockMaterial material = block.BlockMaterial;
            int tier = block.RequiredMiningTier;
            var needed = Needed(block);
            var tools = ToolsOf(api);
            var able = tools.ToDictionary(kind => kind.Key, kind => kind.Value.Where(item => item.ToolTier >= tier && item.MiningSpeed?.ContainsKey(material) == true).ToList());
            var speeds = able.ToDictionary(kind => kind.Key, kind => kind.Value.Count == 0 ? 0 : kind.Value.Max(item => item.MiningSpeed[material]));
            float best = speeds.Values.DefaultIfEmpty().Max();
            string loses = string.Join(", ", (block.Drops ?? Array.Empty<BlockDropItemStack>()).Where(drop => drop?.Tool != null && drop.ResolvedItemstack != null).Select(drop => drop.ResolvedItemstack.GetName()).Distinct());

            // Plants come off as fast by hand, whatever the numbers of a tool say
            bool IsRight(EnumTool tool) => needed.Count > 0 ? needed.Contains(tool) : material != EnumBlockMaterial.Plant && speeds[tool] >= WorthwhileSpeed && speeds[tool] >= best * NearBest;
            var ratings = new List<ToolRating>();
            foreach (EnumTool tool in Usual.Concat(tools.Keys.Where(IsRight)).Distinct().Where(tools.ContainsKey))
            {
                bool right = IsRight(tool), breaks = tier == 0 || able[tool].Count > 0;
                ratings.Add(new ToolRating
                {
                    Tool = tool, Fit = !breaks ? ToolFit.Useless : right ? ToolFit.Right : ToolFit.Works,
                    Example = new ItemStack(able[tool].FirstOrDefault() ?? tools[tool][0]), Loses = breaks && !right && loses.Length > 0 ? loses : null
                });
            }
            bool anyRight = ratings.Any(rating => rating.Fit == ToolFit.Right);
            ratings.Add(new ToolRating { Fit = tier > 0 ? ToolFit.Useless : anyRight ? ToolFit.Works : ToolFit.Right, Loses = tier == 0 && loses.Length > 0 ? loses : null });
            if (tier == 0 && !anyRight) ratings.ForEach(rating => rating.HandWillDo = true);
            return ratings.OrderBy(rating => rating.Fit).ToList();
        }
    }

    /// <summary>
    /// The tools for a block with a green, yellow or red mark each, and the same in words. Below that, apart from it, what a player gets:
    /// breaking a berry bush by hand is easy, but doesn't give the bush.
    /// </summary>
    public class WikiToolsTile : WikiTile
    {
        const double Width = 350, Row = 28, Size = 26, MarkX = 104, Mark = 16, WordsX = 128, Heading = 22, WholeX = 24;
        /// <summary>A looted vessel can give dozens of things. They are all listed further down the page.</summary>
        const int MaxYields = 5;
        static readonly double[][] Colors = { new[] { 0.13, 0.69, 0.3, 1 }, new[] { 0.95, 0.82, 0.1, 1 }, new[] { 0.88, 0.16, 0.16, 1 } };
        static readonly TextDrawUtil Text = new();
        static CairoFont Font => CairoFont.WhiteDetailText();
        static CairoFont HeadingFont => CairoFont.WhiteDetailText().WithWeight(FontWeight.Bold);
        static double S(double value) => GuiElement.scaled(value);

        readonly List<(ToolRating Rating, string Words, double Y, double Height)> lines = new();
        /// <summary>Words that stand apart from the tools, with a mark or not.</summary>
        readonly List<(string Words, double X, double Y, bool Bold, ToolFit? Fit)> notes = new();
        public Collecting Collect { get; }
        public IEnumerable<ToolRating> Ratings => lines.Select(line => line.Rating);

        public WikiToolsTile(ICoreClientAPI capi, List<ToolRating> ratings, Collecting collect, int tier, Action<ItemStack> onClick) : base(capi, S(Width), 0, onClick)
        {
            Collect = collect;
            double y = 0;
            double Note(string words, double x, bool bold = false, ToolFit? fit = null, double least = 0)
            {
                notes.Add((words, x, y, bold, fit));
                return Math.Max(least, Text.GetMultilineTextHeight(bold ? HeadingFont : Font, words, S(Width - x)) / RuntimeEnv.GUIScale + 6);
            }
            y += Note(Lang.Get("research:tools-break"), 0, true, null, Heading);
            foreach (ToolRating rating in ratings)
            {
                string words = WordsFor(rating, tier);
                double height = Math.Max(Row, Text.GetMultilineTextHeight(Font, words, S(Width - WordsX)) / RuntimeEnv.GUIScale + 6);
                if (rating.Example != null) Add(new WikiCell { X = 0, Y = S(y), Size = S(Size), Stack = rating.Example });
                lines.Add((rating, words, y, height));
                y += height;
            }
            if (collect != null)
            {
                y += 6;
                y += Note(Lang.Get("research:tools-collect"), 0, true, null, Heading);
                if (collect.Words != null) y += Note(collect.Words, WholeX, false, collect.Whole, Heading);
                foreach (Yield yield in collect.Yields.Take(MaxYields))
                {
                    Add(new WikiCell { X = 0, Y = S(y), Size = S(Size), Stack = yield.Stack });
                    y += Note(Lang.Get("research:get-line", yield.Stack.GetName(), yield.How), Size + 6, false, null, Row);
                }
                if (collect.Yields.Count > MaxYields) y += Note(Lang.Get("research:get-more", collect.Yields.Count - MaxYields), Size + 6);
            }
            BoundsPerLine[0].Height = S(y + 4);
        }

        public static string WordsFor(ToolRating rating, int tier)
        {
            if (rating.Fit == ToolFit.Useless) return Lang.Get("research:fit-useless");
            if (rating.Loses != null) return Lang.Get("research:fit-loses", rating.Loses);
            if (rating.HandWillDo) return Lang.Get(rating.Tool == null ? "research:fit-hand" : "research:fit-same");
            if (rating.Fit == ToolFit.Works) return Lang.Get("research:fit-works");
            return tier > 1 ? Lang.Get("research:fit-right-tier", tier) : Lang.Get("research:fit-right");
        }

        /// <summary>A fist seen from the front: four fingers side by side with the thumb laid across them.</summary>
        public static void DrawFist(Context ctx, double x, double y, double size)
        {
            ctx.Save();
            ctx.Translate(x, y);
            ctx.Scale(size / 26, size / 26);
            ctx.LineWidth = 1.2;
            void Part(double left, double top, double width, double height, double radius, double shade)
            {
                ctx.NewPath();
                ctx.Arc(left + width - radius, top + radius, radius, -Math.PI / 2, 0);
                ctx.Arc(left + width - radius, top + height - radius, radius, 0, Math.PI / 2);
                ctx.Arc(left + radius, top + height - radius, radius, Math.PI / 2, Math.PI);
                ctx.Arc(left + radius, top + radius, radius, Math.PI, Math.PI * 1.5);
                ctx.ClosePath();
                ctx.SetSourceRGBA(0.87 * shade, 0.68 * shade, 0.51 * shade, 1);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(0.2, 0.12, 0.07, 1);
                ctx.Stroke();
            }
            Part(7, 16, 12, 9, 1.5, 0.82);
            Part(3, 9, 20, 12, 4, 0.9);
            for (int finger = 0; finger < 4; finger++) Part(3 + finger * 5, finger is 0 or 3 ? 4 : 3, 5, finger is 0 or 3 ? 11 : 12, 2.4, 1);
            Part(3, 12.5, 14, 5.5, 2.7, 1.06);
            ctx.Restore();
        }

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            double left = BoundsPerLine[0].X, top = BoundsPerLine[0].Y;
            foreach (var (rating, words, y, height) in lines)
            {
                if (rating.Tool == null) DrawFist(ctx, left, top + S(y), S(Size));
                double line = top + S(y) + (S(Size) - Font.GetFontExtents().Height) / 2;
                Text.AutobreakAndDrawMultilineTextAt(ctx, Font, rating.Name, left + S(Size + 6), line, S(MarkX - Size - 6));
                Text.AutobreakAndDrawMultilineTextAt(ctx, Font, words, left + S(WordsX), line, S(Width - WordsX));
                DrawMark(ctx, rating.Fit, left + S(MarkX), top + S(y + (Size - Mark) / 2));
            }
            foreach (var (words, x, y, bold, fit) in notes)
            {
                CairoFont font = bold ? HeadingFont : Font;
                Text.AutobreakAndDrawMultilineTextAt(ctx, font, words, left + S(x), top + S(y) + (bold ? 0 : S(3)), S(Width - x));
                if (fit != null) DrawMark(ctx, fit.Value, left, top + S(y + 3));
            }
        }

        static void DrawMark(Context ctx, ToolFit fit, double x, double y)
        {
            ctx.SetSourceRGBA(Colors[(int)fit]);
            ctx.Rectangle(x, y, S(Mark), S(Mark));
            ctx.FillPreserve();
            ctx.SetSourceRGBA(0, 0, 0, 0.6);
            ctx.LineWidth = S(1);
            ctx.Stroke();
        }
    }
}

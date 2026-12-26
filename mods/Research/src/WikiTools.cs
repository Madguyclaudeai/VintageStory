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
        /// <summary>The simplest tool of its kind that breaks the block.</summary>
        public ItemStack Example;
        /// <summary>All tools of its kind that break it.</summary>
        public List<Item> Able = new();
        /// <summary>What only comes loose with another tool.</summary>
        public string Loses;
        /// <summary>Set where no tool does better than the bare hand.</summary>
        public bool HandWillDo;
        /// <summary>Whether it takes several blocks at once, like a scythe in the grass.</summary>
        public bool Several;
        /// <summary>Quicker than the bare hand, without being the right tool.</summary>
        public bool Faster;

        public string Name => ToolRatings.NameOf(Tool);
    }

    /// <summary>Works out which tools break a block and which suit it, by the same numbers the game breaks blocks with (see CollectibleObject.OnBlockBreaking).</summary>
    public static class ToolRatings
    {
        /// <summary>A tool has to be at least this fast, and about as fast as the best, to be the right one.</summary>
        const float WorthwhileSpeed = 1.5f, NearBest = 0.8f;

        static Dictionary<EnumTool, List<Item>> ToolsOf(ICoreAPI api) => ObjectCacheUtil.GetOrCreate(api, "research-tools", () =>
            api.World.Items.Where(item => item?.Code != null && item.Tool != null && item.CreativeInventoryTabs?.Length > 0).GroupBy(item => item.Tool.Value).ToDictionary(items => items.Key, // A prospecting pick counts as a pickaxe too, but isn't the first that comes to mind
                items => items.OrderBy(item => item.FirstCodePart() != items.Key.ToString().ToLowerInvariant()).ThenBy(item => item.ToolTier).ToList()));

        public static string NameOf(EnumTool? tool) => Lang.Get(tool == null ? "research:tool-hand" : "research:tool-" + tool.ToString().ToLowerInvariant());

        /// <summary>All tools of a kind, the simplest first. None for the bare hand.</summary>
        public static List<Item> AllOf(ICoreAPI api, EnumTool? tool) => tool == null ? new() : ToolsOf(api).GetValueOrDefault(tool.Value) ?? new();

        /// <summary>The tools without which something is lost.</summary>
        static HashSet<EnumTool> Needed(Block block)
        {
            var needed = (block.Drops ?? Array.Empty<BlockDropItemStack>()).Where(drop => drop?.Tool != null).Select(drop => drop.Tool.Value).ToHashSet();
            // Cut with one of these, reeds grow back
            if (block is BlockReeds) needed.UnionWith(new[] { EnumTool.Knife, EnumTool.Scythe, EnumTool.Sickle });
            return needed;
        }

        /// <summary>The kinds of tool that are any use on the block, the right ones first, and the bare hand if that breaks it. Empty if nothing does.</summary>
        public static List<ToolRating> For(ICoreAPI api, Block block)
        {
            // Some blocks can't be broken at all
            if (block.Resistance > 10000 || block.BlockMaterial is EnumBlockMaterial.Water or EnumBlockMaterial.Lava or EnumBlockMaterial.Air) return new();
            EnumBlockMaterial material = block.BlockMaterial;
            int tier = block.RequiredMiningTier;
            var needed = Needed(block);
            string loses = string.Join(", ", (block.Drops ?? Array.Empty<BlockDropItemStack>()).Where(drop => drop?.Tool != null && drop.ResolvedItemstack != null).Select(drop => drop.ResolvedItemstack.GetName()).Distinct());
            if (loses.Length == 0) loses = null;

            var tools = ToolsOf(api);
            var able = tools.ToDictionary(kind => kind.Key, kind => kind.Value.Where(item => item.ToolTier >= tier && item.MiningSpeed?.ContainsKey(material) == true).ToList());
            var speeds = able.ToDictionary(kind => kind.Key, kind => kind.Value.Count == 0 ? 0 : kind.Value.Max(item => item.MiningSpeed[material]));
            float best = speeds.Values.DefaultIfEmpty().Max();
            // Plants come off as fast by hand, whatever the numbers of a tool say
            bool isPlant = material == EnumBlockMaterial.Plant;

            var ratings = new List<ToolRating>();
            foreach (var (tool, items) in tools)
            {
                bool several = tier == 0 && items.Any(item => item is ItemShears shears && shears.CanMultiBreak(block));
                bool breaks = able[tool].Count > 0 || tier == 0 && (several || needed.Contains(tool));
                if (!breaks) continue;
                bool right = needed.Count > 0 ? needed.Contains(tool) : several || !isPlant && speeds[tool] >= WorthwhileSpeed && speeds[tool] >= best * NearBest;
                // Where the bare hand does just as well, a tool isn't worth a word
                bool faster = !isPlant && speeds[tool] > 1.05f;
                if (!right && !faster && tier == 0) continue;
                ratings.Add(new ToolRating
                {
                    Tool = tool, Fit = right ? ToolFit.Right : ToolFit.Works, Several = several, Faster = faster,
                    Example = new ItemStack(able[tool].FirstOrDefault() ?? items[0]), Able = able[tool].Count > 0 ? able[tool] : items, Loses = right ? null : loses
                });
            }
            if (tier == 0)
            {
                bool handWillDo = !ratings.Any(rating => rating.Fit == ToolFit.Right && !rating.Several);
                ratings.Add(new ToolRating { Fit = handWillDo ? ToolFit.Right : ToolFit.Works, Loses = loses });
                if (handWillDo) ratings.ForEach(rating => rating.HandWillDo = true);
            }
            return ratings.OrderBy(rating => rating.Fit).ThenBy(rating => rating.Several).ThenByDescending(rating => rating.Tool == null ? 0 : speeds[rating.Tool.Value]).ToList();
        }
    }

    /// <summary>
    /// How to get what a block is there for, under a title that fits it: harvest a crop, dig soil, mine rock.
    /// The tools for a block as pictures on a green or yellow ground, those that do equally well side by side, and what that means in words.
    /// Below that, apart from it, what a player gets and with which tool: breaking a berry bush by hand is easy, but doesn't give the bush.
    /// </summary>
    public class WikiToolsTile : WikiTile
    {
        const double Width = 350, Icon = 34, Step = 52, NameHeight = 15, Small = 28, Heading = 22;
        const int PerRow = 4;
        /// <summary>A looted vessel can give dozens of things. They are all listed further down the page.</summary>
        const int MaxYields = 5;
        static readonly double[][] Colors = { new[] { 0.13, 0.6, 0.27, 1 }, new[] { 0.85, 0.68, 0.08, 1 }, new[] { 0.78, 0.16, 0.16, 1 } };
        static readonly double[] GreyGround = { 0.33, 0.33, 0.33, 1 }, GreyText = { 0.62, 0.62, 0.62, 1 };
        static readonly TextDrawUtil Text = new();
        static CairoFont Font => CairoFont.WhiteDetailText();
        static CairoFont HeadingFont => CairoFont.WhiteDetailText().WithWeight(FontWeight.Bold);
        static CairoFont NameFont => CairoFont.WhiteDetailText().WithFontSize(11.5f).WithOrientation(EnumTextOrientation.Center);
        static double S(double value) => GuiElement.scaled(value);

        /// <summary>The coloured ground of a picture. The fist has no item to show, so it is drawn along with it.</summary>
        readonly List<(double X, double Y, double Size, ToolFit Fit, bool Fist, bool Grey)> grounds = new();
        readonly List<(string Words, double X, double Y, double Width, CairoFont Font)> texts = new();
        /// <summary>What the player has held. Null if that isn't known, and then nothing is grey.</summary>
        readonly KnownRecipes recipes;
        bool anyGrey;
        public Collecting Collect { get; }
        public List<ToolRating> Ratings { get; }

        public WikiToolsTile(ICoreClientAPI capi, List<ToolRating> ratings, Collecting collect, int tier, KnownRecipes recipes, Action<ItemStack> onClick) : base(capi, S(Width), 0, onClick)
        {
            Collect = collect;
            Ratings = ratings;
            this.recipes = recipes;
            double y = 0;
            Purpose purpose = collect?.Purpose ?? Purpose.Take;
            Head("purpose-" + purpose.ToString().ToLowerInvariant());
            if (purpose == Purpose.Crop) Harvest();
            else if (purpose == Purpose.Pick)
            {
                Yields();
                // By hand it may come off and still give nothing. A tool that takes several is worth knowing, unless it is listed already
                Groups(ratings.Where(rating => rating.Tool == null ? rating.Loses != null : rating.Several && !collect.Yields.Any(yield => yield.Tools.Contains(rating.Tool))));
                Whole();
            }
            else
            {
                Groups(ratings);
                if (collect != null)
                {
                    y += 2;
                    Head("tools-collect");
                    Whole();
                    Yields();
                }
            }
            if (anyGrey)
            {
                texts.Add((Lang.Get("research:tools-grey"), 0, y, Width, Font.WithColor(GreyText)));
                y += HeightOf(Lang.Get("research:tools-grey"), Width) + 4;
            }
            BoundsPerLine[0].Height = S(y + 4);

            void Head(string key, params object[] args)
            {
                texts.Add((Lang.Get("research:" + key, args), 0, y, Width, HeadingFont));
                y += Math.Max(Heading, HeightOf(Lang.Get("research:" + key, args), Width) + 5);
            }

            // Leads with when, then how, then what for
            void Harvest()
            {
                CropStage ripe = collect.Stages[0];
                string when = collect.IsRipe ? Lang.Get("research:crop-ripe") : Lang.Get("research:crop-wait", ripe.First, collect.Stage);
                ItemStack grown = new(capi.World.GetBlock(collect.Block.Block.CodeWithParts(ripe.Last.ToString())) ?? collect.Block.Block);
                y += Line(when, Small + 6, () => Picture(grown, 0, y, Small, collect.IsRipe ? ToolFit.Right : ToolFit.Works));
                Groups(ratings.Where(rating => rating.Tool == null || rating.Several), "crop-break");
                foreach (CropStage stage in collect.Stages)
                {
                    y += 2;
                    Head(stage == ripe ? "crop-gives-ripe" : stage.First == stage.Last ? "crop-gives-stage" : "crop-gives-early", stage.First, stage.Last);
                    if (stage.Yields.Count == 0) y += Line(Lang.Get("research:crop-gives-nothing"), 0, () => { });
                    foreach (Yield yield in stage.Yields) y += Line(yield.Words, Small + 6, () => Add(new WikiCell { X = 0, Y = S(y), Size = S(Small), Stack = yield.Stack }));
                }
                BlockCropProperties props = collect.Block.Block.CropProps;
                y += 2;
                y += Line(Lang.Get("research:crop-wild"), 0, () => { });
                y += Line(Lang.Get("research:crop-grows", WikiTables.DaysToGrow(capi, props), Lang.Get("research:nutrient-" + props.RequiredNutrient.ToString().ToLowerInvariant())), 0, () => { });
            }

            void Whole()
            {
                if (collect.Words != null) y += Line(collect.Words, collect.Whole == null ? 0 : Small + 6, () => { if (collect.Whole != null) Picture(collect.Block, 0, y, Small, collect.Whole.Value); });
            }

            void Yields()
            {
                foreach (Yield yield in collect.Yields.Take(MaxYields))
                {
                    y += Line(yield.Words, (1 + yield.Tools.Count) * (Small + 4) + 4, () =>
                    {
                        Add(new WikiCell { X = 0, Y = S(y), Size = S(Small), Stack = yield.Stack });
                        for (int i = 0; i < yield.Tools.Count; i++) PictureTool(ToolRatings.AllOf(capi, yield.Tools[i]), (i + 1) * (Small + 4), y, Small, yield.Chance >= 1 ? ToolFit.Right : ToolFit.Works);
                    });
                }
                if (collect.Yields.Count > MaxYields) y += Line(Lang.Get("research:get-more", collect.Yields.Count - MaxYields), Small + 6, () => { });
            }

            void Groups(IEnumerable<ToolRating> some, string handWords = null)
            {
                foreach (var group in some.GroupBy(rating => (rating.Fit, Words: handWords != null && rating.Tool == null ? Lang.Get("research:" + handWords) : WordsFor(rating, tier))))
                {
                    // What the player can take up right away comes first
                    var alike = group.OrderByDescending(rating => rating.Tool == null || recipes?.FirstHeld(rating.Able) != null).ToList();
                    for (int i = 0; i < alike.Count; i++)
                    {
                        double x = i % PerRow * Step, top = y + i / PerRow * (Icon + NameHeight + 4);
                        bool grey = PictureTool(alike[i].Able, x + (Step - Icon) / 2 - 4, top, Icon, group.Key.Fit);
                        texts.Add((alike[i].Name, x - 4, top + Icon + 1, Step, grey ? NameFont.WithColor(GreyText) : NameFont));
                    }
                    double left = Math.Min(alike.Count, PerRow) * Step + 4, height = HeightOf(group.Key.Words, Width - left);
                    texts.Add((group.Key.Words, left, y + Math.Max(0, (Icon - height) / 2), Width - left, Font));
                    y += Math.Max((alike.Count + PerRow - 1) / PerRow * (Icon + NameHeight + 4), height) + 4;
                }
            }

            // Returns the height, for the caller to move on by
            double Line(string words, double x, Action pictures)
            {
                pictures();
                double height = HeightOf(words, Width - x);
                texts.Add((words, x, y + (x == 0 ? 0 : Math.Max(0, (Small - height) / 2)), Width - x, Font));
                return (x == 0 ? height : Math.Max(Small, height)) + 5;
            }
        }

        static double HeightOf(string words, double width) => Text.GetMultilineTextHeight(Font, words, S(width)) / RuntimeEnv.GUIScale;

        /// <param name="stack">Null for the fist.</param>
        void Picture(ItemStack stack, double x, double y, double size, ToolFit fit, bool grey = false)
        {
            grounds.Add((x, y, size, fit, stack == null, grey));
            if (stack != null) Add(new WikiCell { X = S(x), Y = S(y), Size = S(size), Stack = stack, Grey = grey });
        }

        /// <summary>Shows the tool of its kind that the player has held, or the simplest one greyed out. Returns whether it is grey.</summary>
        /// <param name="kind">Empty for the bare hand.</param>
        bool PictureTool(List<Item> kind, double x, double y, double size, ToolFit fit)
        {
            ItemStack held = recipes?.FirstHeld(kind);
            bool grey = recipes != null && kind.Count > 0 && held == null;
            anyGrey |= grey;
            Picture(held ?? (kind.Count == 0 ? null : new ItemStack(kind[0])), x, y, size, fit, grey);
            return grey;
        }

        public static string WordsFor(ToolRating rating, int tier)
        {
            if (rating.Loses != null) return Lang.Get("research:fit-loses", rating.Loses);
            if (rating.Fit == ToolFit.Right && rating.Several) return Lang.Get("research:fit-several");
            if (rating.HandWillDo && rating.Tool == null) return Lang.Get("research:fit-hand");
            if (rating.Fit == ToolFit.Works) return Lang.Get(rating.Faster ? "research:fit-faster" : "research:fit-works");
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
            foreach (var (x, y, size, fit, fist, grey) in grounds)
            {
                GuiElement.RoundRectangle(ctx, left + S(x), top + S(y), S(size), S(size), S(3));
                ctx.SetSourceRGBA(grey ? GreyGround : Colors[(int)fit]);
                ctx.FillPreserve();
                ctx.SetSourceRGBA(0, 0, 0, 0.6);
                ctx.LineWidth = S(1);
                ctx.Stroke();
                if (fist) DrawFist(ctx, left + S(x + size * 0.1), top + S(y + size * 0.1), S(size * 0.8));
            }
            foreach (var (words, x, y, width, font) in texts) Text.AutobreakAndDrawMultilineTextAt(ctx, font, words, left + S(x), top + S(y), S(width), font.Orientation);
        }
    }
}

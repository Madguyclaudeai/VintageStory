using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>One item drawn somewhere on a tile. Positions are in screen pixels from the tile's corner.</summary>
    public class WikiCell
    {
        public double X, Y, Size;
        public ItemStack Stack;
        public bool ShowAmount;
        /// <summary>A picture for a whole category has no tooltip and leads nowhere, because it stands for all of them.</summary>
        public bool Stands;
        public GridRecipe Recipe;
        public int RecipeIndex;
        /// <summary>The player has never held it.</summary>
        public bool Grey;
        internal ItemSlot Slot;
        /// <summary>Keeps the shape and takes most of the colour and light.</summary>
        public static readonly int GreyTint = ColorUtil.ToRgba(150, 95, 95, 95);
    }

    /// <summary>The parts of a tile that don't move. Only uses Cairo, so that they can be drawn without the game.</summary>
    public static class WikiPainter
    {
        public const double SlotSize = 46, Gap = 3;
        const double ResultX = 176, TextX = 236, TextWidth = 240;

        static double S(double value) => GuiElement.scaled(value);
        static readonly TextDrawUtil Text = new();
        static CairoFont LegendFont => CairoFont.WhiteDetailText().WithLineHeightMultiplier(1.15);

        // ---- One slot ----

        /// <summary>Places what fits in a slot: one thing, up to four side by side, or a picture with the letter of the category.</summary>
        public static IEnumerable<WikiCell> Cells(List<ItemStack> stacks, double x, double y, double size)
        {
            if (stacks.Count > WikiRecipe.MaxShown)
            {
                yield return new WikiCell { X = x, Y = y, Size = size * 0.7, Stack = stacks[0], Stands = true };
                yield break;
            }
            for (int i = 0; i < stacks.Count; i++)
            {
                double part = stacks.Count == 1 ? 1 : stacks.Count == 2 ? 0.58 : 0.5;
                bool right = stacks.Count == 2 ? i == 1 : i % 2 == 1, low = stacks.Count == 2 ? i == 1 : i > 1;
                yield return new WikiCell { X = x + (right ? size * (1 - part) : 0), Y = y + (low ? size * (1 - part) : 0), Size = size * part, Stack = stacks[i] };
            }
        }

        public static void DrawSlot(Context ctx, double x, double y, double size, int count, string letter)
        {
            if (Ink.On) ctx.SetSourceRGBA(0.35, 0.22, 0.1, 0.22); else ctx.SetSourceRGBA(1, 1, 1, 0.2);
            ctx.Rectangle(x, y, size, size);
            ctx.Fill();

            ctx.LineWidth = S(1);
            ctx.SetSourceRGBA(0, 0, 0, 0.45);
            if (letter != null)
            {
                double badge = size * 0.42;
                ctx.SetSourceRGBA(0.93, 0.74, 0.4, 0.95);
                ctx.Rectangle(x + size - badge, y + size - badge, badge, badge);
                ctx.Fill();
                CairoFont font = CairoFont.WhiteDetailText().WithWeight(FontWeight.Bold).WithColor(new[] { 0.16, 0.12, 0.08, 1 });
                font.SetupContext(ctx);
                TextExtents extents = ctx.TextExtents(letter);
                ctx.MoveTo(x + size - badge / 2 - extents.Width / 2 - extents.XBearing, y + size - badge / 2 - extents.Height / 2 - extents.YBearing);
                ctx.ShowText(letter);
            }
            else if (count == 2)
            {
                ctx.MoveTo(x + size, y);
                ctx.LineTo(x, y + size);
                ctx.Stroke();
            }
            else if (count > 2)
            {
                ctx.MoveTo(x + size / 2, y);
                ctx.LineTo(x + size / 2, y + size);
                ctx.MoveTo(x, y + size / 2);
                ctx.LineTo(x + size, y + size / 2);
                ctx.Stroke();
            }
        }

        // ---- A recipe: grid, result, and what the letters mean ----

        static (double x, double y) PlaceOf(int column) => column switch
        {
            < 9 => (S(column % 3 * (SlotSize + Gap)), S(column / 3 * (SlotSize + Gap))),
            9 => (S(ResultX), S(SlotSize + Gap)),
            _ => (S(ResultX), S(2 * (SlotSize + Gap)))
        };

        public static double Width => S(TextX + TextWidth);

        public static double HeightOf(List<string> legend) =>
            Math.Max(S(3 * SlotSize + 2 * Gap), legend.Sum(line => Text.GetMultilineTextHeight(LegendFont, line, S(TextWidth)) + S(3)));

        public static List<WikiCell> CellsOf(WikiRecipe recipe)
        {
            var cells = new List<WikiCell>();
            for (int i = 0; i < recipe.Slots.Length; i++)
            {
                WikiSlot slot = recipe.Slots[i];
                if (slot == null) continue;
                var (x, y) = PlaceOf(i);
                int option = 0;
                foreach (WikiCell cell in Cells(slot.Stacks, x, y, S(SlotSize)))
                {
                    GridRecipe source = slot.Recipes[option++];
                    ItemStack stack = cell.Stack.Clone();
                    stack.StackSize = slot.Quantity;
                    cell.Stack = stack;
                    cell.ShowAmount = true;
                    if (i < 9)
                    {
                        cell.Recipe = source;
                        cell.RecipeIndex = source.GetGridIndex(i / 3, i % 3, source.ResolvedIngredients, source.Width);
                    }
                    cells.Add(cell);
                }
            }
            return cells;
        }

        public static void DrawRecipe(Context ctx, double x, double y, WikiRecipe recipe, WikiCategories categories, List<string> legend)
        {
            for (int i = 0; i < recipe.Slots.Length; i++)
            {
                WikiSlot slot = recipe.Slots[i];
                if (slot == null && i >= 9) continue;
                var (left, top) = PlaceOf(i);
                DrawSlot(ctx, x + left, y + top, S(SlotSize), slot?.Stacks.Count ?? 0, slot?.TooMany == true ? categories.For(slot.Stacks).Letter : null);
            }

            CairoFont sign = CairoFont.WhiteMediumText();
            Text.AutobreakAndDrawMultilineTextAt(ctx, sign, "=", x + S(154), y + S(SlotSize + Gap + 8), S(20));
            if (recipe.LeftOver != null) Text.AutobreakAndDrawMultilineTextAt(ctx, sign, "+", x + S(154), y + S(2 * (SlotSize + Gap) + 8), S(20));

            double line = y;
            foreach (string text in legend)
            {
                Text.AutobreakAndDrawMultilineTextAt(ctx, LegendFont, text, x + S(TextX), line, S(TextWidth));
                line += Text.GetMultilineTextHeight(LegendFont, text, S(TextWidth)) + S(3);
            }
        }
    }

    /// <summary>A block of a handbook page with items on it that stay put.</summary>
    public abstract class WikiTile : ItemstackComponentBase
    {
        protected readonly List<WikiCell> Cells = new();
        readonly Action<ItemStack> onClick;

        protected WikiTile(ICoreClientAPI capi, double width, double height, Action<ItemStack> onClick) : base(capi)
        {
            this.onClick = onClick;
            Float = EnumFloat.Inline;
            BoundsPerLine = new[] { new LineRectangled(0, 0, width, height) };
        }

        protected void Add(WikiCell cell)
        {
            cell.Slot = new DummySlot(cell.Stack, dummyInv);
            Cells.Add(cell);
        }

        protected virtual string ExtraTooltip => null;

        protected override string OnRequireInfoText(ItemSlot slot) => base.OnRequireInfoText(slot) + ExtraTooltip;

        public override EnumCalcBoundsResult CalcBounds(TextFlowPath[] flowPath, double currentLineHeight, double offsetX, double lineY, out double nextOffsetX)
        {
            LineRectangled bounds = BoundsPerLine[0];
            offsetX += GuiElement.scaled(PaddingLeft);
            TextFlowPath line = GetCurrentFlowPathSection(flowPath, lineY);
            // A picture on the left takes up part of the line
            offsetX = Math.Max(offsetX, line.X1);
            bool nextLine = offsetX > line.X1 && offsetX + bounds.Width > line.X2;
            bounds.Y = lineY + (nextLine ? currentLineHeight + GuiElement.scaled(UnscaledMarginTop) : 0);
            bounds.X = nextLine ? GetCurrentFlowPathSection(flowPath, bounds.Y)?.X1 ?? 0 : offsetX;
            nextOffsetX = bounds.X + bounds.Width + GuiElement.scaled(PaddingRight);
            return nextLine ? EnumCalcBoundsResult.Nextline : EnumCalcBoundsResult.Continue;
        }

        public override void RenderInteractiveElements(float deltaTime, double renderX, double renderY, double renderZ)
        {
            double left = renderX + BoundsPerLine[0].X, top = renderY + BoundsPerLine[0].Y;
            ElementBounds window = capi.Render.ScissorStack.Count > 0 ? capi.Render.ScissorStack.Peek() : null;
            WikiCell hovered = null;
            foreach (WikiCell cell in Cells)
            {
                double x = left + cell.X, y = top + cell.Y;
                // Long lists are mostly scrolled out of sight
                if (window != null && (y + cell.Size < window.renderY || y > window.renderY + window.InnerHeight)) continue;

                ElementBounds clip = ElementBounds.Fixed(x / RuntimeEnv.GUIScale, y / RuntimeEnv.GUIScale, cell.Size / RuntimeEnv.GUIScale, cell.Size / RuntimeEnv.GUIScale).WithEmptyParent();
                clip.CalcWorldBounds();
                capi.Render.PushScissor(clip, true);
                Draw(cell, x + cell.Size / 2, y + cell.Size / 2);
                capi.Render.PopScissor();

                int mouseX = capi.Input.MouseX, mouseY = capi.Input.MouseY;
                bool inWindow = window == null || (mouseY >= window.renderY && mouseY <= window.renderY + window.InnerHeight);
                if (!cell.Stands && inWindow && Hits(cell, mouseX - left, mouseY - top)) hovered = cell;
            }
            if (hovered != null) RenderItemstackTooltip(hovered.Slot, capi.Input.MouseX, capi.Input.MouseY, deltaTime);
        }

        void Draw(WikiCell cell, double x, double y)
        {
            if (cell.Recipe != null)
            {
                // The game passes the ingredient's place along in this field
                cell.Slot.BackgroundIcon = cell.RecipeIndex.ToString();
                cell.Stack.Collectible.OnHandbookRecipeRender(capi, cell.Recipe, cell.Slot, x, y, 100, cell.Size);
                cell.Slot.BackgroundIcon = null;
            }
            else
            {
                capi.Render.RenderItemstackToGui(cell.Slot, x, y, 100, (float)cell.Size * 0.58f, cell.Grey ? WikiCell.GreyTint : ColorUtil.WhiteArgb, true, false, cell.ShowAmount);
            }
        }

        static bool Hits(WikiCell cell, double x, double y) => x >= cell.X && y >= cell.Y && x < cell.X + cell.Size && y < cell.Y + cell.Size;

        public override void OnMouseDown(MouseEvent args)
        {
            WikiCell hit = Cells.FindLast(cell => !cell.Stands && Hits(cell, args.X - BoundsPerLine[0].X, args.Y - BoundsPerLine[0].Y));
            if (hit == null) return;
            onClick?.Invoke(hit.Stack);
            args.Handled = true;
        }
    }

    /// <summary>A crafting recipe with everything that fits, standing still.</summary>
    public class WikiRecipeTile : WikiTile
    {
        public WikiRecipe Recipe { get; }
        readonly WikiCategories categories;
        readonly List<string> legend;

        public WikiRecipeTile(ICoreClientAPI capi, WikiRecipe recipe, WikiCategories categories, Action<ItemStack> onClick) : this(capi, recipe, categories, recipe.Legend(categories), onClick) { }

        WikiRecipeTile(ICoreClientAPI capi, WikiRecipe recipe, WikiCategories categories, List<string> legend, Action<ItemStack> onClick)
            : base(capi, WikiPainter.Width, WikiPainter.HeightOf(legend), onClick)
        {
            Recipe = recipe;
            this.categories = categories;
            this.legend = legend;
            foreach (WikiCell cell in WikiPainter.CellsOf(recipe)) Add(cell);
        }

        public override void ComposeElements(Context ctx, ImageSurface surface) =>
            WikiPainter.DrawRecipe(ctx, BoundsPerLine[0].X, BoundsPerLine[0].Y, Recipe, categories, legend);
    }

    /// <summary>Stands in for a picture that flips through several things.</summary>
    public class WikiSlotTile : WikiTile
    {
        readonly int count;
        readonly string letter, extraTooltip;

        protected override string ExtraTooltip => extraTooltip;

        public WikiSlotTile(ICoreClientAPI capi, SlideshowItemstackTextComponent original, WikiCategories categories, Action<ItemStack> onClick)
            : base(capi, original.BoundsPerLine[0].Width, original.BoundsPerLine[0].Height, onClick)
        {
            Float = original.Float;
            VerticalAlign = original.VerticalAlign;
            PaddingLeft = original.PaddingLeft;
            PaddingRight = original.PaddingRight;
            extraTooltip = original.ExtraTooltipText;

            // Fourteen cabinets that are all called just that say no more than one
            var stacks = original.Itemstacks.Where(stack => stack != null).DistinctBy(stack => stack.GetName()).OrderBy(stack => stack.GetName(), StringComparer.CurrentCulture).ToList();
            count = stacks.Count;
            if (count > WikiRecipe.MaxShown) letter = categories.For(stacks).Letter;
            foreach (WikiCell cell in WikiPainter.Cells(stacks, 0, 0, BoundsPerLine[0].Width))
            {
                cell.ShowAmount = original.ShowStackSize;
                Add(cell);
            }
        }

        public override void ComposeElements(Context ctx, ImageSurface surface) =>
            WikiPainter.DrawSlot(ctx, BoundsPerLine[0].X, BoundsPerLine[0].Y, BoundsPerLine[0].Width, count, letter);
    }

    /// <summary>Everything in a category, as rows of pictures.</summary>
    public class WikiListTile : WikiTile
    {
        const int PerRow = 11;
        const double Size = 40, Step = 43;

        public WikiListTile(ICoreClientAPI capi, List<ItemStack> stacks, Action<ItemStack> onClick, System.Func<ItemStack, bool> grey = null)
            : base(capi, GuiElement.scaled(PerRow * Step), GuiElement.scaled((stacks.Count + PerRow - 1) / PerRow * Step), onClick)
        {
            for (int i = 0; i < stacks.Count; i++)
            {
                Add(new WikiCell { X = GuiElement.scaled(i % PerRow * Step), Y = GuiElement.scaled(i / PerRow * Step), Size = GuiElement.scaled(Size), Stack = stacks[i], Grey = grey?.Invoke(stacks[i]) == true });
            }
        }
    }
}

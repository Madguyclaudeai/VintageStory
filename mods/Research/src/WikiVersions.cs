using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>One order of materials for every page, so that the same metal is always found in the same place.</summary>
    public static class MaterialOrder
    {
        /// <summary>From the first tools to the last ones. What isn't here, such as the metals of other mods, comes after it.</summary>
        static readonly string[] Materials =
        {
            "crude", "wood", "bamboo", "bone", "chert", "granite", "andesite", "basalt", "peridotite", "flint", "obsidian",
            "scrap", "ruined", "copper", "silver", "ornatesilver", "gold", "ornategold", "bismuthbronze", "tinbronze", "blackbronze", "iron", "meteoriciron", "steel"
        };

        /// <summary>Tools, their heads and other things of metal are told apart by what they are made of.</summary>
        static string MaterialOf(CollectibleObject thing) => thing.Variant["metal"] ?? thing.Variant["material"];

        static int PlaceOf(ItemStack stack)
        {
            if (MaterialOf(stack.Collectible) is not string material) return 0;
            int place = Array.IndexOf(Materials, material);
            return place < 0 ? Materials.Length : place;
        }

        /// <summary>The same for a list of what fits, if that is one of metals or stones.</summary>
        public static List<ItemStack> SortList(List<ItemStack> stacks) => stacks.All(stack => MaterialOf(stack.Collectible) != null) ? Sort(stacks).ToList() : stacks;

        /// <summary>The lowest tier first, and one order within a tier. Knives and some others have no tier, and go by the material alone.</summary>
        public static IOrderedEnumerable<ItemStack> Sort(IEnumerable<ItemStack> stacks) => stacks
            .OrderBy(stack => stack.Collectible.GetToolTier(new DummySlot(stack))).ThenBy(PlaceOf).ThenBy(stack => stack.GetName(), StringComparer.CurrentCultureIgnoreCase);
    }

    /// <summary>The numbers in which versions of a thing can differ, the most useful first.</summary>
    public static class WikiStats
    {
        static readonly (string Code, System.Func<ICoreClientAPI, ItemStack, double> Of)[] All =
        {
            ("tier", (capi, stack) => stack.Collectible.GetToolTier(new DummySlot(stack))),
            ("durability", (capi, stack) => stack.Collectible.GetMaxDurability(stack)),
            ("speed", (capi, stack) => stack.Collectible.GetMiningSpeeds(new DummySlot(stack)) is { Count: > 0 } speeds ? speeds.Values.Max() : 0),
            // Anything in the hand does a little damage
            ("attack", (capi, stack) => stack.Collectible.GetTool(new DummySlot(stack)) == null ? 0 : stack.Collectible.GetAttackPower(stack)),
            ("armor", (capi, stack) => stack.ItemAttributes?["protectionModifiers"]?["relativeProtection"].AsDouble() * 100 ?? 0),
            ("warmth", (capi, stack) => stack.ItemAttributes?["warmth"].AsDouble() ?? 0),
            ("satiety", (capi, stack) => stack.Collectible.GetNutritionProperties(capi.World, stack, null)?.Satiety ?? 0),
            ("health", (capi, stack) => stack.Collectible.GetNutritionProperties(capi.World, stack, null)?.Health ?? 0),
            ("fertility", (capi, stack) => stack.Collectible.Variant["fertility"] is string fertility && BlockEntitySoilNutrition.Fertilities.TryGetValue(fertility, out float percent) ? percent : 0),
            ("light", (capi, stack) => stack.Collectible.LightHsv[2]),
            ("melts", (capi, stack) => stack.Collectible.GetCombustibleProperties(capi.World, stack, null)?.MeltingPoint ?? 0),
            ("burns", (capi, stack) => stack.Collectible.GetCombustibleProperties(capi.World, stack, null)?.BurnTemperature ?? 0),
            ("burntime", (capi, stack) => stack.Collectible.GetCombustibleProperties(capi.World, stack, null)?.BurnDuration ?? 0),
            ("minetier", (capi, stack) => stack.Block?.RequiredMiningTier ?? 0),
            ("hardness", (capi, stack) => stack.Block?.Resistance ?? 0),
            ("stack", (capi, stack) => stack.Collectible.MaxStackSize)
        };
        public const int MaxColumns = 4;

        public static (List<string> Columns, List<WikiVersionRow> Rows) Compare(ICoreClientAPI capi, List<ItemStack> versions, IEnumerable<string> without = null)
        {
            var values = versions.Select(stack => All.Select(stat => Math.Round(stat.Of(capi, stack), 1, MidpointRounding.AwayFromZero)).ToArray()).ToList();
            var differ = Enumerable.Range(0, All.Length).Where(i => without?.Contains(All[i].Code) != true && values.Any(value => value[i] != values[0][i])).Take(MaxColumns).ToList();
            var rows = new Dictionary<string, WikiVersionRow>();
            var all = new List<WikiVersionRow>();
            // Tools with the same numbers only share a row if they are neighbours, so that the order of the materials stays
            bool tools = versions.Any(stack => stack.Collectible.Tool != null);
            string last = null;
            for (int i = 0; i < versions.Count; i++)
            {
                var texts = differ.Select(column => values[i][column] == 0 ? "-" : values[i][column].ToString(GlobalConstants.DefaultCultureInfo)).ToArray();
                string key = string.Join("|", texts);
                if (!rows.TryGetValue(key, out WikiVersionRow row) || tools && key != last) all.Add(row = rows[key] = new WikiVersionRow { Values = texts });
                last = key;
                row.Versions.Add(versions[i]);
            }
            return (differ.Select(column => All[column].Code).ToList(), all);
        }
    }

    /// <summary>Versions of a thing with the same numbers.</summary>
    public class WikiVersionRow
    {
        public string[] Values;
        public List<ItemStack> Versions = new();
    }

    /// <summary>All versions of a thing with the numbers in which they differ. The one the page is about is framed.</summary>
    public class WikiVersionsTile : WikiTile
    {
        const double Width = 480, LeastColumn = 66, ColumnGap = 12, Size = 32, Step = 35, RowGap = 5, HeaderHeight = 20;
        readonly List<string> columns;
        readonly List<(WikiVersionRow Row, double Y, double Height, string Name)> lines = new();
        readonly List<WikiCell> shown;
        static readonly TextDrawUtil Text = new();
        static CairoFont Font => CairoFont.WhiteDetailText();
        static double S(double value) => GuiElement.scaled(value);

        /// <summary>Where each column ends. A column is as wide as its heading, which depends on the player's font.</summary>
        readonly List<double> ends = new();
        double NamesWidth { get; }
        static string Heading(string column) => Lang.Get("research:stat-" + column);

        public WikiVersionsTile(ICoreClientAPI capi, List<string> columns, List<WikiVersionRow> rows, ItemStack shown, Action<ItemStack> onClick) : base(capi, S(Width), 0, onClick)
        {
            this.columns = columns;
            var widths = columns.Select(column => Math.Max(LeastColumn, Font.GetTextExtents(Heading(column)).XAdvance / RuntimeEnv.GUIScale + ColumnGap)).ToList();
            NamesWidth = Width - widths.Sum();
            foreach (double width in widths) ends.Add((ends.Count == 0 ? NamesWidth : ends[^1]) + width);
            string code = WikiRecipe.KeyOf(shown);
            int perRow = Math.Max(1, (int)(NamesWidth / Step));
            double y = columns.Count > 0 ? HeaderHeight : 0;
            foreach (WikiVersionRow row in rows)
            {
                // Things that share a name look much the same, so one of them will do
                var pictures = row.Versions.GroupBy(stack => stack.GetName()).Select(same => same.FirstOrDefault(stack => WikiRecipe.KeyOf(stack) == code) ?? same.First()).ToList();
                for (int i = 0; i < pictures.Count; i++) Add(new WikiCell { X = S(i % perRow * Step), Y = S(y + i / perRow * Step), Size = S(Size), Stack = pictures[i] });
                string name = pictures.Count == 1 ? pictures[0].GetName() : null;
                double height = (pictures.Count + perRow - 1) / perRow * Step;
                if (name != null) height = Math.Max(height, Text.GetMultilineTextHeight(Font, name, S(NamesWidth - Step - 6)) / RuntimeEnv.GUIScale);
                lines.Add((row, y, height, name));
                y += height + RowGap;
            }
            BoundsPerLine[0].Height = S(y);
            this.shown = Cells.Where(cell => WikiRecipe.KeyOf(cell.Stack) == code).ToList();
        }

        /// <summary>How many versions are framed, which should be one.</summary>
        public int Framed => shown.Count;
        public int Pictures => Cells.Count;
        public IReadOnlyList<string> Columns => columns;

        public override void ComposeElements(Context ctx, ImageSurface surface)
        {
            double left = BoundsPerLine[0].X, top = BoundsPerLine[0].Y;
            CairoFont header = Font.WithColor(new[] { 0.93, 0.74, 0.4, 1 }).WithOrientation(EnumTextOrientation.Right);
            for (int i = 0; i < columns.Count; i++) Write(ctx, header, Heading(columns[i]), left, top, i);
            foreach (var (row, y, height, name) in lines)
            {
                bool about = shown.Any(cell => cell.Y >= S(y) - 1 && cell.Y < S(y + height));
                if (columns.Count > 0)
                {
                    if (Ink.On) ctx.SetSourceRGBA(0.35, 0.22, 0.1, about ? 0.24 : 0.08); else ctx.SetSourceRGBA(1, 1, 1, about ? 0.16 : 0.05);
                    ctx.Rectangle(left, top + S(y - 1), S(Width), S(height));
                    ctx.Fill();
                }
                double middle = top + S(y) + (S(Math.Min(height, Step)) - Font.GetFontExtents().Height) / 2;
                if (name != null)
                {
                    double tall = Text.GetMultilineTextHeight(Font, name, S(NamesWidth - Step - 6));
                    Text.AutobreakAndDrawMultilineTextAt(ctx, Font, name, left + S(Step + 4), top + S(y) + Math.Max(0, (S(height) - tall) / 2), S(NamesWidth - Step - 6));
                }
                for (int i = 0; i < columns.Count; i++) Write(ctx, Font.WithOrientation(EnumTextOrientation.Right), row.Values[i], left, middle, i);
            }
            Ink.Set(ctx, 0.93, 0.74, 0.4, 1);
            ctx.LineWidth = S(2);
            foreach (WikiCell cell in shown)
            {
                ctx.Rectangle(left + cell.X, top + cell.Y, cell.Size, cell.Size);
                ctx.Stroke();
            }
        }

        void Write(Context ctx, CairoFont font, string text, double left, double y, int column)
        {
            font.SetupContext(ctx);
            double width = ctx.TextExtents(text).XAdvance;
            Text.DrawTextLine(ctx, font, text, left + S(ends[column] - 5) - width, y);
        }
    }
}

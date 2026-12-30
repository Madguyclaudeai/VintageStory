using System;
using System.Runtime.CompilerServices;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace Research
{
    /// <summary>
    /// A button in the title bar: in the book it takes the page out into the window it has without this mod, and on that window it puts it back.
    /// It is drawn onto the game's own title bar, so windows of other mods get it without doing anything for it.
    /// </summary>
    public static class WindowButton
    {
        /// <summary>What the game's own two icons take at the right end of the bar.</summary>
        const double Icons = 58, Height = 21, Narrow = 24;

        class Drawn
        {
            public LoadedTexture Text, Lit, Tip;
            public bool Out, Short;
            public float Scale;
        }
        static readonly ConditionalWeakTable<GuiElementDialogTitleBar, Drawn> drawn = new();
        static readonly AccessTools.FieldRef<GuiElementDialogTitleBar, GuiComposer> Composer = AccessTools.FieldRefAccess<GuiElementDialogTitleBar, GuiComposer>("baseComposer");

        static (bool Out, Action Click)? ActionOf(GuiElementDialogTitleBar bar) => ResearchClient.Current?.WindowAction(Composer(bar));

        /// <summary>The place of the button in pixels of the screen.</summary>
        static (double X, double Y, double Width, double Height) PlaceOf(GuiElementDialogTitleBar bar, double width) =>
            (bar.Bounds.absX + bar.Bounds.OuterWidth - GuiElement.scaled(Icons) - width, bar.Bounds.absY + GuiElement.scaled(4), width, GuiElement.scaled(Height));

        static double WidthOf(string label) => GuiElement.scaled(16) + CairoFont.WhiteDetailText().GetTextExtents(label).Width;

        static string LabelOf(bool outwards) => Lang.Get(outwards ? "research:window-out" : "research:window-back");

        /// <summary>Whether title and label don't fit next to each other. Then there is only an arrow.</summary>
        static bool IsShort(GuiElementDialogTitleBar bar, string label) =>
            bar.Bounds.OuterWidth < GuiElement.scaled(Icons + GuiStyle.ElementToDialogPadding + 14) + CairoFont.WhiteSmallText().GetTextExtents(bar.GetText() ?? "").Width + WidthOf(label);

        static Drawn Get(ICoreClientAPI capi, GuiElementDialogTitleBar bar, bool outwards)
        {
            if (drawn.TryGetValue(bar, out Drawn now) && now.Out == outwards && now.Scale == RuntimeEnv.GUIScale) return now;
            now?.Text.Dispose();
            now?.Lit.Dispose();
            now?.Tip.Dispose();
            string label = LabelOf(outwards);
            now = new Drawn { Out = outwards, Scale = RuntimeEnv.GUIScale, Short = IsShort(bar, label) };
            now.Tip = Draw(capi, label, outwards, true, false);
            now.Text = Draw(capi, now.Short ? null : label, outwards, false, now.Short);
            now.Lit = Draw(capi, now.Short ? null : label, outwards, true, now.Short);
            drawn.AddOrUpdate(bar, now);
            return now;
        }

        static LoadedTexture Draw(ICoreClientAPI capi, string label, bool outwards, bool lit, bool arrow)
        {
            double width = arrow ? GuiElement.scaled(Narrow) : WidthOf(label), height = GuiElement.scaled(Height);
            using var surface = new ImageSurface(Format.Argb32, (int)Math.Ceiling(width), (int)Math.Ceiling(height));
            using var ctx = new Context(surface);
            GuiElement.RoundRectangle(ctx, 0.5, 0.5, surface.Width - 1, surface.Height - 1, GuiElement.scaled(2));
            ctx.SetSourceRGBA(lit ? 0.42 : 0.2, lit ? 0.3 : 0.14, lit ? 0.18 : 0.1, 0.95);
            ctx.FillPreserve();
            ctx.SetSourceRGBA(0.75, 0.6, 0.42, 0.6);
            ctx.LineWidth = 1;
            ctx.Stroke();
            if (arrow)
            {
                // Out to the upper right, back to the lower left
                double a = width * 0.3, b = width * 0.7, top = height / 2 - (b - a) / 2, low = height / 2 + (b - a) / 2, head = (b - a) * 0.6;
                ctx.SetSourceRGBA(GuiStyle.DialogDefaultTextColor);
                ctx.LineWidth = GuiElement.scaled(2);
                ctx.MoveTo(a, low);
                ctx.LineTo(b, top);
                if (outwards) { ctx.MoveTo(b - head, top); ctx.LineTo(b, top); ctx.LineTo(b, top + head); }
                else { ctx.MoveTo(a + head, low); ctx.LineTo(a, low); ctx.LineTo(a, low - head); }
                ctx.Stroke();
            }
            else
            {
                CairoFont font = CairoFont.WhiteDetailText();
                font.SetupContext(ctx);
                FontExtents size = font.GetFontExtents();
                ctx.MoveTo(GuiElement.scaled(8), (height - size.Height) / 2 + size.Ascent);
                ctx.ShowText(label);
            }
            var texture = new LoadedTexture(capi);
            capi.Gui.LoadOrUpdateCairoTexture(surface, false, ref texture);
            return texture;
        }

        static bool IsOn(GuiElementDialogTitleBar bar, double width, double x, double y)
        {
            var at = PlaceOf(bar, width);
            return x >= at.X && x <= at.X + at.Width && y >= at.Y && y <= at.Y + at.Height;
        }

        [HarmonyPatch(typeof(GuiElementDialogTitleBar), nameof(GuiElementDialogTitleBar.RenderInteractiveElements))]
        static class RenderPatch
        {
            static void Prefix(GuiElementDialogTitleBar __instance, ICoreClientAPI ___api)
            {
                if (ActionOf(__instance) is not var (outwards, _)) return;
                Drawn button = Get(___api, __instance, outwards);
                var at = PlaceOf(__instance, button.Text.Width);
                bool hovered = IsOn(__instance, button.Text.Width, ___api.Input.MouseX, ___api.Input.MouseY);
                LoadedTexture shown = hovered ? button.Lit : button.Text;
                ___api.Render.Render2DTexturePremultipliedAlpha(shown.TextureId, (int)at.X, (int)at.Y, shown.Width, shown.Height, 200);
                if (hovered && button.Short) ___api.Render.Render2DTexturePremultipliedAlpha(button.Tip.TextureId, (int)(at.X + at.Width - button.Tip.Width), (int)(at.Y + at.Height + 4), button.Tip.Width, button.Tip.Height, 200);
            }
        }

        [HarmonyPatch(typeof(GuiElementDialogTitleBar), nameof(GuiElementDialogTitleBar.OnMouseUpOnElement))]
        static class ClickPatch
        {
            static bool Prefix(GuiElementDialogTitleBar __instance, ICoreClientAPI ___api, MouseEvent args)
            {
                if (args.Button != EnumMouseButton.Left || ActionOf(__instance) is not var (outwards, click)) return true;
                string label = LabelOf(outwards);
                if (!IsOn(__instance, IsShort(__instance, label) ? GuiElement.scaled(Narrow) : WidthOf(label), args.X, args.Y)) return true;
                args.Handled = true;
                // Not from within the click, which the window is still working through
                ___api.Event.EnqueueMainThreadTask(click, "journalwindow");
                return false;
            }
        }

        [HarmonyPatch(typeof(GuiElementDialogTitleBar), nameof(GuiElementDialogTitleBar.Dispose))]
        static class DisposePatch
        {
            static void Postfix(GuiElementDialogTitleBar __instance)
            {
                if (!drawn.TryGetValue(__instance, out Drawn old)) return;
                old.Text.Dispose();
                old.Lit.Dispose();
                old.Tip.Dispose();
                drawn.Remove(__instance);
            }
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// The world map across both pages of the book. It is the game's own map window with its own map, so layers, waypoints and what other mods add to them work as ever.
    /// Only where things are is different: the switches for the layers are on the lower edge of the cover, because the journal's tabs are where they used to be.
    /// The small map in the corner is the same window of the game in another form, and is left alone.
    /// </summary>
    public class MapPage
    {
        public const string Category = "research-map", Name = "research-mappage", LayerKey = "maplayer-";
        const string Extra = "worldmap-layer-";
        /// <summary>What layers put to the right of the map, such as the list of ores to show.</summary>
        const double Beside = 215;

        readonly ICoreClientAPI capi;
        readonly GuiDialogWorldMap dialog;
        readonly List<GuiComposer> old = new();
        GuiComposer gui;

        public System.Func<GuiTab[]> Tabs;
        public Action<string> TabClicked;
        public Action Close;

        public MapPage(ICoreClientAPI capi, GuiDialogWorldMap dialog)
        {
            this.capi = capi;
            this.dialog = dialog;
        }

        public bool IsFor(GuiDialogWorldMap other) => dialog == other;
        /// <summary>The map is in the book right now, and not in the corner.</summary>
        public bool IsShown => gui != null && dialog.IsOpened() && dialog.DialogType == EnumDialogType.Dialog && dialog.SingleComposer == gui;

        /// <summary>The map as large as the player has it set in the game, or as the screen has room for.</summary>
        public static JournalFrame FrameFor(ICoreClientAPI capi, double width, double height)
        {
            double screenWidth = capi.Render.FrameWidth / RuntimeEnv.GUIScale, screenHeight = capi.Render.FrameHeight / RuntimeEnv.GUIScale;
            width = Math.Min(width, screenWidth - JournalFrame.TabsWidth - 20 - 2 * JournalFrame.LeftX);
            double page = (Math.Max(400, width) - JournalFrame.Spine) / 2;
            return new(page, GameMath.Clamp(height, 300, Math.Max(300, screenHeight - JournalFrame.WindowTop - 8 - new JournalFrame(0, 0).Total)), page - JournalFrame.Gap - JournalFrame.Bar);
        }

        T Get<T>(string field) => (T)AccessTools.Field(typeof(GuiDialogWorldMap), field).GetValue(dialog);
        void Set(string field, object value) => AccessTools.Field(typeof(GuiDialogWorldMap), field).SetValue(dialog, value);
        void Call(string method, params object[] arguments) => AccessTools.Method(typeof(GuiDialogWorldMap), method).Invoke(dialog, arguments);

        /// <summary>The same steps as in the game's own layout.</summary>
        public GuiComposer Compose()
        {
            // The game leaves these behind. One that is still shown has to stay for now.
            if (gui != null) old.Add(gui);
            foreach (GuiComposer one in old.Where(one => one != dialog.SingleComposer).ToList())
            {
                old.Remove(one);
                one.Dispose();
            }

            JournalFrame frame = FrameFor(capi, Get<int>("mapWidth"), Get<int>("mapHeight"));
            double screen = capi.Render.FrameWidth / RuntimeEnv.GUIScale, width = frame.End - JournalFrame.LeftX;
            // In the middle, unless that leaves no room beside it
            double x = Math.Max(JournalFrame.TabsWidth + 10, Math.Min((screen - frame.Width + JournalFrame.TabsWidth) / 2, screen - frame.Width - Beside));
            ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.LeftFixed).WithFixedPosition(x, JournalFrame.WindowTop);
            ElementBounds area = ElementBounds.Fixed(JournalFrame.LeftX, JournalFrame.Top, width, frame.Height), map = ElementBounds.Fixed(0, 0, width, frame.Height);

            var names = Get<List<string>>("tabnames");
            var layers = capi.ModLoader.GetModSystem<WorldMapManager>().MapLayers;
            var switches = names.Select((name, i) => new GuiTab { Name = Lang.Get("maplayer-" + name), DataInt = i, Active = layers.FirstOrDefault(layer => layer.LayerGroupCode == name)?.Active ?? true }).ToList();
            Set("tabs", switches);

            var tabs = Tabs?.Invoke() ?? Array.Empty<GuiTab>();
            GuiComposer now = capi.Gui.CreateCompo(Name, window)
                .AddBook(frame)
                .AddDialogTitleBar(Lang.Get("research:journal-title"), () => Close?.Invoke())
                .AddIf(tabs.Length > 0)
                    .AddVerticalTabs(tabs, ElementBounds.Fixed(-JournalFrame.TabsWidth, JournalFrame.PagesTop, JournalFrame.TabsWidth, frame.Height), (_, tab) => { if (((HandbookTab)tab).CategoryCode != Category) TabClicked?.Invoke(((HandbookTab)tab).CategoryCode); }, "journaltabs")
                .EndIf()
                .AddStaticCustomDraw(area.FlatCopy(), (ctx, _, at) =>
                {
                    ctx.SetSourceRGBA(0.2, 0.125, 0.07, 0.75);
                    ctx.LineWidth = GuiElement.scaled(2);
                    ctx.Rectangle(at.drawX - 1, at.drawY - 1, at.InnerWidth + 2, at.InnerHeight + 2);
                    ctx.Stroke();
                });
            AddSwitches(now, switches, names, frame);
            now.BeginChildElements(area)
                    .AddHoverText("", CairoFont.WhiteDetailText(), 350, map.FlatCopy(), "hoverText")
                    .AddInteractiveElement(new GuiElementMap(layers, capi, dialog, map, false), "mapElem")
                .EndChildElements()
                .Compose();
            if (tabs.Length > 0) now.GetVerticalTab("journaltabs").SetValue(Math.Max(0, Array.FindIndex(tabs, tab => ((HandbookTab)tab).CategoryCode == Category)), false);

            now.OnComposed += (Action)AccessTools.Method(typeof(GuiDialogWorldMap), "OnRecomposed").CreateDelegate(typeof(Action), dialog);
            var element = (GuiElementMap)now.GetElement("mapElem");
            element.viewChanged = Get<OnViewChangedDelegate>("viewChanged");
            element.viewChangedSync = Get<OnViewChangedSyncDelegate>("viewChangedSync");
            element.ZoomAdd(1, 0.5f, 0.5f);
            now.GetHoverText("hoverText").SetAutoWidth(true);

            foreach (MapLayer layer in layers) layer.ComposeDialogExtras(dialog, now);
            foreach (GuiComposer extra in Extras(dialog))
            {
                CharacterPage.Keep(capi, extra);
                // Where there is no room beside the book, it lies on the map, below the title
                double low = now.Bounds.absY + GuiElement.scaled(JournalFrame.Top + 5);
                if (extra.Bounds.absX < now.Bounds.absX + now.Bounds.OuterWidth && extra.Bounds.absY < low) CharacterPage.Move(extra.Bounds, (extra.Bounds.absX - 5) / RuntimeEnv.GUIScale, low / RuntimeEnv.GUIScale);
            }
            gui = now;
            Call("updateMaplayerExtrasState");
            return now;
        }

        /// <summary>What the layers put beside the map.</summary>
        static List<GuiComposer> Extras(GuiDialogWorldMap dialog) => dialog.Composers.Where(entry => entry.Key.StartsWith(Extra) && entry.Value != null).Select(entry => entry.Value).ToList();

        /// <summary>What comes last is drawn on top. The game doesn't care, because there they never lie on the map.</summary>
        public void Order()
        {
            foreach (var (key, extra) in dialog.Composers.Where(entry => entry.Key.StartsWith(Extra)).ToList())
            {
                dialog.Composers.Remove(key);
                dialog.Composers[key] = extra;
            }
        }

        /// <summary>One switch for each kind of layer, in a row. With many of them they get narrower.</summary>
        void AddSwitches(GuiComposer now, List<GuiTab> switches, List<string> names, JournalFrame frame)
        {
            if (switches.Count == 0) return;
            CairoFont font = CairoFont.WhiteDetailText();
            var widths = switches.Select(one => font.GetTextExtents(one.Name).Width / RuntimeEnv.GUIScale + 26).ToList();
            double gap = 8, room = frame.End - JournalFrame.LeftX - gap * (switches.Count - 1), narrower = Math.Min(1, room / widths.Sum()), left = JournalFrame.LeftX;
            for (int i = 0; i < switches.Count; i++)
            {
                GuiTab one = switches[i];
                double width = Math.Floor(widths[i] * narrower);
                now.AddInteractiveElement(new Switch(capi, one.Name, font.Clone(), on =>
                {
                    one.Active = on;
                    Call("OnTabClicked", one.DataInt, one);
                }, ElementBounds.Fixed(left, frame.Under, width, 24)) { On = one.Active }, LayerKey + names[i]);
                left += width + gap;
            }
        }

        /// <summary>A button that stays down while its layer is shown. The game's own ones look nearly the same up or down on the cover.</summary>
        class Switch : GuiElementToggleButton
        {
            LoadedTexture mark;
            public Switch(ICoreClientAPI capi, string text, CairoFont font, Action<bool> toggled, ElementBounds bounds) : base(capi, "", text, font, toggled, bounds, true) => mark = new LoadedTexture(capi);

            public override void ComposeElements(Cairo.Context ctx, Cairo.ImageSurface surface)
            {
                base.ComposeElements(ctx, surface);
                using var shade = new Cairo.ImageSurface(Cairo.Format.Argb32, (int)Bounds.OuterWidth, (int)Bounds.OuterHeight);
                using Cairo.Context own = genContext(shade);
                own.SetSourceRGBA(0.12, 0.07, 0.04, 0.62);
                own.Paint();
                generateTexture(shade, ref mark);
            }

            public override void RenderInteractiveElements(float deltaTime)
            {
                base.RenderInteractiveElements(deltaTime);
                if (!On) api.Render.Render2DTexturePremultipliedAlpha(mark.TextureId, Bounds);
            }

            public override void Dispose()
            {
                base.Dispose();
                mark.Dispose();
            }
        }

        static MapPage Of(GuiDialogWorldMap dialog) => ResearchClient.Current?.MapInBook is MapPage page && page.IsFor(dialog) && page.IsShown ? page : null;

        [HarmonyPatch(typeof(GuiDialogWorldMap), "ComposeDialog")]
        static class LayoutPatch
        {
            static bool Prefix(GuiDialogWorldMap __instance, EnumDialogType dlgType, ref GuiComposer __result)
            {
                if (dlgType != EnumDialogType.Dialog || ResearchClient.Current?.ComposeMap(__instance) is not GuiComposer page) return true;
                __result = page;
                return false;
            }
        }

        /// <summary>The game opens the small map in the corner in place of the large one, which doesn't count as closing the window.</summary>
        [HarmonyPatch]
        static class ShownPatch
        {
            static IEnumerable<MethodBase> TargetMethods() => new[] { nameof(GuiDialogWorldMap.OnGuiOpened), nameof(GuiDialogWorldMap.OnGuiClosed) }.Select(name => (MethodBase)AccessTools.Method(typeof(GuiDialogWorldMap), name));
            static void Postfix(GuiDialogWorldMap __instance, MethodBase __originalMethod) => ResearchClient.Current?.MapTurned(__instance, __originalMethod.Name == nameof(GuiDialogWorldMap.OnGuiOpened));
        }

        /// <summary>The game keeps the map behind all other windows. As a window beside the book it comes to the front when it is clicked, like the others.</summary>
        [HarmonyPatch(typeof(GuiDialogWorldMap), nameof(GuiDialogWorldMap.DrawOrder), MethodType.Getter)]
        static class OrderPatch
        {
            static void Postfix(GuiDialogWorldMap __instance, ref double __result)
            {
                if (__instance.DialogType == EnumDialogType.Dialog && ResearchClient.Current?.IsPopped(Category) == true) __result = 0.2;
            }
        }

        /// <summary>The game takes the map to begin right below the title.</summary>
        [HarmonyPatch(typeof(GuiDialogWorldMap), "loadWorldPos")]
        static class PositionPatch
        {
            static bool Prefix(GuiDialogWorldMap __instance, ICoreClientAPI ___capi, double mouseX, double mouseY, ref Vec3d worldPos)
            {
                if (Of(__instance) == null || __instance.SingleComposer.GetElement("mapElem") is not GuiElementMap map) return true;
                map.TranslateViewPosToWorldPos(new Vec2f((float)(mouseX - map.Bounds.absX), (float)(mouseY - map.Bounds.absY)), ref worldPos);
                // As the game does since 1.23: no height where the land isn't loaded
                worldPos.Y = ___capi.World.BlockAccessor.GetMapChunkAtBlockPos(worldPos.AsBlockPos) == null ? -1 : worldPos.Y + 1;
                return false;
            }
        }

        /// <summary>What lies on top gets a click first.</summary>
        [HarmonyPatch(typeof(GuiDialogWorldMap), nameof(GuiDialogWorldMap.OnMouseDown))]
        static class PressPatch
        {
            static bool Prefix(GuiDialogWorldMap __instance, MouseEvent args)
            {
                if (args.Handled || Of(__instance) == null) return true;
                foreach (GuiComposer extra in Extras(__instance).Where(extra => extra.Enabled))
                {
                    extra.OnMouseDown(args);
                    if (extra.Enabled && extra.Bounds.PointInside(args.X, args.Y)) args.Handled = true;
                    if (args.Handled) return false;
                }
                return true;
            }
        }

        /// <summary>And the mouse wheel, such as for a long list of ores.</summary>
        [HarmonyPatch(typeof(GuiElementMap), nameof(GuiElementMap.OnMouseWheel))]
        static class WheelPatch
        {
            static bool Prefix(GuiDialogWorldMap ___worldmapdlg, MouseWheelEventArgs args)
            {
                if (Of(___worldmapdlg) == null) return true;
                foreach (GuiComposer extra in Extras(___worldmapdlg).Where(extra => extra.Enabled))
                {
                    extra.OnMouseWheel(args);
                    if (args.IsHandled) return false;
                }
                return true;
            }
        }

        /// <summary>A right click adds a waypoint, but not on the cover or the tabs.</summary>
        [HarmonyPatch(typeof(GuiDialogWorldMap), nameof(GuiDialogWorldMap.OnMouseUp))]
        static class ClickPatch
        {
            static bool Prefix(GuiDialogWorldMap __instance, MouseEvent args) => args.Button != EnumMouseButton.Right || Of(__instance) == null || __instance.SingleComposer.GetElement("mapElem")?.Bounds.PointInside(args.X, args.Y) != false;
        }
    }
}

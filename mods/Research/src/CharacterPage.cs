using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Cairo;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// The character window on the right page of the book, across from the bags, so that things can be put on right from there.
    /// It is the game's own window, with its own slots, tabs and numbers, and those that other mods add to it. Only where they are and what is behind them is different.
    /// </summary>
    public class CharacterPage
    {
        public const string Category = "research-character";
        const string Main = "playercharacter", Environment = "environment", Stats = "playerstats";
        /// <summary>As much room as it takes. On a screen with less, the game's own window is used.</summary>
        const double Needed = 545, PageWide = JournalFrame.PageWidth + JournalFrame.Gap + JournalFrame.Bar;
        const double TabsHeight = 25, SlotsTop = 8, SlotsWidth = 385, SlotsHeight = 330, StatsTop = 300, SecondColumn = 245, EnvironmentTop = 452;

        static readonly AccessTools.FieldRef<GuiComposer, Dictionary<string, GuiElement>> Statics = AccessTools.FieldRefAccess<GuiComposer, Dictionary<string, GuiElement>>("staticElements"), Interactives = AccessTools.FieldRefAccess<GuiComposer, Dictionary<string, GuiElement>>("interactiveElements");

        /// <summary>The window that is being laid out in the book right now, if any.</summary>
        static string laying;

        readonly ICoreClientAPI capi;
        readonly GuiDialogCharacterBase dialog;
        /// <summary>Where the right page begins, without the scale of the interface.</summary>
        readonly System.Func<(double X, double Y)> page;
        (double X, double Y) at;

        public CharacterPage(ICoreClientAPI capi, GuiDialogCharacterBase dialog, System.Func<(double X, double Y)> page)
        {
            this.capi = capi;
            this.dialog = dialog;
            this.page = page;
        }

        public static bool Fits(ICoreClientAPI capi) => JournalFrame.For(capi).Height >= Needed;

        T Get<T>(string field) => (T)AccessTools.Field(dialog.GetType(), field).GetValue(dialog);

        /// <summary>The same steps as in the game's own layout.</summary>
        public void Compose()
        {
            AccessTools.Field(dialog.GetType(), "characterInv").SetValue(dialog, capi.World.Player?.InventoryManager.GetOwnInventory(GlobalConstants.characterInvClassName));
            int current = Get<int>("curTab");
            string code = capi.World.Player?.Entity?.WatchedAttributes.GetString("characterClass"), name = capi.World.Player?.PlayerName ?? "";
            if (Lang.HasTranslation("characterclass-" + code)) name = Lang.Get("characterdialog-title-nameandclass", name, Lang.Get("characterclass-" + code));
            CairoFont font = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);
            at = page();
            dialog.ClearComposers();

            GuiComposer gui = capi.Gui.CreateCompo(Main, ElementBounds.Fixed(at.X, at.Y, PageWide, JournalFrame.For(capi).Height));
            dialog.Composers[Main] = gui;
            gui.AddHorizontalTabs(dialog.Tabs.ToArray(), ElementBounds.Fixed(0, 0, PageWide, TabsHeight), tab => AccessTools.Method(dialog.GetType(), "OnTabClicked").Invoke(dialog, new object[] { tab }), font, font.Clone(), "tabs")
                // With many tabs there is no room for it
                .AddIf(dialog.Tabs.Count < 4)
                    .AddStaticText(name, CairoFont.WhiteSmallText(), EnumTextOrientation.Right, ElementBounds.Fixed(PageWide - 300, 3, 300, TabsHeight))
                .EndIf()
                .BeginChildElements(ElementBounds.Fixed(0, SlotsTop, SlotsWidth, SlotsHeight));
            gui.GetHorizontalTabs("tabs").activeElement = current;
            dialog.RenderTabHandlers[current](gui);
            gui.EndChildElements();
            WriteInInk(gui);
            gui.Compose();
            // What tabs of other mods go by
            var inner = Get<Vintagestory.API.MathTools.Size2d>("mainTabInnerSize");
            (inner.Width, inner.Height) = (SlotsWidth, SlotsHeight);

            (AccessTools.Field(dialog.GetType(), "ComposeExtraGuis").GetValue(dialog) as Action)?.Invoke();
            // Windows that other mods put beside it would now be beyond the edge of the screen
            foreach (var (key, other) in dialog.Composers) if (key is not (Main or Environment or Stats)) Keep(capi, other);
        }

        /// <summary>Moves a window back onto the screen.</summary>
        public static void Keep(ICoreClientAPI capi, GuiComposer other)
        {
            ElementBounds bounds = other.Bounds;
            double x = Math.Clamp(bounds.absX, 0, Math.Max(0, capi.Render.FrameWidth - bounds.OuterWidth)), y = Math.Clamp(bounds.absY, 0, Math.Max(0, capi.Render.FrameHeight - bounds.OuterHeight));
            if (Math.Abs(x - bounds.absX) < 1 && Math.Abs(y - bounds.absY) < 1) return;
            Move(bounds, x / RuntimeEnv.GUIScale, y / RuntimeEnv.GUIScale);
        }

        public static void Move(ElementBounds bounds, double x, double y)
        {
            Put(bounds, x, y);
            Recalculate(bounds);
        }

        static void Put(ElementBounds bounds, double x, double y)
        {
            bounds.Alignment = EnumDialogArea.None;
            (bounds.fixedOffsetX, bounds.fixedOffsetY, bounds.fixedX, bounds.fixedY) = (0, 0, x, y);
        }

        static void Recalculate(ElementBounds bounds)
        {
            bounds.MarkDirtyRecursive();
            bounds.CalcWorldBounds();
        }

        /// <summary>Goes along when the book is moved.</summary>
        public void Follow()
        {
            var now = page();
            double x = now.X - at.X, y = now.Y - at.Y;
            if (Math.Abs(x) < 0.5 && Math.Abs(y) < 0.5) return;
            at = now;
            foreach (string key in new[] { Main, Environment, Stats })
            {
                if (dialog.Composers[key] is not GuiComposer gui) continue;
                (gui.Bounds.fixedX, gui.Bounds.fixedY) = (gui.Bounds.fixedX + x, gui.Bounds.fixedY + y);
                Recalculate(gui.Bounds);
            }
        }

        /// <summary>Plain text and numbers get dark letters. What has a dark ground of its own stays as it is.</summary>
        public static void WriteInInk(GuiComposer gui)
        {
            foreach (GuiElement element in Statics(gui).Values)
            {
                if (element is GuiElementRichtext rich) Ink.Write(rich);
                else if (element is GuiElementStaticText or GuiElementDynamicText && element is GuiElementTextBase { Font.Color: not null } text) text.Font = text.Font.Clone().WithColor(Ink.Of(text.Font.Color));
            }
        }

        /// <summary>One of the windows the game puts beside the character. It loses its frame and title, and goes to its place on the page.</summary>
        void Embed(GuiComposer gui)
        {
            foreach (var elements in new[] { Statics(gui), Interactives(gui) })
            {
                foreach (string key in elements.Where(entry => entry.Value is GuiElementDialogBackground or GuiElementDialogTitleBar).Select(entry => entry.Key).ToList()) elements.Remove(key);
            }
            var all = Statics(gui);
            if (laying == Stats)
            {
                // What comes after the food goes beside it
                var physical = gui.GetStatbar("dairyBar") == null ? new() : all.SkipWhile(entry => entry.Key != "dairyBar").Skip(1).Select(entry => entry.Value.Bounds).Distinct().ToList();
                if (physical.Count > 0)
                {
                    double up = physical[0].fixedY + physical[0].fixedOffsetY - 25;
                    foreach (ElementBounds bounds in physical) (bounds.fixedX, bounds.fixedY) = (bounds.fixedX + SecondColumn, bounds.fixedY - up);
                }
                foreach (ElementBounds bounds in new[] { gui.Bounds, gui.Bounds.ChildBounds.FirstOrDefault() })
                {
                    if (bounds == null) continue;
                    bounds.BothSizing = ElementSizing.Fixed;
                    (bounds.fixedWidth, bounds.fixedHeight) = (PageWide, JournalFrame.For(gui.Api).Height - StatsTop - 2 * bounds.fixedPaddingY);
                }
                Put(gui.Bounds, at.X - GuiStyle.ElementToDialogPadding, at.Y + StatsTop);
            }
            else
            {
                if (all.TryGetValue("dyntext", out GuiElement words))
                {
                    words.Bounds.fixedWidth = SecondColumn - 15;
                    // The same size as the numbers, so that lines of other mods have room too
                    if (words is GuiElementDynamicText text) text.Font = CairoFont.WhiteDetailText().WithLineHeightMultiplier(1.1);
                }
                CairoFont font = CairoFont.WhiteSmallText().WithWeight(FontWeight.Bold);
                ElementBounds title = ElementBounds.Fixed(GuiStyle.ElementToDialogPadding, GuiStyle.ElementToDialogPadding + 2, 200, 22);
                gui.Bounds.WithChild(title);
                all["research-title"] = new GuiElementStaticText(gui.Api, Lang.Get("Environment"), EnumTextOrientation.Left, title, font);
                Put(gui.Bounds, at.X - GuiStyle.ElementToDialogPadding, at.Y + EnvironmentTop);
            }
            WriteInInk(gui);
        }

        static CharacterPage Of(ICoreClientAPI capi) => ResearchSystem.Of(capi)?.Client?.CharacterInBook;

        /// <summary>The game lays out its character window here.</summary>
        [HarmonyPatch]
        static class LayoutPatch
        {
            const string Dialog = "Vintagestory.Client.NoObf.GuiDialogCharacter";
            static bool Prepare() => TargetMethod() != null;
            static MethodBase TargetMethod() => AccessTools.TypeByName(Dialog) is Type type ? AccessTools.Method(type, "ComposeGuis") : null;
            static bool Prefix(GuiDialogCharacterBase __instance, ICoreClientAPI ___capi) => ResearchSystem.Of(___capi)?.Client?.ComposeCharacter(__instance) != true;
        }

        /// <summary>The windows for the surroundings and for the player's numbers are made by a part of the game of their own.</summary>
        [HarmonyPatch(typeof(CharacterExtraDialogs))]
        static class ExtraPatch
        {
            static IEnumerable<MethodBase> TargetMethods() => new[] { nameof(CharacterExtraDialogs.ComposeEnvGui), nameof(CharacterExtraDialogs.ComposeStatsGui) }.Select(name => AccessTools.Method(typeof(CharacterExtraDialogs), name));
            static void Prefix(ICoreClientAPI ___capi, MethodBase __originalMethod)
            {
                if (Of(___capi) != null) laying = __originalMethod.Name == nameof(CharacterExtraDialogs.ComposeEnvGui) ? Environment : Stats;
            }
            static void Finalizer() => laying = null;
        }

        [HarmonyPatch(typeof(GuiComposer), nameof(GuiComposer.Compose))]
        static class ComposePatch
        {
            static void Prefix(GuiComposer __instance)
            {
                if (laying != null && !__instance.Composed) Of(__instance.Api)?.Embed(__instance);
            }
        }

        /// <summary>The bags are drawn with the book, so the character has to come after them, and gets a click first. The game puts whatever was clicked last in front.</summary>
        [HarmonyPatch]
        static class OrderPatch
        {
            static readonly Type Manager = AccessTools.TypeByName("Vintagestory.Client.NoObf.GuiManager");
            static bool Prepare() => Manager != null;
            static IEnumerable<MethodBase> TargetMethods() => new[] { "RequestFocus", "OnGuiOpened" }.Select(name => (MethodBase)AccessTools.Method(Manager, name));
            static void Postfix(GuiDialog dialog)
            {
                if (dialog is GuiDialogCharacterBase || dialog?.ToggleKeyCombinationCode == ResearchClient.InventoryKey) ResearchClient.Current?.OrderCharacter();
            }
        }

        /// <summary>Puts one in front of the other, if both are in the list.</summary>
        public static void Order(List<GuiDialog> dialogs, GuiDialog front, GuiDialog behind)
        {
            int from = dialogs.IndexOf(front), to = dialogs.IndexOf(behind);
            if (from < 0 || to < 0 || from < to) return;
            dialogs.RemoveAt(from);
            dialogs.Insert(to, front);
        }
    }
}

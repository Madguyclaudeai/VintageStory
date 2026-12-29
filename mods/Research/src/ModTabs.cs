using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// A tab that another mod adds to the journal. It is only a dictionary in the game's cache, so that the other mod doesn't need this one, not even to be built.
    /// The README tells what goes in.
    /// </summary>
    public class ModTab
    {
        /// <summary>Where mods put their tabs, by a code of their own.</summary>
        public const string CacheKey = "journaltabs", Prefix = "side-";

        readonly IDictionary<string, object> given;
        public string Code { get; }
        public string Category => Prefix + Code;
        /// <summary>It threw something, so its mod's own window is used until the next start.</summary>
        public bool Failed;

        ModTab(string code, IDictionary<string, object> given) => (Code, this.given) = (code, given);

        T Get<T>(string key) where T : class => given.TryGetValue(key, out object value) ? value as T : null;
        public string Name => Get<string>("name") ?? Get<System.Func<string>>("name")?.Invoke() ?? Code;
        public string Hotkey => Get<string>("hotkey");
        /// <summary>The other mod's own window, by what it says or by its key.</summary>
        public GuiDialog WindowIn(ICoreClientAPI capi)
        {
            try { if (Get<System.Func<GuiDialog>>("window")?.Invoke() is GuiDialog told) return told; }
            catch (Exception e) { capi.Logger.Warning("[research] The mod with the journal tab '{0}' could not say which window is its own: {1}", Code, e.Message); }
            return Hotkey == null ? null : capi.Gui.LoadedGuis.Find(dialog => dialog.ToggleKeyCombinationCode == Hotkey);
        }
        /// <summary>What the key does without this mod.</summary>
        public ActionConsumable<KeyCombination> OwnKey;
        public bool IsVisible => !Failed && Compose != null && Get<System.Func<bool>>("visible")?.Invoke() != false;
        public Action<GuiComposer, ElementBounds, ElementBounds> Compose => Get<Action<GuiComposer, ElementBounds, ElementBounds>>("compose");
        public Action<GuiComposer> Composed => Get<Action<GuiComposer>>("composed");
        public Action Closed => Get<Action>("closed");
        /// <summary>The other mod calls these: to be laid out anew, to be opened and to be closed.</summary>
        public void Offer(Action redraw, Action open, Action close) => (given["redraw"], given["open"], given["close"]) = (redraw, open, close);

        /// <summary>The tabs of all mods, in the order they were added. Those that were read before are kept.</summary>
        public static List<ModTab> Read(ICoreAPI api, List<ModTab> before)
        {
            if (!api.ObjectCache.TryGetValue(CacheKey, out object cached) || cached is not Dictionary<string, Dictionary<string, object>> all) return new();
            return all.Select(entry => before.Find(tab => tab.Code == entry.Key && tab.given == entry.Value) ?? new ModTab(entry.Key, entry.Value)).ToList();
        }
    }

    /// <summary>The book with the tab of another mod on its two pages.</summary>
    public class ModTabDialog : GuiDialog
    {
        public const string Name = "research-modtab";
        public ModTab Tab { get; private set; }
        public System.Func<GuiTab[]> Tabs;
        public Action<string> TabClicked;

        public ModTabDialog(ICoreClientAPI capi) : base(capi) { }
        public override string ToggleKeyCombinationCode => null;
        public override double DrawOrder => 0.2;

        /// <summary>Returns false if the other mod could not lay out its pages.</summary>
        public bool Show(ModTab tab)
        {
            if (IsOpened()) TryClose();
            Tab = tab;
            return Compose() && TryOpen();
        }

        public bool Compose()
        {
            ModTab tab = Tab;
            JournalFrame frame = JournalFrame.For(capi);
            ElementBounds left = ElementBounds.Fixed(JournalFrame.LeftX, JournalFrame.Top, frame.Left, frame.Height), right = ElementBounds.Fixed(frame.RightX, JournalFrame.Top, frame.End - frame.RightX, frame.Height);
            ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterFixed).WithFixedPosition(JournalFrame.TabsWidth / 2, JournalFrame.WindowTop);
            GuiComposer gui = null;
            try
            {
                var tabs = Tabs?.Invoke() ?? Array.Empty<GuiTab>();
                gui = capi.Gui.CreateCompo(Name, window)
                    .AddBook(frame)
                    .AddDialogTitleBar(tab.Name, () => TryClose())
                    .AddIf(tabs.Length > 0)
                        .AddVerticalTabs(tabs, ElementBounds.Fixed(-JournalFrame.TabsWidth, JournalFrame.PagesTop, JournalFrame.TabsWidth, frame.Height), (_, one) => { if (((HandbookTab)one).CategoryCode != tab.Category) TabClicked?.Invoke(((HandbookTab)one).CategoryCode); }, "journaltabs")
                    .EndIf()
                    .BeginChildElements(ElementBounds.Fixed(0, 0, frame.Width, frame.Total));
                tab.Compose(gui, left, right);
                gui.EndChildElements();
                CharacterPage.WriteInInk(gui);
                gui.Compose();
                if (tabs.Length > 0) gui.GetVerticalTab("journaltabs").SetValue(Math.Max(0, Array.FindIndex(tabs, one => ((HandbookTab)one).CategoryCode == tab.Category)), false);
                tab.Composed?.Invoke(gui);
            }
            catch (Exception e)
            {
                capi.Logger.Error("[research] The mod with the journal tab '{0}' could not lay it out: {1}", tab.Code, e);
                tab.Failed = true;
                gui?.Dispose();
                if (IsOpened()) TryClose();
                return false;
            }
            SingleComposer?.Dispose();
            SingleComposer = gui;
            return true;
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            try { Tab?.Closed?.Invoke(); }
            catch (Exception e) { capi.Logger.Error("[research] The mod with the journal tab '{0}' failed when it was closed: {1}", Tab.Code, e); }
        }
    }
}

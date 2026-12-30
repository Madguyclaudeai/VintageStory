using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// The game's journal of tales as a tab: the tales on the left page, the one that was picked on the right.
    /// It is added the same way as the tabs of other mods, and the game's own window is what it pops out to.
    /// </summary>
    public class LoreTab
    {
        public const string Code = "lore", Hotkey = "journal";
        static readonly AccessTools.FieldRef<ModJournal, Journal> Told = AccessTools.FieldRefAccess<ModJournal, Journal>("ownJournal");
        static readonly AccessTools.FieldRef<ModJournal, GuiDialogJournal> Window = AccessTools.FieldRefAccess<ModJournal, GuiDialogJournal>("dialog");

        readonly ICoreClientAPI capi;
        readonly Dictionary<string, object> tab;
        JournalEntry open;
        float scrolled;
        double listHeight, listRoom, pageRoom;

        public LoreTab(ICoreClientAPI capi)
        {
            this.capi = capi;
            tab = new()
            {
                ["name"] = (System.Func<string>)(() => Lang.Get("research:tab-lore")),
                ["hotkey"] = Hotkey,
                ["window"] = (System.Func<GuiDialog>)(() => Game is ModJournal game ? Window(game) : null),
                ["compose"] = (Action<GuiComposer, ElementBounds, ElementBounds>)Compose,
                ["composed"] = (Action<GuiComposer>)Composed,
                ["visible"] = (System.Func<bool>)(() => Game != null)
            };
            ObjectCacheUtil.GetOrCreate(capi, ModTab.CacheKey, () => new Dictionary<string, Dictionary<string, object>>())[Code] = tab;
        }

        ModJournal Game => capi.ModLoader.GetModSystem<ModJournal>();
        List<JournalEntry> Tales => (Game is ModJournal game ? Told(game)?.Entries : null)?.Where(entry => entry?.Title != null).ToList() ?? new();

        /// <summary>All pieces that were found, in the game's order. The game breaks pages at a mark that is not to be read.</summary>
        static string TextOf(JournalEntry tale) =>
            "<strong>" + Lang.Get(tale.Title) + "</strong>\n\n" + string.Join("\n\n\n", (tale.Chapters ?? new()).Where(piece => piece?.Text != null).Select(piece => Lang.Get(piece.Text).Replace("___NEWPAGE___", "\n\n").Trim()));

        void Compose(GuiComposer gui, ElementBounds left, ElementBounds right)
        {
            var tales = Tales;
            // The list may have come anew from the server
            open = tales.Find(tale => tale == open || tale.LoreCode != null && tale.LoreCode == open?.LoreCode) ?? tales.FirstOrDefault();
            const double Bar = JournalFrame.Bar, Gap = JournalFrame.Gap, Row = 30;
            (listRoom, pageRoom, listHeight) = (left.fixedHeight, right.fixedHeight, tales.Count * Row);

            ElementBounds listClip = ElementBounds.Fixed(left.fixedX, left.fixedY, left.fixedWidth - Bar - Gap, listRoom), list = ElementBounds.Fixed(0, 0, listClip.fixedWidth, Math.Max(listHeight, 1));
            ElementBounds pageClip = ElementBounds.Fixed(right.fixedX, right.fixedY, right.fixedWidth - Bar - Gap, pageRoom), page = ElementBounds.Fixed(0, 0, pageClip.fixedWidth, pageRoom);
            if (tales.Count == 0)
            {
                gui.AddRichtext("<i>" + Lang.Get("No lore found. Collect lore in the world to fill this list!.") + "</i>", CairoFont.WhiteSmallText(), listClip, "lorenone");
                return;
            }
            gui.BeginClip(listClip).AddContainer(list, "lorelist").EndClip()
                .AddVerticalScrollbar(ScrollList, ElementBounds.Fixed(left.fixedX + left.fixedWidth - Bar, left.fixedY, Bar, listRoom), "lorelistbar")
                .BeginClip(pageClip).AddRichtext(TextOf(open), CairoFont.WhiteDetailText().WithFontSize(17).WithLineHeightMultiplier(1.15), page, "loretext").EndClip()
                .AddVerticalScrollbar(ScrollPage, ElementBounds.Fixed(right.fixedX + right.fixedWidth - Bar, right.fixedY, Bar, pageRoom), "lorepagebar");
            GuiElementContainer rows = gui.GetContainer("lorelist");
            for (int i = 0; i < tales.Count; i++)
            {
                JournalEntry tale = tales[i];
                CairoFont font = tale == open ? CairoFont.WhiteSmallText().WithColor(GuiStyle.ActiveButtonTextColor) : CairoFont.WhiteSmallText();
                var row = new GuiElementTextButton(capi, Lang.Get(tale.Title), font, CairoFont.WhiteSmallText().WithColor(GuiStyle.ActiveButtonTextColor), () => Pick(tale), ElementBounds.Fixed(1, i * Row + 1, list.fixedWidth - 22, Row - 8).WithFixedPadding(10, 2), EnumButtonStyle.Small);
                row.SetOrientation(EnumTextOrientation.Left);
                rows.Add(row);
            }
        }

        void Composed(GuiComposer gui)
        {
            now = gui;
            if (gui.GetScrollbar("lorelistbar") is not GuiElementScrollbar bar) return;
            bar.SetHeights((float)listRoom, (float)listHeight);
            bar.CurrentYPosition = scrolled;
            ScrollList(bar.CurrentYPosition);
            gui.GetScrollbar("lorepagebar").SetHeights((float)pageRoom, (float)gui.GetRichtext("loretext").Bounds.fixedHeight);
        }
        GuiComposer now;

        public bool Pick(JournalEntry tale)
        {
            open = tale;
            capi.Event.EnqueueMainThreadTask(() => (tab.GetValueOrDefault("redraw") as Action)?.Invoke(), "lorepage");
            return true;
        }

        void ScrollList(float to)
        {
            if (now?.GetContainer("lorelist") is not GuiElementContainer list) return;
            scrolled = to;
            list.Bounds.fixedY = -to;
            list.Bounds.CalcWorldBounds();
        }

        void ScrollPage(float to)
        {
            if (now?.GetRichtext("loretext") is not GuiElementRichtext text) return;
            text.Bounds.fixedY = -to;
            text.Bounds.CalcWorldBounds();
        }
    }
}

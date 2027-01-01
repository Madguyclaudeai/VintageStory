using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>The handbook window, filled only with what the player has found out.</summary>
    public class JournalDialog : GuiDialogHandbook<Func<List<IFlatListItem>>>
    {
        public const string GuideCategory = "guide", ThingCategory = "stack", MakeCategory = "research-make";

        /// <summary>The game's list could also have groups of pages in it. The journal has none.</summary>
        static IEnumerable<GuiHandbookPage> AllPages(JournalDialog dialog) => dialog.allHandbookListItems.OfType<GuiHandbookPage>();

        public const string NewCategory = "research-new";
        /// <summary>The tab that leads out of the journal. It has no pages of its own.</summary>
        public const string HandbookCategory = "research-handbook";
        /// <summary>A longer list than this is split up by kind.</summary>
        const int LongList = 20;

        /// <summary>What was new when the journal was opened. It stays listed while it is being read.</summary>
        HashSet<GuiHandbookPage> fresh;

        bool outdated;

        /// <summary>Leaves the journal for the handbook.</summary>
        public Action OpenHandbook;
        /// <summary>Called when the player opens the journal, or a page of it (with its code), or marks everything as read (with true).</summary>
        public Action<string, bool> Looked;

        public override string DialogTitle => Lang.Get("research:journal-title");

        public JournalDialog(ICoreClientAPI capi, ResearchContent content, Func<KnowledgeBook> book) : this(capi, () => CreatePages(capi, content, book()).ToList<IFlatListItem>()) { }

        protected JournalDialog(ICoreClientAPI capi, Func<List<IFlatListItem>> createPages) : base(capi, createPages, make => make(), ComposePage)
        {
            // The game has just made its own window in the new size
            capi.Settings.AddWatcher<float>("guiScale", _ =>
            {
                if (!opened) return;
                if (browseHistory.Count > 0 && Open == null) browseHistory.Pop();
                currentCatgoryCode = listed;
                overviewGui?.Dispose();
                Compose();
                FilterItems();
            });
        }

        /// <summary>The pages of the wiki that the player has uncovered, and the player's own step by step pages.</summary>
        static List<GuiHandbookPage> CreatePages(ICoreClientAPI capi, ResearchContent content, KnowledgeBook book)
        {
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            WikiFamilies families = client?.Families;
            KnownRecipes recipes = client?.Recipes;
            var seen = new Uncovered(capi, book, recipes, families);
            var pages = new List<GuiHandbookPage>();
            pages.AddRange(content.Pages.Where(page => page.IsUnlocked(book)).Select(page => new GuidePage(capi, page, book, true)));
            pages.AddRange((client?.WikiPages ?? new()).Where(seen.Opens).Select(page => new SharedPage(capi, page, seen)));

            // Everything the player has a fact about has a page. All kinds of a thing share it, as in the wiki.
            var makeable = recipes?.Known().ToDictionary(entry => entry.Key, entry => entry.Value) ?? new();
            var things = book.Facts.Values
                .GroupBy(fact => fact.Subject)
                .Select(facts => (facts, collectible: Subjects.Resolve(capi.World, facts.Key)))
                .Where(entry => entry.collectible != null)
                // A trunk in the woods is the log it gives
                .Select(entry => (entry.facts, entry.collectible, named: Subjects.Named(entry.collectible)))
                // The game has no words for a few things, such as fire, so there is nothing to list
                .Where(entry => Subjects.HasName(entry.named) || families?.Of(entry.named) != null)
                // The item that places a creature is told on the page of the creature
                .Where(entry => entry.named is not ItemCreature || families?.Of(entry.named) != null)
                // Leaves that grew and leaves that were placed, or the stages of a crop, are one kind to a player. What was found last stands for all.
                .GroupBy(entry => (entry.named.ItemClass, entry.named.Code.Domain, entry.named.FirstCodePart(), new ItemStack(entry.named).GetName()))
                .Select(same => same.OrderByDescending(entry => entry.facts.Max(fact => fact.Day)).ToList())
                .Select(same => (day: same[0].facts.Max(fact => fact.Day), version: new ThingVersion(same.SelectMany(entry => new[] { entry.collectible, entry.named }).Distinct().ToList(), same.SelectMany(entry => entry.facts).DistinctBy(fact => fact.Property).ToList())))
                .GroupBy(entry => (object)families?.Of(entry.version.Kinds[0]) ?? entry.version)
                .Select(same =>
                {
                    var family = same.Key as WikiFamily;
                    Makeable known = null;
                    if (family != null) makeable.Remove(family.Key, out known);
                    return ThingPage.TryMake(capi, same.OrderByDescending(entry => entry.day).Select(entry => entry.version).ToList(), seen, family, known);
                }).ToList();
            // What was never held, but can be made
            things.AddRange(makeable.Values.Select(known => ThingPage.TryMake(capi, new() { new ThingVersion(new() { known.Example.Collectible }, new()) }, seen, known.Family, known)));
            things.RemoveAll(page => page == null);
            // An item and a block with one name and no page in the wiki
            foreach (var same in things.GroupBy(page => page.Title).Where(same => same.Count() > 1).ToList())
                foreach (ThingPage page in same.Where(page => page.Stack.Block != null)) page.Specify();
            // A part of something that has a page as well is told there, and needn't be listed too
            var open = pages.Select(page => page.PageCode).ToHashSet();
            bool Leaves(WikiCreature creature, WikiFamily part) => seen.HasHunted(creature.Code) && creature.DropsOf(capi).Any(stack => families.Of(stack) == part);
            bool IsThere(WikiWhole whole, WikiFamily part) => whole.Family != null ? things.Any(page => page.Family == whole.Family && page.WasFound) :
                whole.Page == WikiWholes.AnyCreature ? client.Topics?.Creatures.Any(creature => Leaves(creature, part)) == true : open.Contains(whole.Page);
            if (families?.Wholes is WikiWholes wholes) foreach (ThingPage page in things.Where(page => page.Family != null)) page.IsPart = WikiWholes.IsTucked(page.Family) && wholes.WholesOf(page.Family).Any(whole => IsThere(whole, page.Family));
            pages.AddRange(things.OrderBy(page => page.TextCacheTitle, StringComparer.CurrentCulture));

            // Bookmarks of things that weren't found yet
            var marked = client?.Bookmarks;
            if (marked?.Any == true)
            {
                var have = pages.Select(marked.CodeOf).ToHashSet();
                foreach (ItemStack stack in marked.Codes.Where(code => !have.Contains(code)).Select(client.ThingOf).Where(stack => stack != null).ToList())
                {
                    if (ThingPage.TryMake(capi, new() { new ThingVersion(new() { stack.Collectible }, new()) }, seen, families?.Of(stack)) is not ThingPage page) continue;
                    page.Unfound = true;
                    pages.Add(page);
                }
            }

            var news = JournalNews.Of(capi.World, book, content, recipes);
            foreach (INewPage page in pages) page.IsNew = page.Codes.Any(news.ContainsKey);
            return pages.OrderByDescending(page => ((INewPage)page).IsNew).ToList();
        }

        static void ComposePage(GuiHandbookPage page, GuiComposer composer, ElementBounds textBounds, ActionConsumable<string> openPage)
        {
            page.ComposePage(composer, textBounds, null, openPage);
            if (page is ThingPage { IsWhole: true }) return;
            GuiElementRichtext text = composer.GetRichtext("richtext");
            text.Components = Wiki.StandStill(composer.Api, text.Components, openPage);
        }

        protected override void LoadPages_Async()
        {
            // With a window there, the game would list the pages in its own way
            GuiComposer window = overviewGui;
            overviewGui = null;
            base.LoadPages_Async();
            overviewGui = window;
            if (opened && window != null) capi.Event.EnqueueMainThreadTask(FilterItems, "listjournal");
        }

        /// <summary>Unlike the handbook's thousands of pages, these are few enough to build at once.</summary>
        protected override void loadEntries()
        {
            foreach (GuiHandbookPage page in AllPages(this)) page.Dispose();
            allHandbookListItems.Clear();
            pageElementByPageCode.Clear();
            shownHandbookListItems.Clear();
            LoadPages_Async();
            foreach (GuiHandbookPage page in AllPages(this)) if (page is INewPage entry) foreach (string code in entry.Codes) pageElementByPageCode.TryAdd(code, page);
            fresh = AllPages(this).Where(page => page is INewPage { IsNew: true }).ToHashSet();
            Compose();
        }

        // ---- Tabs ----

        /// <summary>What part of the new pages a page is in.</summary>
        static string PartOf(GuiHandbookPage page) =>
            page is not ThingPage thing ? GuideCategory : thing.WasFound ? ThingCategory : MakeCategory;

        /// <summary>The tabs at the top have pages of all categories. The others are the categories of the wiki.</summary>
        bool IsIn(GuiHandbookPage page, string main) => main switch
        {
            NewCategory => fresh?.Contains(page) == true,
            Bookmarks.Category => Marks?.Has(page) == true,
            _ => WikiFamilies.IsIn(page, main)
        };

        /// <summary>The library is shared, and has no bookmarks.</summary>
        Bookmarks Marks => this is LibraryDialog ? null : ResearchSystem.Of(capi)?.Client?.Bookmarks;
        /// <summary>Called when the player set a bookmark or took one off.</summary>
        public Action Marked;

        IEnumerable<GuiHandbookPage> PagesOf(string main) => AllPages(this).Where(page => !page.IsDuplicate && IsIn(page, main));

        /// <summary>What a tab at the top is split up into. Nothing if its list is short.</summary>
        List<string> PartsOf(string main)
        {
            if (main != NewCategory) return new();
            var pages = PagesOf(main).ToList();
            if (pages.Count <= LongList) return new();
            var there = pages.Select(page => PartOf(page)).ToHashSet();
            var parts = new[] { ThingCategory, GuideCategory, MakeCategory }.Where(there.Contains).ToList();
            return parts.Count > 1 ? parts : new();
        }

        /// <summary>The tab to list for a code, which may have run out of pages or have been split up since.</summary>
        protected virtual string Resolve(string code)
        {
            string[] split = (code ?? NewCategory).Split('/');
            string main = split[0];
            if (main == NewCategory && !(fresh?.Count > 0) || main == Bookmarks.Category && !PagesOf(main).Any()) main = GuideCategory;
            if (main != NewCategory)
            {
                if (PagesOf(main).Any()) return main;
                // The first of its group with something in it
                string group = WikiFamilies.GroupOf(main);
                return WikiFamilies.Groups.First(one => one.Code == group).Categories.FirstOrDefault(one => PagesOf(one).Any()) ?? GuideCategory;
            }
            var parts = PartsOf(main);
            return parts.Count == 0 ? main : main + "/" + (split.Length > 1 && parts.Contains(split[1]) ? split[1] : parts[0]);
        }

        protected virtual bool Belongs(GuiHandbookPage page, string code)
        {
            string[] split = code.Split('/');
            return IsIn(page, split[0]) && (split.Length == 1 || PartOf(page) == split[1]);
        }

        /// <summary>Leaves only the pages of the open tab in the list.</summary>
        void Narrow()
        {
            currentCatgoryCode = Resolve(currentCatgoryCode);
            if (currentCatgoryCode != null) shownHandbookListItems.RemoveAll(page => !Belongs((GuiHandbookPage)page, currentCatgoryCode));
            GuiElementNestedList list = overviewGui.GetNestedList("stacklist");
            list.CalcTotalHeight();
            overviewGui.GetScrollbar("scrollbar").SetHeights((float)listHeight, (float)list.insideBounds.fixedHeight);
        }

        bool Searching => !string.IsNullOrWhiteSpace(currentSearchText);

        protected override GuiTab[] genTabs(out int curTab)
        {
            string code = Resolve(currentCatgoryCode), open = code.Split('/')[0];
            var tabs = new List<GuiTab>();
            int gap = 6;
            void Add(string main, string name)
            {
                var parts = main == open ? PartsOf(main) : new();
                HandbookTab tab = parts.Count > 0 ? new GroupTab() : new HandbookTab();
                (tab.Name, tab.CategoryCode, tab.PaddingTop) = (name, main, tabs.Count == 0 ? 0 : gap);
                gap = 6;
                tabs.Add(tab);
                foreach (string part in parts)
                {
                    string key = part switch { GuideCategory => "new-guides", ThingCategory => "new-things", _ => "new-make" };
                    tabs.Add(new HandbookTab { Name = HandbookTabs.Inside + Lang.Get("research:" + key), CategoryCode = main + "/" + part });
                }
            }
            foreach (var (side, name) in this is LibraryDialog ? new() : ResearchSystem.Of(capi)?.Client?.Sides ?? new())
            {
                Add(side, name);
            }
            if (tabs.Count > 0) gap = 18;
            if (fresh?.Count > 0)
            {
                // Only here is it told how many are left to read
                int count = fresh.Count(page => ((INewPage)page).IsNew);
                Add(NewCategory, count == 0 ? Lang.Get("research:tab-new") : Lang.Get("research:tab-news", Lang.Get("research:tab-new"), count));
            }
            if (PagesOf(Bookmarks.Category).Any()) Add(Bookmarks.Category, Lang.Get("research:tab-bookmarks"));
            // The rest is as in the wiki
            var there = AllPages(this).Where(page => !page.IsDuplicate && WikiFamilies.IsIn(page, page.CategoryCode)).Select(page => page.CategoryCode).ToHashSet();
            if (PagesOf(WikiFamilies.AllBlocks).Any()) there.Add(WikiFamilies.AllBlocks);
            var groups = HandbookTabs.Tabs(there, open is NewCategory or Bookmarks.Category ? null : open, there.Contains);
            if (groups.Length > 0 && tabs.Count > 0) groups[0].PaddingTop = 18;
            tabs.AddRange(groups);
            if (ResearchSystem.Of(capi).Config.HandbookInJournal) tabs.Add(new HandbookTab { Name = Lang.Get("research:tab-handbook"), CategoryCode = HandbookCategory, PaddingTop = 26 });
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            curTab = HandbookTabs.IndexOf(tabs.ToArray(), code);
            return tabs.ToArray();
        }

        protected override void OnTabClicked(int index, GuiTab tab)
        {
            // The vanilla version remembers the tab for the vanilla handbook, which has other ones
            string category = ((HandbookTab)tab).CategoryCode;
            if (ResearchSystem.Of(capi)?.Client is ResearchClient client && client.IsSide(category))
            {
                capi.Event.EnqueueMainThreadTask(() => client.TurnTo(category), "openside");
                return;
            }
            if (category == HandbookCategory)
            {
                // Not from within the click, which this window is still working through
                capi.Event.EnqueueMainThreadTask(OpenHandbook, "openhandbook");
                return;
            }
            ShowTab(category);
        }

        /// <summary>Lists a tab. That ends a search.</summary>
        public void ShowTab(string category)
        {
            currentSearchText = null;
            currentCatgoryCode = Resolve(category);
            overviewGui.GetTextInput("searchField").OnFocusLost();
            Compose();
            FilterItems();
            ScrollList(0);
        }

        public bool HasPage(string pageCode) => pageElementByPageCode.ContainsKey(pageCode);

        public void MarkOutdated() => outdated = true;

        /// <summary>Takes in what was learned since the pages were made.</summary>
        public void Refresh()
        {
            if (!outdated) return;
            outdated = false;
            loadEntries();
        }

        public override void OnGuiOpened()
        {
            Refresh();
            Looked?.Invoke(null, false);
            // What is new comes first, else where the player was last
            if (fresh.Count > 0) currentCatgoryCode = Resolve(NewCategory);
            // As the game's own version does, with the journal's window
            Compose();
            if (capi.IsSinglePlayer && !capi.OpenedToLan && !capi.Settings.Bool["noHandbookPause"]) capi.PauseGame(true);
            FilterItems();
        }

        /// <summary>The game's own version switches between its two windows and their buttons.</summary>
        public override void OnRenderGUI(float deltaTime)
        {
            SingleComposer = overviewGui;
            foreach (GuiComposer gui in Composers.Values.ToList())
            {
                gui.Render(deltaTime);
                MouseOverCursor = gui.MouseOverCursor;
            }
        }

        /// <summary>Nothing is new any more.</summary>
        public void ReadAll()
        {
            foreach (GuiHandbookPage page in AllPages(this)) if (page is INewPage { IsNew: true } marked) marked.IsNew = false;
            Looked?.Invoke(null, true);
            outdated = true;
            fresh.Clear();
            ShowTab(currentCatgoryCode);
        }

        // ---- The window ----

        const double PageWidth = JournalFrame.PageWidth, TabsWidth = JournalFrame.TabsWidth, SearchHeight = JournalFrame.SearchHeight, Gap = JournalFrame.Gap, Bar = JournalFrame.Bar, Top = JournalFrame.Top;

        /// <summary>The tab that is listed.</summary>
        string listed;

        GuiHandbookPage Open => browseHistory.Count == 0 ? null : browseHistory.Peek().Page;

        /// <summary>Marks the tab that is open.</summary>
        internal void Retab() => Compose();

        /// <summary>The list. All pages come first, and then only those of the tab stay. A search goes through everything.</summary>
        public new void FilterItems()
        {
            bool searching = WikiFamilyPage.SearchFor(currentSearchText);
            string tab = currentCatgoryCode;
            currentCatgoryCode = null;
            base.FilterItems();
            currentCatgoryCode = tab;
            if (!searching) Narrow();
            listed = currentCatgoryCode;
            HandbookTabs.Mark(overviewGui, tabs, searching ? null : currentCatgoryCode);
        }

        /// <summary>The game's handbook has one window for the list and one for a page. The journal has both side by side, in this one: tabs, search and list on the left, and the page that was picked on the right.</summary>
        void Compose()
        {
            var search = overviewGui?.GetTextInput("searchField");
            bool typing = search == null || search.HasFocus;
            float scrolled = overviewGui?.GetScrollbar("scrollbar")?.CurrentYPosition ?? 0;

            JournalFrame frame = JournalFrame.For(capi);
            double width = frame.Left - Bar - Gap, left = JournalFrame.LeftX, right = frame.RightX, listTop = Top + SearchHeight + Gap, pageHeight = frame.Height;
            listHeight = frame.Height - SearchHeight - Gap;

            ElementBounds book = ElementBounds.Fixed(0, 0, frame.Width, frame.Total);
            ElementBounds searchBounds = ElementBounds.Fixed(left, Top, frame.Left, SearchHeight);
            ElementBounds listBounds = ElementBounds.Fixed(left, listTop, width, listHeight), listClip = listBounds.ForkBoundingParent();
            ElementBounds listBar = ElementBounds.Fixed(left + width + Gap, listTop, Bar, listHeight);
            ElementBounds textBounds = ElementBounds.Fixed(right, Top, PageWidth, pageHeight), pageClip = textBounds.ForkBoundingParent();
            ElementBounds pageBar = ElementBounds.Fixed(right + PageWidth + Gap, Top, Bar, pageHeight);
            ElementBounds readBounds = ElementBounds.Fixed((int)left, (int)frame.Under).WithFixedPadding(12, 4);
            ElementBounds backBounds = ElementBounds.Fixed((int)right, (int)frame.Under).WithFixedPadding(20, 3);
            ElementBounds closeBounds = ElementBounds.Fixed(frame.End - 110, frame.Under, 70, 21).WithFixedPadding(20, 3);

            // The tabs stand out on the left, so the window moves over by half their width
            ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterFixed).WithFixedPosition(frame.ShiftFor(capi), JournalFrame.WindowTop);

            listed = currentCatgoryCode = Resolve(currentCatgoryCode);
            tabs = genTabs(out int current);
            foreach (GuiHandbookPage page in AllPages(this)) if (page is INewPage entry) entry.IsOpen = page == Open;

            GuiComposer gui = capi.Gui.CreateCompo("research-" + GetType().Name.ToLowerInvariant(), window)
                .AddBook(frame)
                .AddDialogTitleBar(DialogTitle, OnTitleBarClose)
                .AddVerticalTabs(tabs, ElementBounds.Fixed(-TabsWidth, JournalFrame.PagesTop, TabsWidth, listHeight), OnTabClicked, "verticalTabs")
                .BeginChildElements(book)
                    .AddPlate(searchBounds.FlatCopy())
                    .AddTextInput(searchBounds, Find, CairoFont.WhiteSmallishText(), "searchField")
                    .BeginClip(listClip)
                        .AddNestedList(listBounds, Pick, shownHandbookListItems, "stacklist")
                    .EndClip()
                    .AddVerticalScrollbar(ScrollListTo, listBar, "scrollbar")
                    .BeginClip(pageClip);
            if (Open is GuiHandbookPage shown)
            {
                ComposePage(shown, gui, textBounds, OpenDetailPageFor);
                if (Marks != null) BookmarkMark.AddTo(gui.GetRichtext("richtext"), capi, shown, on => MarkSet(shown, on));
            }
            else gui.AddRichtext(Lang.Get("research:journal-pick"), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2), textBounds, "richtext");
            Ink.Write(gui.GetRichtext("richtext"));
            gui.EndClip()
                    .AddVerticalScrollbar(ScrollPage, pageBar, "pagescrollbar")
                    .AddIf(capi.IsSinglePlayer && !capi.OpenedToLan)
                        .AddToggleButton(Lang.Get("Pause game"), CairoFont.WhiteDetailText(), onTogglePause, ElementBounds.Fixed(frame.Width - 180, 4, 100, 22), "pausegame")
                    .EndIf()
                    .AddIf(AllPages(this).Any(page => page is INewPage { IsNew: true }))
                        .AddSmallButton(Lang.Get("research:tab-read"), () => { capi.Event.EnqueueMainThreadTask(ReadAll, "readjournal"); return true; }, readBounds, EnumButtonStyle.Small, "readButton")
                    .EndIf()
                    .AddSmallButton(Lang.Get("general-back"), Back, backBounds, EnumButtonStyle.Normal, "backButton")
                    .AddSmallButton(Lang.Get("general-close"), OnButtonClose, closeBounds)
                .EndChildElements()
                .Compose();
            overviewGui = detailViewGui = gui;

            gui.GetVerticalTab("verticalTabs").SetValue(current, false);
            // A search goes through everything
            if (Searching) foreach (GuiTab tab in tabs) tab.Active = false;
            gui.GetTextInput("searchField").SetPlaceHolderText(Lang.Get("Search..."));
            if (!string.IsNullOrEmpty(currentSearchText)) gui.GetTextInput("searchField").SetValue(currentSearchText);
            gui.GetToggleButton("pausegame")?.SetValue(!capi.Settings.Bool["noHandbookPause"]);
            if (typing) gui.FocusElement(gui.GetTextInput("searchField").TabIndex);

            gui.GetScrollbar("scrollbar").SetHeights((float)listHeight, (float)gui.GetNestedList("stacklist").insideBounds.fixedHeight);
            ScrollList(scrolled);
            gui.GetScrollbar("pagescrollbar").SetHeights((float)pageHeight, (float)gui.GetRichtext("richtext").Bounds.fixedHeight);
            float at = Open == null ? 0 : browseHistory.Peek().PosY;
            gui.GetScrollbar("pagescrollbar").CurrentYPosition = at;
            ScrollPage(gui.GetScrollbar("pagescrollbar").CurrentYPosition);
        }

        /// <summary>Shows a page's new or removed bookmark, on the page and in the tabs.</summary>
        void MarkSet(GuiHandbookPage page, bool on)
        {
            // Something that was only looked up is listed among the bookmarks, and nowhere else
            if (page is ThingPage { WasFound: false, CanMake: false } thing) (thing.Unfound, thing.Unlisted) = (on, !on);
            Marked?.Invoke();
            if (!IsOpened()) return;
            Compose();
            if (!Searching) FilterItems();
        }

        void ScrollList(float to)
        {
            GuiElementScrollbar bar = overviewGui.GetScrollbar("scrollbar");
            bar.CurrentYPosition = to;
            ScrollListTo(bar.CurrentYPosition);
        }

        /// <summary>The game's own version also notes it down in its history, which has an entry for the list. The journal's only has pages.</summary>
        void ScrollListTo(float to)
        {
            GuiElementNestedList list = overviewGui.GetNestedList("stacklist");
            list.insideBounds.fixedY = 3 - to;
            list.insideBounds.CalcWorldBounds();
        }

        /// <summary>Typing in the search box.</summary>
        void Find(string text)
        {
            if (currentSearchText == text) return;
            currentSearchText = text;
            FilterItems();
        }

        void ScrollPage(float to)
        {
            GuiElementRichtext text = overviewGui.GetRichtext("richtext");
            text.Bounds.fixedY = -to;
            text.Bounds.CalcWorldBounds();
            if (browseHistory.Count > 0) browseHistory.Peek().PosY = to;
        }

        /// <summary>A click in the list.</summary>
        void Pick(List<IFlatListItem> items, int index)
        {
            // Not typing any more, so that the journal's key closes it again
            overviewGui.GetTextInput("searchField").OnFocusLost();
            Go((GuiHandbookPage)items[index]);
        }

        void Go(GuiHandbookPage page)
        {
            if (page == Open) return;
            browseHistory.Push(new BrowseHistoryElement { Page = page });
            initDetailGui();
        }

        /// <summary>Goes up or down the list from the page that is open.</summary>
        public void Step(int by)
        {
            if (shownHandbookListItems.Count == 0) return;
            int at = shownHandbookListItems.FindIndex(page => page == Open);
            int to = at < 0 ? (by > 0 ? 0 : shownHandbookListItems.Count - 1) : GameMath.Clamp(at + by, 0, shownHandbookListItems.Count - 1);
            Reveal(to);
            Go((GuiHandbookPage)shownHandbookListItems[to]);
        }

        /// <summary>Scrolls the list so that a row of it can be seen.</summary>
        void Reveal(int index)
        {
            GuiElementNestedList list = overviewGui.GetNestedList("stacklist");
            double row = list.unscaledCellHeight + list.unscaledCellSpacing, top = index * row, now = overviewGui.GetScrollbar("scrollbar").CurrentYPosition;
            if (top < now) ScrollList((float)top);
            else if (top + row + list.unscaledCellSpacing > now + listHeight) ScrollList((float)(top + row + list.unscaledCellSpacing - listHeight));
        }

        public override void OnKeyDown(KeyEvent args)
        {
            if (args.KeyCode is (int)GlKeys.Up or (int)GlKeys.Down)
            {
                Step(args.KeyCode == (int)GlKeys.Down ? 1 : -1);
                args.Handled = true;
                return;
            }
            base.OnKeyDown(args);
        }

        bool Back()
        {
            if (browseHistory.Count == 0) return true;
            browseHistory.Pop();
            if (browseHistory.Count > 0) initDetailGui();
            else Compose();
            return true;
        }

        public override void OnGuiClosed()
        {
            base.OnGuiClosed();
            currentSearchText = null;
        }

        public override void Dispose()
        {
            // The same window under two names
            detailViewGui = null;
            base.Dispose();
        }

        protected override void initDetailGui()
        {
            // Every way to a page comes through here. Only this one loses its mark.
            if (Open is INewPage { IsNew: true } page)
            {
                page.IsNew = false;
                foreach (string code in page.Codes) Looked?.Invoke(code, false);
                outdated = true;
            }
            // A page opened from the world shows where it stands. A link on a page leaves the list as it is.
            if (browseHistory.Count == 1 && !Open.IsDuplicate && !shownHandbookListItems.Contains(Open))
            {
                currentSearchText = null;
                currentCatgoryCode = Resolve(TabOf(Open));
                Compose();
                FilterItems();
                Reveal(Math.Max(0, shownHandbookListItems.IndexOf(Open)));
                return;
            }
            Compose();
        }

        protected virtual string TabOf(GuiHandbookPage page) => page is not ThingPage part || !part.IsPart && !part.Unfound ? page.CategoryCode :
            part.Unfound ? Bookmarks.Category : fresh?.Contains(page) == true ? NewCategory + "/" + PartOf(page) : part.Stack.Block != null ? WikiFamilies.AllBlocks : page.CategoryCode;

        public override bool OpenDetailPageFor(string pageCode)
        {
            if (!HasPage(pageCode))
            {
                // The full wiki is a thing of its own, and a click here doesn't lead there
                capi.TriggerIngameError(this, "research-unknown", Lang.Get("research:page-unknown"));
                return false;
            }
            capi.Gui.PlaySound("menubutton_press");
            GuiHandbookPage page = pageElementByPageCode[pageCode];
            bool other = page is ThingPage thing && thing.Show(pageCode);
            if (page == Open && other) initDetailGui();
            else Go(page);
            return true;
        }

        /// <summary>Makes a page for something the player hasn't found. It can be opened, but isn't listed, and is gone when the journal is made anew.</summary>
        public bool Visit(ItemStack stack)
        {
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            var seen = new Uncovered(capi, client?.Book ?? new(), client?.Recipes, client?.Families);
            if (ThingPage.TryMake(capi, new() { new ThingVersion(new() { stack.Collectible }, new()) }, seen, client?.Families?.Of(stack)) is not ThingPage page) return false;
            page.Unlisted = true;
            allHandbookListItems.Add(page);
            foreach (string code in page.Codes) pageElementByPageCode[code] = page;
            return true;
        }

        public void OpenPage(string pageCode)
        {
            if (!IsOpened()) TryOpen();
            OpenDetailPageFor(pageCode);
        }

        public void OpenSearch(string text)
        {
            if (!IsOpened()) TryOpen();
            currentCatgoryCode = null;
            Compose();
            overviewGui.GetTextInput("searchField").SetValue(text);
        }
    }

    /// <summary>A page that can be marked as new in the list.</summary>
    public interface INewPage
    {
        bool IsNew { get; set; }
        /// <summary>Shown beside the list right now.</summary>
        bool IsOpen { get; set; }
        /// <summary>Every code that leads here.</summary>
        IEnumerable<string> Codes { get; }
    }

    /// <summary>A page of text.</summary>
    public class TextPage : GuiHandbookPage, INewPage
    {
        readonly ICoreClientAPI capi;
        readonly string code, category, title, text;
        LoadedTexture texture;

        public override string PageCode => "research-" + code;
        public override string CategoryCode => category;
        public override bool IsDuplicate => false;
        public override bool IsCraftable => false;
        public override float SearchWeightOffset => 1;

        public TextPage(ICoreClientAPI capi, string code, string category, string title, string text)
        {
            this.capi = capi;
            this.code = code;
            this.category = category;
            this.title = title;
            this.text = "<font size=\"24\"><strong>" + title + "</strong></font>\n\n" + text;
        }

        /// <summary>Marked in the list.</summary>
        public bool IsNew
        {
            get => isNew;
            set
            {
                if (isNew == value) return;
                isNew = value;
                // Written anew the next time it is drawn
                Dispose();
            }
        }
        bool isNew;
        public bool IsOpen { get; set; }
        public IEnumerable<string> Codes => new[] { PageCode };

        /// <summary>What follows the text.</summary>
        protected virtual IEnumerable<RichTextComponentBase> More(ICoreClientAPI capi, ActionConsumable<string> openPage) => Array.Empty<RichTextComponentBase>();

        public override PageText GetPageText() => new() { Title = title.ToSearchFriendly(), Text = text.ToSearchFriendly() };

        public override void ComposePage(GuiComposer composer, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openPage)
        {
            var parts = new List<RichTextComponentBase>(VtmlUtil.Richtextify(capi, text + "\n\n", CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2)));
            parts.AddRange(More(capi, openPage));
            composer.AddRichtext(parts.ToArray(), textBounds, "richtext");
        }

        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWidth, double cellHeight)
        {
            ListEntry.Draw(capi, this, ref texture, title, 10, x, y, cellWidth, cellHeight);
        }

        public override void Dispose()
        {
            texture?.Dispose();
            texture = null;
        }
    }

    /// <summary>A written page about a topic. A page tells every step as soon as it is there. A hint that differs from the text is blue.</summary>
    public class GuidePage : TextPage
    {
        /// <param name="links">Whether links to the handbook lead anywhere.</param>
        public GuidePage(ICoreClientAPI capi, JournalPageDef def, KnowledgeBook book, bool links = false) : base(capi, def.Code, JournalDialog.GuideCategory, Lang.Get(def.Title), ComposeText(capi.World, def, book, links && ResearchSystem.Of(capi).Config.HandbookInJournal)) { }

        GuidePage(ICoreClientAPI capi, JournalPageDef def) : base(capi, def.Code, JournalDialog.GuideCategory, Lang.Get(def.Title), string.Join("\n\n", def.Sections.Where(section => section.Text != null).Select(section => Lang.Get(section.TextIn(capi.World))))) { }

        /// <summary>The same pages with everything on them, for the wiki.</summary>
        public static IEnumerable<GuidePage> Whole(ICoreClientAPI capi) => (ResearchSystem.Of(capi)?.Content.Pages ?? new()).Select(def => new GuidePage(capi, def));

        static string ComposeText(IWorldAccessor world, JournalPageDef def, KnowledgeBook book, bool links)
        {
            var parts = new List<string>();
            foreach (JournalSection section in def.Sections)
            {
                if (section.IsUnlocked(book) || section.Hint == section.Text) parts.Add(Lang.Get(section.TextIn(world)));
                else if (section.Hint != null) parts.Add("<font color=\"#99c9f9\">" + Lang.Get(section.Hint) + "</font>");
            }

            if (links && def.Links.Count > 0) parts.Add("<strong>" + Lang.Get("research:page-links") + "</strong>\n" + string.Join("\n", def.Links.Concat(def.Sections.SelectMany(section => section.SwapIn(world)?.Links ?? new())).Select(link => "• " + WikiTopics.Link(link.Key, Lang.Get(link.Value)))));

            if (def.Process != null)
            {
                var attempts = book.Experiments.Where(entry => entry.Process == def.Process).Reverse().Take(20).ToList();
                if (attempts.Count > 0) parts.Add("<strong>" + Lang.Get("research:log-title") + "</strong>");
                parts.AddRange(attempts.Select(entry => Lang.Get("research:log-line", (int)entry.Day + 1, LabRules.Text(entry.Outcome, entry.Args))));
            }
            return string.Join("\n\n", parts);
        }
    }

    /// <summary>A page of the wiki that isn't about a thing, as it stands in the journal.</summary>
    public class SharedPage : GuiHandbookPage, INewPage, IFlatListItemInteractable
    {
        readonly ICoreClientAPI capi;
        readonly GuiHandbookPage page;
        readonly Uncovered seen;
        readonly string title;
        LoadedTexture texture;

        public SharedPage(ICoreClientAPI capi, GuiHandbookPage page, Uncovered seen)
        {
            this.capi = capi;
            this.page = page;
            this.seen = seen;
            title = page is GuiHandbookTextPage text ? Lang.Get(text.Title) : page.GetPageText().Title;
        }

        /// <summary>The wiki's own page.</summary>
        public GuiHandbookPage Page => page;
        public string Title => title;
        public override string PageCode => page.PageCode;
        public override string CategoryCode => page.CategoryCode;
        public override bool IsDuplicate => false;
        public override bool IsCraftable => page.IsCraftable;
        public override float SearchWeightOffset => page.SearchWeightOffset;

        public bool IsNew
        {
            get => isNew;
            set
            {
                if (isNew == value) return;
                isNew = value;
                Dispose();
            }
        }
        bool isNew;
        public bool IsOpen { get; set; }
        /// <summary>A page about creatures also goes by each that the player has met.</summary>
        public IEnumerable<string> Codes => (page switch { WikiCreaturePage creatures => creatures.Codes, WikiTraderPage traders => traders.Kinds, _ => Enumerable.Empty<string>() }).Where(seen.Met).Select(Subjects.Creature).Prepend(PageCode);

        public override PageText GetPageText() => page.GetPageText();

        public override void ComposePage(GuiComposer composer, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openPage)
        {
            if (page is WikiTopicPage topic) composer.AddRichtext(topic.Parts(capi, openPage, seen), textBounds, "richtext");
            else page.ComposePage(composer, textBounds, allstacks ?? ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks"), openPage);
        }

        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWidth, double cellHeight)
        {
            // A tutorial is started from the list
            if (page is GuiHandbookTutorialPage tutorial)
            {
                // The full wiki shows the same page on a dark ground, so its title there is another one
                if (texture == null) using (Ink.Use()) texture = new TextTextureUtil(capi).GenTextTexture(title, CairoFont.WhiteSmallText());
                LoadedTexture other = tutorial.Texture;
                tutorial.Texture = texture;
                page.RenderListEntryTo(capi, dt, x, y, cellWidth, cellHeight);
                tutorial.Texture = other;
            }
            else ListEntry.Draw(capi, this, ref texture, title, 10, x, y, cellWidth, cellHeight);
        }

        public void OnMouseMove(ICoreClientAPI api, MouseEvent args) => (page as IFlatListItemInteractable)?.OnMouseMove(api, args);
        public void OnMouseDown(ICoreClientAPI api, MouseEvent args) => (page as IFlatListItemInteractable)?.OnMouseDown(api, args);
        public void OnMouseUp(ICoreClientAPI api, MouseEvent args) => (page as IFlatListItemInteractable)?.OnMouseUp(api, args);

        /// <summary>The page itself belongs to the wiki.</summary>
        public override void Dispose()
        {
            texture?.Dispose();
            texture = null;
        }
    }

    /// <summary>A row of the list.</summary>
    static class ListEntry
    {
        static readonly double[] Gold = { 0.98, 0.78, 0.3, 1 };
        static readonly int Yellow = ColorUtil.ToRgba(255, 226, 160, 20);

        /// <summary>The name, in gold if it is new, on two lines if it is long. What is open has a yellow frame.</summary>
        /// <param name="left">How far in the name starts.</param>
        public static void Draw(ICoreClientAPI capi, INewPage page, ref LoadedTexture texture, string title, double left, double x, double y, double width, double height)
        {
            if (texture == null)
            {
                using var ink = Ink.Use();
                CairoFont font = CairoFont.WhiteSmallText().WithFontSize(15);
                if (page.IsNew) font = font.WithWeight(Cairo.FontWeight.Bold).WithColor(Gold);
                string words = page.IsNew ? Lang.Get("research:list-new", title) : title;
                int room = (int)(width - GuiElement.scaled(left + 6));
                double lines = Math.Min(2, new TextDrawUtil().GetQuantityTextLines(font, words, room)) * font.GetFontExtents().Height;
                texture = new TextTextureUtil(capi).GenTextTexture(words, font, room, (int)Math.Min(height, lines + 2), null, EnumTextOrientation.Left);
            }
            // The list counts from a little below the top of the row
            double top = y - GuiElement.scaled(8);
            capi.Render.Render2DTexturePremultipliedAlpha(texture.TextureId, x + GuiElement.scaled(left), top + Math.Max(0, (height - texture.Height) / 2), texture.Width, texture.Height, 50);
            if (!page.IsOpen) return;
            for (int i = 0; i < 3; i++) capi.Render.RenderRectangle((float)x + 1 + i, (float)top + i, 60, (float)width - 2 - 2 * i, (float)height - 2 * i, Yellow);
        }
    }

    /// <summary>Things that go by one name, such as the stages of a crop, and what the player knows about them.</summary>
    public record ThingVersion(List<CollectibleObject> Kinds, List<Fact> Facts);

    /// <summary>What the player knows about one item or block.</summary>
    public class ThingPage : GuiHandbookItemStackPage, INewPage
    {
        const double IconSize = 40;
        const int MaxUses = 24;

        List<Fact> facts;
        readonly KnowledgeBook book;

        /// <summary>Marked in the list.</summary>
        public bool IsNew
        {
            get => isNew;
            set
            {
                if (isNew == value) return;
                isNew = value;
                // Written anew the next time it is drawn
                Texture?.Dispose();
                Texture = null;
            }
        }
        bool isNew;
        public bool IsOpen { get; set; }
        /// <summary>All that this entry is about, what was found last first. More than one if it is about a whole family, such as all logs.</summary>
        IReadOnlyList<ThingVersion> versions = Array.Empty<ThingVersion>();
        WikiFamily family;
        public WikiFamily Family => family;
        /// <summary>Told on the page of something bigger, such as a leaf on that of trees, so it is only listed where everything is.</summary>
        public bool IsPart;
        Uncovered seen;
        Makeable makeable;
        /// <summary>The player has held everything it takes.</summary>
        public bool CanMake => makeable != null;
        /// <summary>Not only worked out how to make it.</summary>
        public bool WasFound => versions.Any(version => version.Facts.Count > 0);
        public override string CategoryCode => category ?? base.CategoryCode;
        string category;
        public virtual IEnumerable<string> Codes => versions.SelectMany(version => version.Kinds).Select(JournalNews.PageOf).Prepend(PageCode).Concat(makeable == null ? Array.Empty<string>() : new[] { JournalNews.MakePrefix + makeable.Family.Key }).Distinct();

        /// <summary>Turns to the very thing a link or a look was about. Returns whether that is another than before.</summary>
        public bool Show(string code)
        {
            CollectibleObject wanted = null;
            ThingVersion version = versions.FirstOrDefault(one => (wanted = one.Kinds.Find(kind => JournalNews.PageOf(kind) == code)) != null);
            if (version == null || (wanted = Subjects.Named(wanted)) == Stack.Collectible) return false;
            Stack = new ItemStack(wanted);
            facts = version.Facts;
            dummySlot.Itemstack = Stack;
            return true;
        }

        /// <summary>The page is laid out in full, rather than as a plain list of findings.</summary>
        public bool IsWhole { get; private set; }
        /// <summary>Only looked up, not found.</summary>
        public bool Unlisted;
        /// <summary>Only looked up, and marked with a bookmark, so it is listed there.</summary>
        public bool Unfound;
        public override bool IsDuplicate => Unlisted || base.IsDuplicate;

        /// <summary>Null for the few things, such as a bowl with a meal, that the game can't describe without what is in them.</summary>
        /// <param name="family">The page of the wiki that this is a part of.</param>
        public static ThingPage TryMake(ICoreClientAPI capi, List<ThingVersion> versions, Uncovered seen, WikiFamily family = null, Makeable makeable = null)
        {
            CollectibleObject thing = Subjects.Named(versions[0].Kinds[0]);
            try
            {
                var page = new ThingPage(capi, new ItemStack(thing), versions[0].Facts, seen.Book) { versions = versions, family = family, seen = seen, makeable = makeable };
                page.category = WikiFamilies.CategoryPrefix + (family?.Category ?? ResearchSystem.Of(capi)?.Client?.Families?.CategoryOf(page.Stack) ?? "building");
                if (family == null) return page;
                // Listed under the name for all, and found by the name of each
                page.TextCacheTitle = family.Title.ToSearchFriendly();
                page.TextCacheAll = string.Join(" ", versions.Select(version => new ItemStack(Subjects.Named(version.Kinds[0])).GetName()).Append(page.TextCacheAll)).ToSearchFriendly();
                return page;
            }
            catch (Exception e)
            {
                capi.Logger.Debug("[research] No journal page for {0}: {1}", thing.Code, e.Message);
                return null;
            }
        }

        public virtual string Title => title ??= Name();
        string title;

        /// <summary>Says that this is the block, where an item goes by the same name.</summary>
        public void Specify() => title = Lang.Get(Stack.Block.BlockMaterial == EnumBlockMaterial.Plant ? "research:list-growing" : "research:list-placed", Title);

        /// <summary>Some things, such as clutter, only have a name together with details that a find doesn't note.</summary>
        string Name()
        {
            if (family != null) return family.Title;
            string name = new ItemStack(Subjects.Named(Stack.Collectible)).GetName();
            return name.Contains(':') && ResearchSystem.Of(Api)?.Client?.Families?.Of(Stack)?.Title is string shared ? shared : name;
        }

        ICoreAPI Api { get; }

        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWidth, double cellHeight)
        {
            double size = GuiElement.scaled(25), middle = y - GuiElement.scaled(8) + cellHeight / 2;
            capi.Render.RenderItemstackToGui(dummySlot, x + GuiElement.scaled(24), middle, 100, (float)size, ColorUtil.WhiteArgb, true, false, false);
            ListEntry.Draw(capi, this, ref Texture, Title, 48, x, y, cellWidth, cellHeight);
        }

        /// <summary>The wiki's page of this thing as far as the player has uncovered it, or null for the plain list of findings that a library shows.</summary>
        protected virtual RichTextComponentBase[] WholePage(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            ItemStack[] all = ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks");
            if (client == null || all == null) return null;
            try
            {
                var journal = new JournalPage(capi, seen ?? new Uncovered(capi, book, client.Recipes, client.Families), client.Recipes, client.Families, new HowToGet(capi, client.Recipes, client.Families, client.Topics.Creatures), client.Open)
                {
                    FullWiki = client.WikiPageOf(Stack),
                    Notes = () => OwnNotes(capi, openPage)
                };
                RichTextComponentBase[] parts = base.GetPageText(capi, all, openPage);
                // The game writes nothing about some things that only grow
                if (parts.Length == 0) parts = new RichTextComponentBase[] { new ItemstackTextComponent(capi, Stack, 100, 10, EnumFloat.Left), new RichTextComponent(capi, new ItemStack(Subjects.Named(Stack.Collectible)).GetName() + "\n", CairoFont.WhiteSmallishText()) };
                return Wiki.Improve(capi, this, parts, book, client.Topics, client.Families, openPage, client.Recipes, journal);
            }
            catch (Exception e)
            {
                capi.Logger.Error("[research] Could not make the journal page of {0}: {1}", Stack.Collectible.Code, e);
                return null;
            }
        }

        /// <summary>What the player noted about this very kind: what they saw, and what came from what.</summary>
        List<RichTextComponentBase> OwnNotes(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            var parts = new List<RichTextComponentBase>();
            var lines = FactLines(capi, Stack.Block == null).ToList();
            var findings = new List<RichTextComponentBase>();
            AddFindings(capi, findings, openPage, true);
            if (lines.Count == 0 && findings.Count == 0) return parts;
            parts.Add(new ClearFloatTextComponent(capi, 14));
            AddText(capi, parts, "<strong>" + Lang.Get("research:wiki-notes") + "</strong>" + (lines.Count == 0 ? "" : "\n" + string.Join("\n", lines)));
            parts.AddRange(findings);
            return parts;
        }

        public ThingPage(ICoreClientAPI capi, ItemStack stack, List<Fact> facts, KnowledgeBook book) : base(capi, stack)
        {
            Api = capi;
            this.facts = facts;
            this.book = book;
            // The vanilla page is searchable by its full description, which would give away what isn't known yet
            TextCacheAll = string.Join(" ", FactLines(capi)).ToSearchFriendly();
        }

        protected override RichTextComponentBase[] GetPageText(ICoreClientAPI capi, ItemStack[] allStacks, ActionConsumable<string> openPage)
        {
            RichTextComponentBase[] whole = WholePage(capi, openPage);
            IsWhole = whole != null;
            if (IsWhole) return whole;

            var parts = new List<RichTextComponentBase>
            {
                new ItemstackTextComponent(capi, Stack, 100, 10, EnumFloat.Left),
                new RichTextComponent(capi, Title + "\n", CairoFont.WhiteSmallishText())
            };

            var lines = FactLines(capi).ToList();
            AddText(capi, parts, lines.Count > 0 ? string.Join("\n", lines) : Lang.Get("research:thing-nothing"));
            parts.Add(new ClearFloatTextComponent(capi, 14));

            AddFindings(capi, parts, openPage);
            AddMore(capi, parts, openPage);
            return parts.ToArray();
        }

        /// <param name="sections">Whether the page has sections for recipes, drops and uses already.</param>
        void AddFindings(ICoreClientAPI capi, List<RichTextComponentBase> parts, ActionConsumable<string> openPage, bool sections = false)
        {
            string subject = Subjects.Of(Stack);
            foreach (Fact fact in facts.OrderBy(fact => fact.Property, StringComparer.Ordinal))
            {
                string group = fact.Property.Split('/')[0], variant = fact.Property.Substring(group.Length).TrimStart('/');
                switch (group)
                {
                    case "crafted": if (!sections) AddThings(capi, parts, Lang.Get("research:thing-crafted"), Split(fact.Value), openPage); break;
                    case "madefrom": AddThings(capi, parts, Lang.Get("research:thing-madefrom-" + variant), Split(fact.Value), openPage); break;
                    case "becomes": AddThings(capi, parts, Lang.Get("research:thing-becomes-" + variant), Split(fact.Value), openPage); break;
                    case "drops": if (!sections) AddThings(capi, parts, Lang.Get(variant.Length == 0 ? "research:thing-drops" : "research:thing-drops-tool", Lang.Get("research:tool-" + variant)), Split(fact.Value), openPage); break;
                    case "alloyed": AddThings(capi, parts, Lang.Get("research:thing-alloyed"), Split(fact.Value).Select(part => part.Split('=')[0]), openPage); break;
                }
            }

            if (sections) return;
            var uses = book.Facts.Values.Where(fact => fact.Property.StartsWith("crafted/", StringComparison.Ordinal) && Split(fact.Value).Contains(subject)).Select(fact => fact.Subject);
            AddThings(capi, parts, Lang.Get("research:thing-usedfor"), uses, openPage);
            var sources = book.Facts.Values.Where(fact => (fact.Property == "drops" || fact.Property.StartsWith("drops/", StringComparison.Ordinal)) && Split(fact.Value).Contains(subject)).Select(fact => fact.Subject);
            AddThings(capi, parts, Lang.Get("research:thing-foundin"), sources, openPage);
        }

        /// <summary>What a library adds.</summary>
        protected virtual void AddMore(ICoreClientAPI capi, List<RichTextComponentBase> parts, ActionConsumable<string> openPage) { }

        static string[] Split(string value) => (value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries);

        internal static void AddText(ICoreClientAPI capi, List<RichTextComponentBase> parts, string text) =>
            parts.AddRange(VtmlUtil.Richtextify(capi, text + "\n", CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2)));

        internal static void AddThings(ICoreClientAPI capi, List<RichTextComponentBase> parts, string heading, IEnumerable<string> subjects, ActionConsumable<string> openPage)
        {
            var things = subjects.Distinct().Select(subject => Subjects.Resolve(capi.World, subject)).Where(thing => thing != null).Take(MaxUses).ToList();
            if (things.Count == 0) return;

            AddText(capi, parts, "<strong>" + heading + "</strong>");
            foreach (CollectibleObject thing in things)
            {
                parts.Add(new ItemstackTextComponent(capi, new ItemStack(thing), IconSize, 0, EnumFloat.Inline, stack => openPage(PageCodeForStack(stack))));
            }
            parts.Add(new ClearFloatTextComponent(capi, 14));
        }

        /// <summary>The facts that read as a sentence.</summary>
        internal IEnumerable<string> FactLines(ICoreClientAPI capi, bool tools = true)
        {
            var observations = ResearchSystem.Of(capi)?.Content.Observations ?? new();
            foreach (Fact fact in facts)
            {
                if (!fact.Property.StartsWith("observed/", StringComparison.Ordinal)) continue;
                // Older versions noted some things that aren't worth a note, such as that reeds burn
                ObservationDef observation = observations.Find(one => one.Code == fact.Property.Substring("observed/".Length));
                if (observation == null || observation.Fits(Stack.Collectible)) yield return Lang.Get(fact.Value);
            }

            Fact suits = facts.Find(fact => fact.Property == "suits");
            if (suits != null && tools) yield return DescribeTools(suits);

            Fact heat = facts.Find(fact => fact.Property == "heat");
            if (heat != null) yield return DescribeHeat(heat);

            Fact fuel = facts.Find(fact => fact.Property == "fuel");
            if (fuel != null)
            {
                string[] parts = fuel.Value.Split('/');
                yield return Lang.Get("research:thing-fuel", Lang.Get("research:fuel-heat-" + parts[0]), Lang.Get("research:fuel-time-" + parts[1]));
            }

            Fact eaten = facts.Find(fact => fact.Property == "eaten");
            if (eaten != null)
            {
                string[] parts = eaten.Value.Split('/');
                yield return Lang.Get("research:thing-eaten-" + parts[1], Lang.Get("foodcategory-" + parts[0].ToLowerInvariant()));
            }
            if (facts.Exists(fact => fact.Property == "harmful")) yield return Lang.Get("research:thing-harmful");
            if (facts.Exists(fact => fact.Property == "knapped")) yield return Lang.Get("research:thing-knapped");

            Fact alloy = facts.Find(fact => fact.Property == "alloyed");
            if (alloy != null)
            {
                yield return Lang.Get("research:thing-mix", string.Join(", ", Split(alloy.Value).Select(part =>
                {
                    string[] share = part.Split('=');
                    CollectibleObject metal = Subjects.Resolve(capi.World, share[0]);
                    return share[1] + "% " + (metal == null ? "?" : new ItemStack(metal).GetName());
                })));
            }

            foreach (Fact share in facts.Where(fact => fact.Property.StartsWith("share/", StringComparison.Ordinal)))
            {
                CollectibleObject metal = Subjects.Resolve(capi.World, share.Property.Substring("share/".Length));
                if (metal != null) yield return Lang.Get("research:thing-share", share.Low, share.High, new ItemStack(metal).GetName());
            }
        }

        public static string DescribeTools(Fact suits) => Lang.Get("research:thing-suits", string.Join(", ", Split(suits.Value).Select(tool => Lang.Get("research:tool-" + tool))));

        public static string DescribeHeat(Fact heat)
        {
            if (heat.Low != null && heat.High != null) return Lang.Get("research:heat-between", heat.Low, heat.High);
            if (heat.High != null) return Lang.Get("research:heat-below", heat.High);
            return Lang.Get("research:heat-above", heat.Low, Lang.Get("research:glow-" + GlowAt(heat.Low.Value)));
        }

        /// <summary>The colour the game draws hot things in (see ColorUtil.GetIncandescenceColorAsColor4f).</summary>
        public static string GlowAt(double temperature) =>
            temperature < 550 ? "none" : temperature < 700 ? "darkred" : temperature < 900 ? "red" : temperature < 1100 ? "orange" : temperature < 1300 ? "yellow" : "white";
    }
}

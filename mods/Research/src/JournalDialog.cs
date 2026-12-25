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
    public class JournalDialog : GuiDialogHandbook
    {
        public const string GuideCategory = "research-guide", ThingCategory = "stack", MakeCategory = "research-make";

        static readonly AccessTools.FieldRef<GuiDialogHandbook, List<GuiHandbookPage>> AllPages =
            AccessTools.FieldRefAccess<GuiDialogHandbook, List<GuiHandbookPage>>("allHandbookPages");

        public const string NewCategory = "research-new";
        /// <summary>The tab that leads out of the journal. It has no pages of its own.</summary>
        const string HandbookCategory = "research-handbook";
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

        public JournalDialog(ICoreClientAPI capi, ResearchContent content, Func<KnowledgeBook> book) : this(capi, () => CreatePages(capi, content, book())) { }

        protected JournalDialog(ICoreClientAPI capi, OnCreatePagesDelegate createPages) : base(capi, createPages, ComposePage) { }

        static List<GuiHandbookPage> CreatePages(ICoreClientAPI capi, ResearchContent content, KnowledgeBook book)
        {
            var pages = new List<GuiHandbookPage>();
            pages.AddRange(content.Pages.Where(page => page.IsUnlocked(book)).Select(page => new GuidePage(capi, page, book, true)));

            var recipes = ResearchSystem.Of(capi)?.Client?.Recipes;
            if (recipes != null) pages.AddRange(recipes.Known().Values.Select(makeable => new MakeablePage(capi, makeable, book.About(makeable.Example), book)).OrderBy(page => page.Title, StringComparer.CurrentCulture));

            // Everything the player has a fact about gets a page
            var things = book.Facts.Values
                .GroupBy(fact => fact.Subject)
                .Select(facts => (facts, collectible: Subjects.Resolve(capi.World, facts.Key)))
                .Where(entry => entry.collectible != null)
                // Leaves that grew and leaves that were placed, or the stages of a crop, are one thing to a player. What was found last stands for all.
                .GroupBy(entry => (entry.collectible.ItemClass, entry.collectible.Code.Domain, entry.collectible.FirstCodePart(), new ItemStack(entry.collectible).GetName()))
                .Select(same => same.OrderByDescending(entry => entry.facts.Max(fact => fact.Day)).ToList())
                .Select(same => ThingPage.TryMake(capi, same[0].collectible, same.SelectMany(entry => entry.facts).DistinctBy(fact => fact.Property).ToList(), book, same.Select(entry => entry.collectible).ToList()))
                .Where(page => page != null)
                .ToList();
            // Cattails in the bag and cattails by the water are two things with one name
            foreach (var same in things.GroupBy(page => page.Title).Where(same => same.Count() > 1).ToList())
                foreach (ThingPage page in same.Where(page => page.Stack.Block != null)) page.Specify();
            pages.AddRange(things.OrderBy(page => page.TextCacheTitle, StringComparer.CurrentCulture));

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

        /// <summary>Unlike the handbook's thousands of pages, these are few enough to build at once.</summary>
        protected override void loadEntries()
        {
            foreach (GuiHandbookPage page in AllPages(this)) page.Dispose();
            AllPages(this).Clear();
            pageNumberByPageCode.Clear();
            shownHandbookPages.Clear();
            LoadPages_Async();
            for (int i = 0; i < AllPages(this).Count; i++) if (AllPages(this)[i] is INewPage page) foreach (string code in page.Codes) pageNumberByPageCode.TryAdd(code, i);
            fresh = AllPages(this).Where(page => page is INewPage { IsNew: true }).ToHashSet();
            initOverviewGui();
        }

        // ---- Tabs ----

        /// <summary>The kind of thing a page is about, as the wiki sorts them, or what kind of page it is among the new ones.</summary>
        string PartOf(GuiHandbookPage page, string main) =>
            main == NewCategory ? page.CategoryCode : page is ThingPage thing && ResearchSystem.Of(capi)?.Client?.Families?.Of(thing.Stack) is WikiFamily family ? WikiFamilies.GroupOf(WikiFamilies.CategoryPrefix + family.Category) : "other";

        IEnumerable<GuiHandbookPage> PagesOf(string main) => AllPages(this).Where(page => !page.IsDuplicate && (main == NewCategory ? fresh?.Contains(page) == true : page.CategoryCode == main));

        /// <summary>What a tab is split up into. Nothing if its list is short.</summary>
        List<string> PartsOf(string main)
        {
            if (main == GuideCategory) return new();
            var pages = PagesOf(main).ToList();
            if (pages.Count <= LongList) return new();
            var there = pages.Select(page => PartOf(page, main)).ToHashSet();
            var order = main == NewCategory ? new[] { ThingCategory, GuideCategory, MakeCategory } : WikiFamilies.Groups.Select(group => group.Code).Append("other");
            var parts = order.Where(there.Contains).ToList();
            return parts.Count > 1 ? parts : new();
        }

        /// <summary>The tab to list for a code, which may have run out of pages or have been split up since.</summary>
        protected virtual string Resolve(string code)
        {
            string[] split = (code ?? NewCategory).Split('/');
            string main = split[0] is ThingCategory or MakeCategory or NewCategory ? split[0] : GuideCategory;
            if (main == NewCategory && !(fresh?.Count > 0)) main = GuideCategory;
            var parts = PartsOf(main);
            return parts.Count == 0 ? main : main + "/" + (split.Length > 1 && parts.Contains(split[1]) ? split[1] : parts[0]);
        }

        protected virtual bool Belongs(GuiHandbookPage page, string code)
        {
            string[] split = code.Split('/');
            return (split[0] == NewCategory ? fresh?.Contains(page) == true : page.CategoryCode == split[0]) && (split.Length == 1 || PartOf(page, split[0]) == split[1]);
        }

        /// <summary>Leaves only the pages of the open tab in the list.</summary>
        internal void Narrow()
        {
            currentCatgoryCode = Resolve(currentCatgoryCode);
            if (currentCatgoryCode != null) shownHandbookPages.RemoveAll(page => !Belongs((GuiHandbookPage)page, currentCatgoryCode));
            GuiElementFlatList list = overviewGui.GetFlatList("stacklist");
            list.CalcTotalHeight();
            overviewGui.GetScrollbar("scrollbar").SetHeights((float)listHeight, (float)list.insideBounds.fixedHeight);
        }

        bool Searching => !string.IsNullOrWhiteSpace(currentSearchText);

        protected override GuiTab[] genTabs(out int curTab)
        {
            string code = Resolve(currentCatgoryCode), open = code.Split('/')[0];
            var tabs = new List<GuiTab>();
            void Add(string main, string name)
            {
                var parts = main == open ? PartsOf(main) : new();
                tabs.Add(parts.Count > 0 ? new GroupTab { Name = name, CategoryCode = main, PaddingTop = tabs.Count == 0 ? 0 : 6 } : new HandbookTab { Name = name, CategoryCode = main, PaddingTop = tabs.Count == 0 ? 0 : 6 });
                foreach (string part in parts)
                {
                    string key = part switch { GuideCategory => "new-guides", ThingCategory => "new-things", MakeCategory => "new-make", _ => "group-" + part };
                    tabs.Add(new HandbookTab { Name = HandbookTabsPatch.Inside + Lang.Get("research:" + key), CategoryCode = main + "/" + part });
                }
            }
            if (fresh?.Count > 0)
            {
                // Only here is it told how many are left to read
                int count = fresh.Count(page => ((INewPage)page).IsNew);
                Add(NewCategory, count == 0 ? Lang.Get("research:tab-new") : Lang.Get("research:tab-news", Lang.Get("research:tab-new"), count));
            }
            Add(GuideCategory, Lang.Get("research:tab-guides"));
            Add(ThingCategory, Lang.Get("research:tab-things"));
            Add(MakeCategory, Lang.Get("research:tab-make"));
            if (ResearchSystem.Of(capi).Config.HandbookInJournal) tabs.Add(new HandbookTab { Name = Lang.Get("research:tab-handbook"), CategoryCode = HandbookCategory, PaddingTop = 26 });
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            curTab = HandbookTabsPatch.IndexOf(tabs.ToArray(), code);
            return tabs.ToArray();
        }

        protected override void OnTabClicked(int index, GuiTab tab)
        {
            // The vanilla version remembers the tab for the vanilla handbook, which has other ones
            string category = ((HandbookTab)tab).CategoryCode;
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

        public bool HasPage(string pageCode) => pageNumberByPageCode.ContainsKey(pageCode);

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
            base.OnGuiOpened();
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

        const double PageWidth = 500, TabsWidth = 200, SearchHeight = 30, Gap = 10, Bar = 20, Top = 18;

        /// <summary>The game's handbook has one window for the list and one for a page. The journal has both side by side, so this stands in for the first.</summary>
        [HarmonyPatch(typeof(GuiDialogHandbook), nameof(initOverviewGui))]
        static class OneWindowPatch
        {
            static bool Prefix(GuiDialogHandbook __instance)
            {
                if (__instance is not JournalDialog journal) return true;
                journal.Compose();
                return false;
            }
        }

        GuiHandbookPage Open => browseHistory.Count == 0 ? null : browseHistory.Peek().Page;

        /// <summary>Tabs, search and list on the left, and the page that was picked on the right.</summary>
        void Compose()
        {
            var search = overviewGui?.GetTextInput("searchField");
            bool typing = search == null || search.HasFocus;
            float scrolled = overviewGui?.GetScrollbar("scrollbar")?.CurrentYPosition ?? 0;

            // As much as the screen has room for
            double screenWidth = capi.Render.FrameWidth / RuntimeEnv.GUIScale, screenHeight = capi.Render.FrameHeight / RuntimeEnv.GUIScale;
            double width = GameMath.Clamp(screenWidth - TabsWidth - PageWidth - 130, 180, 270);
            listHeight = GameMath.Clamp(screenHeight - 70 - 170, 460, 640);
            double listTop = Top + SearchHeight + Gap, pageLeft = width + Bar + 3 * Gap, pageHeight = listHeight + SearchHeight + Gap;

            ElementBounds searchBounds = ElementBounds.Fixed(0, Top, width + Bar + Gap, SearchHeight);
            ElementBounds listBounds = ElementBounds.Fixed(3, listTop + 3, width, listHeight);
            ElementBounds listClip = listBounds.ForkBoundingParent(), listInset = ElementBounds.Fixed(0, listTop, width + 6, listHeight + 6);
            ElementBounds listBar = ElementBounds.Fixed(width + Gap, listTop, Bar, listHeight + 6);
            ElementBounds pageInset = ElementBounds.Fixed(pageLeft, Top, PageWidth + 12, pageHeight + 6);
            ElementBounds textBounds = ElementBounds.Fixed(pageLeft + 8, Top + 3, PageWidth, pageHeight);
            ElementBounds pageClip = textBounds.ForkBoundingParent();
            ElementBounds pageBar = ElementBounds.Fixed(pageLeft + PageWidth + 12 + 4, Top, Bar, pageHeight + 6);
            double right = pageLeft + PageWidth + 12 + 4 + Bar, under = Top + pageHeight + 6 + Gap;
            ElementBounds backBounds = ElementBounds.Fixed((int)pageLeft, (int)under).WithFixedPadding(20, 4);
            ElementBounds closeBounds = ElementBounds.Fixed(right - 110, under, 70, 21).WithFixedPadding(20, 4);

            ElementBounds inside = ElementBounds.Fill.WithFixedPadding(GuiStyle.ElementToDialogPadding);
            inside.BothSizing = ElementSizing.FitToChildren;
            ElementBounds readBounds = ElementBounds.Fixed(0, (int)under).WithFixedPadding(12, 4);
            inside.WithChildren(searchBounds, listInset, listBar, pageInset, pageBar, readBounds, backBounds, closeBounds);
            // The tabs stand out on the left, so the window moves over by half their width
            ElementBounds window = ElementStdBounds.AutosizedMainDialog.WithAlignment(EnumDialogArea.CenterFixed).WithFixedPosition(TabsWidth / 2, 50);

            currentCatgoryCode = Resolve(currentCatgoryCode);
            tabs = genTabs(out int current);
            foreach (GuiHandbookPage page in AllPages(this)) if (page is INewPage entry) entry.IsOpen = page == Open;

            GuiComposer gui = capi.Gui.CreateCompo("research-" + GetType().Name.ToLowerInvariant(), window)
                .AddShadedDialogBG(inside, true)
                .AddDialogTitleBar(DialogTitle, OnTitleBarClose)
                .AddVerticalTabs(tabs, ElementBounds.Fixed(-TabsWidth, 35, TabsWidth, listHeight), OnTabClicked, "verticalTabs")
                .BeginChildElements(inside)
                    .AddTextInput(searchBounds, FilterItemsBySearchText, CairoFont.WhiteSmallishText(), "searchField")
                    .AddInset(listInset, 3)
                    .BeginClip(listClip)
                        .AddFlatList(listBounds, Pick, shownHandbookPages, "stacklist")
                    .EndClip()
                    .AddVerticalScrollbar(OnNewScrollbarvalueOverviewPage, listBar, "scrollbar")
                    .AddInset(pageInset, 3)
                    .BeginClip(pageClip);
            if (Open != null) ComposePage(Open, gui, textBounds, OpenDetailPageFor);
            else gui.AddRichtext(Lang.Get("research:journal-pick"), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2), textBounds, "richtext");
            gui.EndClip()
                    .AddVerticalScrollbar(ScrollPage, pageBar, "pagescrollbar")
                    .AddIf(capi.IsSinglePlayer && !capi.OpenedToLan)
                        .AddToggleButton(Lang.Get("Pause game"), CairoFont.WhiteDetailText(), onTogglePause, ElementBounds.Fixed(right - 170, -15, 100, 22), "pausegame")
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

            gui.GetScrollbar("scrollbar").SetHeights((float)listHeight, (float)gui.GetFlatList("stacklist").insideBounds.fixedHeight);
            ScrollList(scrolled);
            gui.GetScrollbar("pagescrollbar").SetHeights((float)pageHeight, (float)gui.GetRichtext("richtext").Bounds.fixedHeight);
            float at = Open == null ? 0 : browseHistory.Peek().PosY;
            gui.GetScrollbar("pagescrollbar").CurrentYPosition = at;
            ScrollPage(gui.GetScrollbar("pagescrollbar").CurrentYPosition);
        }

        void ScrollList(float to)
        {
            GuiElementScrollbar bar = overviewGui.GetScrollbar("scrollbar");
            bar.CurrentYPosition = to;
            OnNewScrollbarvalueOverviewPage(bar.CurrentYPosition);
        }

        void ScrollPage(float to)
        {
            GuiElementRichtext text = overviewGui.GetRichtext("richtext");
            text.Bounds.fixedY = 3 - to;
            text.Bounds.CalcWorldBounds();
            if (browseHistory.Count > 0) browseHistory.Peek().PosY = to;
        }

        /// <summary>A click in the list.</summary>
        void Pick(int index)
        {
            // Not typing any more, so that the journal's key closes it again
            overviewGui.GetTextInput("searchField").OnFocusLost();
            Go((GuiHandbookPage)shownHandbookPages[index]);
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
            if (shownHandbookPages.Count == 0) return;
            int at = shownHandbookPages.FindIndex(page => page == Open);
            int to = at < 0 ? (by > 0 ? 0 : shownHandbookPages.Count - 1) : GameMath.Clamp(at + by, 0, shownHandbookPages.Count - 1);
            Reveal(to);
            Go((GuiHandbookPage)shownHandbookPages[to]);
        }

        /// <summary>Scrolls the list so that a row of it can be seen.</summary>
        void Reveal(int index)
        {
            GuiElementFlatList list = overviewGui.GetFlatList("stacklist");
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
            if (browseHistory.Count == 1 && !Open.IsDuplicate && !shownHandbookPages.Contains(Open))
            {
                currentSearchText = null;
                currentCatgoryCode = Resolve(TabOf(Open));
                Compose();
                FilterItems();
                Reveal(Math.Max(0, shownHandbookPages.IndexOf(Open)));
                return;
            }
            Compose();
        }

        protected virtual string TabOf(GuiHandbookPage page) => page.CategoryCode + "/" + PartOf(page, page.CategoryCode);

        public override bool OpenDetailPageFor(string pageCode)
        {
            if (!HasPage(pageCode))
            {
                // The full wiki is a thing of its own, and a click here doesn't lead there
                capi.TriggerIngameError(this, "research-unknown", Lang.Get("research:page-unknown"));
                return false;
            }
            capi.Gui.PlaySound("menubutton_press");
            GuiHandbookPage page = AllPages(this)[pageNumberByPageCode[pageCode]];
            bool other = page is ThingPage thing && thing.Show(pageCode);
            if (page == Open && other) initDetailGui();
            else Go(page);
            return true;
        }

        /// <summary>Makes a page for something the player hasn't found. It can be opened, but isn't listed, and is gone when the journal is made anew.</summary>
        public bool Visit(ItemStack stack)
        {
            if (ThingPage.TryMake(capi, stack.Collectible, new(), new KnowledgeBook()) is not ThingPage page) return false;
            page.Unlisted = true;
            AllPages(this).Add(page);
            pageNumberByPageCode[page.PageCode] = AllPages(this).Count - 1;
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
        public GuidePage(ICoreClientAPI capi, JournalPageDef def, KnowledgeBook book, bool links = false) : base(capi, def.Code, JournalDialog.GuideCategory, Lang.Get(def.Title), ComposeText(def, book, links && ResearchSystem.Of(capi).Config.HandbookInJournal)) { }

        static string ComposeText(JournalPageDef def, KnowledgeBook book, bool links)
        {
            var parts = new List<string>();
            foreach (JournalSection section in def.Sections)
            {
                if (section.IsUnlocked(book)) parts.Add(Lang.Get(section.Text));
                else if (section.Hint == section.Text) parts.Add(Lang.Get(section.Text));
                else if (section.Hint != null) parts.Add("<font color=\"#99c9f9\">" + Lang.Get(section.Hint) + "</font>");
            }

            if (links && def.Links.Count > 0) parts.Add("<strong>" + Lang.Get("research:page-links") + "</strong>\n" + string.Join("\n", def.Links.Select(link => "• " + WikiTopics.Link(link.Key, Lang.Get(link.Value)))));

            if (def.Process != null)
            {
                var attempts = book.Experiments.Where(entry => entry.Process == def.Process).Reverse().Take(20).ToList();
                if (attempts.Count > 0) parts.Add("<strong>" + Lang.Get("research:log-title") + "</strong>");
                parts.AddRange(attempts.Select(entry => Lang.Get("research:log-line", (int)entry.Day + 1, LabRules.Text(entry.Outcome, entry.Args))));
            }
            return string.Join("\n\n", parts);
        }
    }

    /// <summary>A row of the list.</summary>
    static class ListEntry
    {
        static readonly double[] Gold = { 0.98, 0.78, 0.3, 1 };
        static readonly int Yellow = ColorUtil.ToRgba(255, 255, 215, 40);

        /// <summary>The name, in gold if it is new, on two lines if it is long. What is open has a yellow frame.</summary>
        /// <param name="left">How far in the name starts.</param>
        public static void Draw(ICoreClientAPI capi, INewPage page, ref LoadedTexture texture, string title, double left, double x, double y, double width, double height)
        {
            if (texture == null)
            {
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

    /// <summary>What the player knows about one item or block.</summary>
    public class ThingPage : GuiHandbookItemStackPage, INewPage
    {
        const double IconSize = 40;
        const int MaxUses = 24;

        readonly List<Fact> facts;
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
        /// <summary>All things that go by this name here, such as the stages of a crop.</summary>
        IReadOnlyList<CollectibleObject> kinds = Array.Empty<CollectibleObject>();
        public virtual IEnumerable<string> Codes => kinds.Select(JournalNews.PageOf).Prepend(PageCode).Distinct();

        /// <summary>Turns to the very thing a link or a look was about. Returns whether that is another than before.</summary>
        public bool Show(string code)
        {
            if (kinds.FirstOrDefault(kind => JournalNews.PageOf(kind) == code) is not CollectibleObject wanted || wanted == Stack.Collectible) return false;
            Stack = new ItemStack(wanted);
            dummySlot.Itemstack = Stack;
            return true;
        }

        /// <summary>The page is laid out in full, rather than as a plain list of findings.</summary>
        public bool IsWhole { get; private set; }
        /// <summary>Only looked up, not found.</summary>
        public bool Unlisted;
        public override bool IsDuplicate => Unlisted || base.IsDuplicate;

        /// <summary>Null for the few things, such as a bowl with a meal, that the game can't describe without what is in them.</summary>
        public static ThingPage TryMake(ICoreClientAPI capi, CollectibleObject thing, List<Fact> facts, KnowledgeBook book, List<CollectibleObject> kinds = null)
        {
            try
            {
                return new ThingPage(capi, new ItemStack(thing), facts, book) { kinds = (IReadOnlyList<CollectibleObject>)kinds ?? Array.Empty<CollectibleObject>() };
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
            string name = Stack.GetName();
            return name.Contains(':') && ResearchSystem.Of(Api)?.Client?.Families?.Of(Stack)?.Title is string family ? family : name;
        }

        ICoreAPI Api { get; }

        public override void RenderListEntryTo(ICoreClientAPI capi, float dt, double x, double y, double cellWidth, double cellHeight)
        {
            double size = GuiElement.scaled(25), middle = y - GuiElement.scaled(8) + cellHeight / 2;
            capi.Render.RenderItemstackToGui(dummySlot, x + GuiElement.scaled(24), middle, 100, (float)size, ColorUtil.WhiteArgb, true, false, false);
            ListEntry.Draw(capi, this, ref Texture, Title, 48, x, y, cellWidth, cellHeight);
        }

        /// <summary>The journal's page of this thing, or null for the plain list of findings that a library shows.</summary>
        protected virtual RichTextComponentBase[] WholePage(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            ResearchClient client = ResearchSystem.Of(capi)?.Client;
            if (client == null) return null;
            try
            {
                var findings = new List<RichTextComponentBase>();
                AddFindings(capi, findings, openPage, client.Recipes.WaysTo(Stack).Count > 0);
                Action wiki = client.WikiPageOf(Stack);
                return new JournalPage(capi, client.Recipes, client.Families, client.InJournal, openPage, client.Visit, new HowToGet(capi, client.Recipes, client.Families, client.Topics.Creatures)).Compose(Stack, Intro(capi, openPage), FactLines(capi, Stack.Block == null), findings, wiki);
            }
            catch (Exception e)
            {
                capi.Logger.Error("[research] Could not make the journal page of {0}: {1}", Stack.Collectible.Code, e);
                return null;
            }
        }

        /// <summary>Picture, name and description, as the game writes them.</summary>
        List<RichTextComponentBase> Intro(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            ItemStack[] all = ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks");
            var intro = all == null ? new() : Wiki.TakeApart(base.GetPageText(capi, all, openPage)).Intro;
            if (intro.Count > 0 && !Title.Contains(':')) return intro;
            return new()
            {
                new ItemstackTextComponent(capi, Stack, 100, 10, EnumFloat.Left),
                new RichTextComponent(capi, Title + "\n", CairoFont.WhiteSmallishText())
            };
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
                new RichTextComponent(capi, Stack.GetName() + "\n", CairoFont.WhiteSmallishText())
            };

            var lines = FactLines(capi).ToList();
            AddText(capi, parts, lines.Count > 0 ? string.Join("\n", lines) : Lang.Get("research:thing-nothing"));
            parts.Add(new ClearFloatTextComponent(capi, 14));

            AddFindings(capi, parts, openPage);
            AddMore(capi, parts, openPage);
            return parts.ToArray();
        }

        /// <param name="recipesShown">Whether the page has the recipes already. Null on a page without recipes and uses.</param>
        void AddFindings(ICoreClientAPI capi, List<RichTextComponentBase> parts, ActionConsumable<string> openPage, bool? recipesShown = null)
        {
            string subject = Subjects.Of(Stack);
            foreach (Fact fact in facts.OrderBy(fact => fact.Property, StringComparer.Ordinal))
            {
                string group = fact.Property.Split('/')[0], variant = fact.Property.Substring(group.Length).TrimStart('/');
                switch (group)
                {
                    case "crafted": if (recipesShown != true) AddThings(capi, parts, Lang.Get("research:thing-crafted"), Split(fact.Value), openPage); break;
                    case "madefrom": AddThings(capi, parts, Lang.Get("research:thing-madefrom-" + variant), Split(fact.Value), openPage); break;
                    case "becomes": AddThings(capi, parts, Lang.Get("research:thing-becomes-" + variant), Split(fact.Value), openPage); break;
                    case "drops": if (recipesShown == null || Stack.Block == null || Collecting.For(capi, Stack) == null) AddThings(capi, parts, Lang.Get(variant.Length == 0 ? "research:thing-drops" : "research:thing-drops-tool", Lang.Get("research:tool-" + variant)), Split(fact.Value), openPage); break;
                    case "alloyed": AddThings(capi, parts, Lang.Get("research:thing-alloyed"), Split(fact.Value).Select(part => part.Split('=')[0]), openPage); break;
                }
            }

            var uses = book.Facts.Values.Where(fact => fact.Property.StartsWith("crafted/", StringComparison.Ordinal) && Split(fact.Value).Contains(subject)).Select(fact => fact.Subject);
            if (recipesShown == null) AddThings(capi, parts, Lang.Get("research:thing-usedfor"), uses, openPage);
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

    /// <summary>Something the player has held everything for. Shows the page of the thing.</summary>
    public class MakeablePage : ThingPage
    {
        readonly string code, title;
        public override string PageCode => code;
        public override string CategoryCode => JournalDialog.MakeCategory;
        public override string Title => title;

        public MakeablePage(ICoreClientAPI capi, Makeable makeable, List<Fact> facts, KnowledgeBook book) : base(capi, makeable.Example, facts, book)
        {
            code = JournalNews.MakePrefix + makeable.Family.Key;
            title = makeable.Family.Title;
            TextCacheTitle = title.ToSearchFriendly();
        }
    }
}

using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// The library as a wiki: a page for everything its readers came across, sorted, searchable and linked to each other.
    /// It shows what the library holds, not what the reader happens to know.
    /// </summary>
    public class LibraryDialog : JournalDialog
    {
        const double ReadingRange = 6;

        readonly Shelf shelf;
        readonly Action<StudyPacket> study;

        /// <summary>What lies open. Its own object, because the handbook asks for its pages before this dialog is fully made.</summary>
        class Shelf { public LibraryPacket Open = new() { Library = new Library() }; }

        public override string DialogTitle => Lang.Get("research:library-title");
        // The journal key opens the journal, also from here
        public override string ToggleKeyCombinationCode => null;

        public LibraryDialog(ICoreClientAPI capi, ResearchContent content, Action<StudyPacket> study) : this(capi, content, study, new Shelf()) { }

        LibraryDialog(ICoreClientAPI capi, ResearchContent content, Action<StudyPacket> study, Shelf shelf)
            : base(capi, () => LibraryPages.Create(capi, content, shelf.Open).ToList<IFlatListItem>())
        {
            this.shelf = shelf;
            this.study = study;
        }

        // Its tabs are its own
        protected override string Resolve(string code) => code;
        protected override string TabOf(GuiHandbookPage page) => page.CategoryCode;
        protected override bool Belongs(GuiHandbookPage page, string code) => page.CategoryCode == code;

        protected override GuiTab[] genTabs(out int curTab)
        {
            var tabs = new List<HandbookTab>
            {
                new() { Name = Lang.Get("research:library-tab-topics"), CategoryCode = GuideCategory },
                new() { Name = Lang.Get("research:tab-all"), CategoryCode = null }
            };
            tabs.AddRange(ResearchSystem.Of(capi).Content.Categories.Select(category => new HandbookTab { Name = Lang.Get(category.Title), CategoryCode = LibraryPages.CategoryPrefix + category.Code }));
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            curTab = Math.Max(0, tabs.FindIndex(tab => tab.CategoryCode == currentCatgoryCode));
            return tabs.ToArray();
        }

        public void Show(LibraryPacket library)
        {
            if (IsOpened()) TryClose();
            shelf.Open = library;
            currentCatgoryCode = GuideCategory;
            MarkOutdated();
            TryOpen();
        }

        protected override void initDetailGui()
        {
            base.initDetailGui();
            // Reading a page teaches what is on it
            if (browseHistory.Peek().Page is LibraryThingPage thing) study(new StudyPacket { Desk = shelf.Open.Desk, Subject = Subjects.Of(thing.Stack) });
            else if (browseHistory.Peek().Page is LibraryTopicPage topic) study(new StudyPacket { Desk = shelf.Open.Desk, Page = topic.TopicCode });
        }

        public override void OnFinalizeFrame(float dt)
        {
            base.OnFinalizeFrame(dt);
            BlockPos desk = shelf.Open.Desk;
            if (IsOpened() && desk != null && capi.World.Player.Entity.Pos.SquareDistanceTo(desk.X + 0.5, desk.Y + 0.5, desk.Z + 0.5) > ReadingRange * ReadingRange) capi.Event.EnqueueMainThreadTask(() => TryClose(), "closelibrary");
        }
    }

    /// <summary>Works out what stands on the library's pages. The words and links are made here, away from the window, so the self test can read them.</summary>
    public static class LibraryPages
    {
        public const string CategoryPrefix = "library-";
        public const string AboutCode = "library-about", QuestionsCode = "library-questions";

        public static List<GuiHandbookPage> Create(ICoreClientAPI capi, ResearchContent content, LibraryPacket open)
        {
            Library library = open.Library;
            var things = library.Book.Facts.Values
                .GroupBy(fact => fact.Subject)
                .Select(facts => (facts: facts.ToList(), collectible: Subjects.Resolve(capi.World, facts.Key)))
                .Where(entry => entry.collectible != null)
                .ToList();

            var pages = new List<GuiHandbookPage>
            {
                new TextPage(capi, AboutCode, JournalDialog.GuideCategory, Lang.Get("research:library-about-title"), About(open, things.Count)),
                new TextPage(capi, QuestionsCode, JournalDialog.GuideCategory, Lang.Get("research:library-questions-title"), OpenQuestions(content, library.Book, things.Select(entry => entry.collectible)))
            };
            pages.AddRange(content.Pages.Where(page => page.IsUnlocked(library.Book)).Select(page => new LibraryTopicPage(capi, page, library.Book)));
            pages.AddRange(things.Select(entry => new LibraryThingPage(capi, new ItemStack(entry.collectible), entry.facts, library, content)).OrderBy(page => page.TextCacheTitle, StringComparer.CurrentCulture));
            return pages;
        }

        public static string LinkTo(CollectibleObject thing)
        {
            var stack = new ItemStack(thing);
            return "<a href=\"handbook://" + GuiHandbookItemStackPage.PageCodeForStack(stack) + "\">" + stack.GetName() + "</a>";
        }

        public static string LinkTo(JournalPageDef page) => "<a href=\"handbook://research-" + page.Code + "\">" + Lang.Get(page.Title) + "</a>";

        public static string About(LibraryPacket open, int things)
        {
            Library library = open.Library;
            var lines = new List<string>
            {
                Lang.Get("research:library-about-1"),
                Lang.Get("research:library-about-count", things, library.Credits.Count, open.Shelves)
            };
            if (open.Added > 0) lines.Add(Lang.Get("research:library-added", open.Added));
            var authors = library.Credits.Values.GroupBy(credit => credit.Author ?? "?").OrderByDescending(group => group.Count()).Take(12)
                .Select(group => Lang.Get("research:library-about-author", group.Key, group.Count()));
            lines.Add("<strong>" + Lang.Get("research:library-about-authors") + "</strong>\n" + string.Join("\n", authors));
            lines.Add("<a href=\"handbook://research-" + QuestionsCode + "\">" + Lang.Get("research:library-questions-title") + "</a>");
            return string.Join("\n\n", lines);
        }

        // ---- Questions ----

        /// <summary>What could still be found out about a thing.</summary>
        public static IEnumerable<string> QuestionsAbout(ResearchContent content, KnowledgeBook book, string subject)
        {
            foreach (QuestionDef question in content.Questions)
            {
                if (question.IsOpen(book, subject)) yield return Lang.Get(question.Text);
            }
            foreach (LabTestDef test in content.Tests.Where(test => test.Kind == LabTestDef.Mix && (test.Part == subject || test.Rest == subject)))
            {
                // Only once both metals are known, or the question would give the other one away
                if (!book.Matches(test.Alloy + "|share/*") && book.Matches(test.Part + "|*") && book.Matches(test.Rest + "|*")) yield return Lang.Get("research:question-mix");
            }
        }

        public static string OpenQuestions(ResearchContent content, KnowledgeBook book, IEnumerable<CollectibleObject> things)
        {
            var byQuestion = things.SelectMany(thing => QuestionsAbout(content, book, Subjects.Of(thing)).Select(question => (question, thing)))
                .GroupBy(pair => pair.question, pair => LinkTo(pair.thing))
                .Select(group => "<strong>" + group.Key + "</strong>\n" + string.Join(", ", group.Distinct().OrderBy(link => link, StringComparer.CurrentCulture)));
            string all = string.Join("\n\n", byQuestion);
            return Lang.Get(all.Length > 0 ? "research:library-questions-1" : "research:library-questions-none") + "\n\n" + all;
        }

        // ---- Links between pages ----

        /// <summary>Topics that have something to say about this thing.</summary>
        public static IEnumerable<JournalPageDef> TopicsAbout(ResearchContent content, KnowledgeBook book, string subject)
        {
            var keys = book.Facts.Values.Where(fact => fact.Subject == subject).Select(fact => fact.Key).ToList();
            return content.Pages.Where(page => page.IsUnlocked(book) && page.Sections.SelectMany(section => section.When).Any(pattern => keys.Any(key => WildcardUtil.Match(pattern, key))));
        }

        /// <summary>Things whose findings a topic builds on.</summary>
        public static IEnumerable<string> ThingsIn(JournalPageDef page, KnowledgeBook book) =>
            book.Facts.Values.Where(fact => page.Sections.SelectMany(section => section.When).Any(pattern => WildcardUtil.Match(pattern, fact.Key))).Select(fact => fact.Subject).Distinct();

        /// <summary>Alloys this metal goes into, as far as anyone found out.</summary>
        public static IEnumerable<string> AlloysWith(KnowledgeBook book, string subject) =>
            book.Facts.Values.Where(fact => fact.Property == "share/" + subject || (fact.Property == "alloyed" && fact.Value?.Split(',').Any(part => part.Split('=')[0] == subject) == true)).Select(fact => fact.Subject).Distinct();

        /// <summary>Known things of the same kind, such as other nuggets.</summary>
        public static IEnumerable<string> Siblings(IWorldAccessor world, KnowledgeBook book, CollectibleObject thing) =>
            book.Facts.Values.Select(fact => fact.Subject).Distinct().Where(subject => Subjects.Resolve(world, subject) is CollectibleObject other && other != thing
                && other.ItemClass == thing.ItemClass && other.Code.Domain == thing.Code.Domain && other.FirstCodePart() == thing.FirstCodePart());

        /// <summary>Test bars poured with this metal, or on the way to this alloy.</summary>
        public static List<string> TestBars(ResearchContent content, KnowledgeBook book, string subject) =>
            content.Tests.Where(test => test.Kind == LabTestDef.Mix && (test.Alloy == subject || test.Part == subject || test.Rest == subject))
                .SelectMany(test => book.Experiments.Where(entry => entry.Process == test.Process))
                .Reverse().Take(20).Select(entry => Lang.Get("research:log-line", (int)entry.Day + 1, LabRules.Text(entry.Outcome, entry.Args))).ToList();

        public static string CategoryOf(ResearchContent content, CollectibleObject thing) =>
            CategoryPrefix + (content.Categories.Find(category => category.Fits(thing))?.Code ?? "");

        public static string CreditLine(Library library, IEnumerable<Fact> facts)
        {
            var credits = facts.Select(fact => library.Credits.Get(fact.Key)).Where(credit => credit != null).OrderBy(credit => credit.Day).ToList();
            if (credits.Count == 0) return null;
            var authors = credits.Select(credit => credit.Author).Distinct().ToList();
            return Lang.Get("research:library-written", string.Join(", ", authors), (int)credits[0].Day + 1);
        }

        /// <summary>The grid layouts behind a "made from" finding. Shows only ingredients that were really used.</summary>
        public static IEnumerable<(GridRecipe recipe, ItemStack[] used)> LayoutsFor(IWorldAccessor world, string subject, Fact crafted)
        {
            var used = (crafted.Value ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(part => Subjects.Resolve(world, part)).Where(thing => thing != null).Select(thing => new ItemStack(thing)).ToArray();
            if (used.Length == 0) yield break;
            foreach (GridRecipe recipe in world.GridRecipes)
            {
                if (recipe.Output?.ResolvedItemStack?.Collectible is not CollectibleObject made || Subjects.Of(made) != subject || recipe.ResolvedIngredients == null) continue;
                var needed = recipe.ResolvedIngredients.Where(ingredient => ingredient != null).ToList();
                if (needed.All(ingredient => used.Any(stack => ingredient.SatisfiesAsIngredient(stack, false))) && used.All(stack => needed.Any(ingredient => ingredient.SatisfiesAsIngredient(stack, false)))) yield return (recipe, used);
            }
        }
    }

    /// <summary>A topic, followed by the things it is about.</summary>
    public class LibraryTopicPage : GuidePage
    {
        readonly JournalPageDef topic;
        readonly KnowledgeBook book;
        public string TopicCode => topic.Code;

        public LibraryTopicPage(ICoreClientAPI capi, JournalPageDef topic, KnowledgeBook book) : base(capi, topic, book)
        {
            this.topic = topic;
            this.book = book;
        }

        protected override IEnumerable<RichTextComponentBase> More(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            var parts = new List<RichTextComponentBase>();
            ThingPage.AddThings(capi, parts, Lang.Get("research:library-things"), LibraryPages.ThingsIn(topic, book), openPage);
            return parts;
        }
    }

    /// <summary>Everything a library holds about one thing, with links onward.</summary>
    public class LibraryThingPage : ThingPage
    {
        const double GridSize = 40;
        const int MaxLayouts = 3;

        readonly List<Fact> facts;
        readonly Library library;
        readonly ResearchContent content;
        readonly string category;

        public override string CategoryCode => category;

        /// <summary>A library holds what its people found out, and no more.</summary>
        protected override RichTextComponentBase[] WholePage(ICoreClientAPI capi, ActionConsumable<string> openPage) => null;

        public LibraryThingPage(ICoreClientAPI capi, ItemStack stack, List<Fact> facts, Library library, ResearchContent content) : base(capi, stack, facts, library.Book)
        {
            this.facts = facts;
            this.library = library;
            this.content = content;
            category = LibraryPages.CategoryOf(content, stack.Collectible);
        }

        protected override void AddMore(ICoreClientAPI capi, List<RichTextComponentBase> parts, ActionConsumable<string> openPage)
        {
            string subject = Subjects.Of(Stack);
            KnowledgeBook book = library.Book;

            foreach (var (recipe, used) in facts.Where(fact => fact.Property.StartsWith("crafted/", StringComparison.Ordinal)).SelectMany(fact => LibraryPages.LayoutsFor(capi.World, subject, fact)).DistinctBy(layout => layout.recipe).Take(MaxLayouts))
            {
                var resolved = SlideshowGridRecipeTextComponent.ResolveRecipes(capi, new[] { recipe }, used, new Random(123));
                if (resolved.Count == 0) continue;
                AddText(capi, parts, "<strong>" + Lang.Get("research:library-layout") + "</strong>");
                parts.Add(new SlideshowGridRecipeTextComponent(capi, resolved, GridSize, EnumFloat.Inline, stack => openPage(PageCodeForStack(stack)), used));
                parts.Add(new ClearFloatTextComponent(capi, 14));
            }

            AddThings(capi, parts, Lang.Get("research:library-alloys"), LibraryPages.AlloysWith(book, subject), openPage);
            AddList(capi, parts, "research:library-bars", LibraryPages.TestBars(content, book, subject));
            AddList(capi, parts, "research:library-open", LibraryPages.QuestionsAbout(content, book, subject));
            AddList(capi, parts, "research:library-topics", LibraryPages.TopicsAbout(content, book, subject).Select(LibraryPages.LinkTo));
            AddThings(capi, parts, Lang.Get("research:library-siblings"), LibraryPages.Siblings(capi.World, book, Stack.Collectible), openPage);

            string credit = LibraryPages.CreditLine(library, facts);
            if (credit != null) AddText(capi, parts, "<font color=\"#a89f91\"><i>" + credit + "</i></font>");
        }

        static void AddList(ICoreClientAPI capi, List<RichTextComponentBase> parts, string heading, IEnumerable<string> lines)
        {
            var all = lines.ToList();
            if (all.Count > 0) AddText(capi, parts, "<strong>" + Lang.Get(heading) + "</strong>\n" + string.Join("\n", all) + "\n");
        }
    }
}

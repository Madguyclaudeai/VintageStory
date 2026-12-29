using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>The local player's copy of their knowledge, the journal keys and the symbol that shows there is something new.</summary>
    public class ResearchClient
    {
        readonly ICoreClientAPI capi;
        readonly ResearchSystem system;
        readonly IClientNetworkChannel channel;
        JournalDialog journal;
        LibraryDialog library;
        public WikiTopics Topics { get; }
        public WikiFamilies Families { get; }
        public KnownRecipes Recipes { get; }
        JournalSymbol symbol;
        InventoryPage inventoryPage;
        Bookmarks bookmarks;
        public Bookmarks Bookmarks => bookmarks ??= new Bookmarks(() => Book, Families, packet => channel?.SendPacket(packet));
        /// <summary>What <see cref="JournalNews"/> found, or null to look again.</summary>
        Dictionary<string, double> news;

        public KnowledgeBook Book { get; private set; } = new();
        /// <summary>Goes up whenever the book changes.</summary>
        public int Version { get; private set; }

        public ResearchClient(ICoreClientAPI capi, ResearchSystem system, IClientNetworkChannel channel)
        {
            this.capi = capi;
            this.system = system;
            this.channel = channel;
            channel.SetMessageHandler<KnowledgePacket>(OnKnowledge);
            channel.SetMessageHandler<LibraryPacket>(OnLibrary);

            Topics = new WikiTopics(capi);
            Families = new WikiFamilies(capi);
            Topics.Families = Families;
            Recipes = new KnownRecipes(capi, Families);
            Families.Sorted += Outdate;
            channel.SetMessageHandler<CreaturePacket>(packet => Topics.SetNature(packet));
            capi.ModLoader.GetModSystem<ModSystemSurvivalHandbook>().OnInitCustomPages += Topics.AddPages;

            // The handbook collects its things once the level is there
            capi.Event.BlockTexturesLoaded += () => WikiIncluded.Apply(capi);
            capi.Event.LevelFinalize += TakeOverHandbook;
            capi.ChatCommands.Create("journaltab").WithDescription(Lang.Get("research:cmd-journaltab")).WithArgs(capi.ChatCommands.Parsers.WordRange("tab", "inventory", "character"), capi.ChatCommands.Parsers.OptionalBool("on")).HandleWith(SetTab);
            capi.ChatCommands.Create("wikisorting").WithDescription(Lang.Get("research:cmd-sorting")).HandleWith(_ => WriteSorting());
        }

        TextCommandResult WriteSorting()
        {
            if (!WikiSorting.IsShown(capi)) return TextCommandResult.Error(Lang.Get("research:sorting-off"));
            if (!Families.Ready) return TextCommandResult.Error(Lang.Get("research:sorting-wait"));
            string path = System.IO.Path.Combine(GamePaths.Logs, "wiki-sorting.csv");
            try { return TextCommandResult.Success(Lang.Get("research:sorting-written", WikiSorting.Write(path, Families), path)); }
            // Such as when a spreadsheet has it open
            catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException) { return TextCommandResult.Error(Lang.Get("research:sorting-failed", path)); }
        }

        /// <summary>The journal stands in for the handbook, except in creative and spectator mode.</summary>
        bool JournalActive =>
            system.Config.ReplaceHandbook && capi.World.Player?.WorldData.CurrentGameMode is EnumGameMode.Survival or EnumGameMode.Guest;

        // ---- Learning ----

        void OnKnowledge(KnowledgePacket packet)
        {
            Version++;
            if (packet.Config != null)
            {
                system.Config = packet.Config;
                Book = new KnowledgeBook { Experiments = packet.Experiments ?? new(), LastLooked = packet.LastLooked, Opened = packet.Opened ?? new(), LastVisit = packet.LastVisit, Bookmarks = packet.Bookmarks ?? new() };
                foreach (Fact fact in packet.Facts ?? new()) Book.Facts[fact.Key] = fact;
                Recipes.Clear();
                foreach (Fact fact in Book.Facts.Values) Hold(fact);
                Outdate();
                return;
            }

            foreach (Fact fact in packet.Facts ?? new())
            {
                Book.Facts[fact.Key] = fact;
                Hold(fact);
            }
            foreach (ExperimentEntry entry in packet.Experiments ?? new()) Book.Record(entry);
            Outdate();
        }

        internal void Outdate()
        {
            news = null;
            journal?.MarkOutdated();
            bookmarks?.Outdate();
            inventoryPage?.Outdate();
            tabCategories = null;
        }

        /// <summary>Whether the player's class can use a recipe. The game asks the same way when something is made.</summary>
        bool IsAllowed(IRecipeBase recipe)
        {
            if (string.IsNullOrEmpty((recipe as RecipeBase)?.RequiresTrait)) return true;
            var slots = Enumerable.Range(0, 9).Select(_ => (ItemSlot)new DummySlot()).ToArray();
            return capi.Event.TriggerMatchesRecipe(capi.World.Player, recipe, slots) && (recipe is not GridRecipe grid || capi.Event.TriggerMatchesRecipe(capi.World.Player, grid, slots, 3));
        }

        /// <summary>The wiki's pages that aren't about a thing. The journal shares them.</summary>
        public List<GuiHandbookPage> WikiPages { get; set; }

        /// <summary>The journal's pages with something new on them.</summary>
        public Dictionary<string, double> News => news ??= JournalNews.Of(capi.World, Book, system.Content, Recipes);

        /// <summary>Whether something new was written in since the journal was last open.</summary>
        bool HasNews => News.Values.Any(day => day > (Book.LastVisit ?? -1));

        /// <param name="page">The page that was opened, or null for the journal as such.</param>
        void Look(string page, bool all = false)
        {
            var look = new LookedPacket { Day = Book.NewestDay, Page = page, All = all };
            Book.Look(look);
            channel.SendPacket(look);
            news = null;
        }

        void Hold(Fact fact)
        {
            if (fact.Property == "handled" && Subjects.Resolve(capi.World, fact.Subject) is CollectibleObject thing) Recipes.Hold(thing, fact.Day);
        }

        /// <summary>The key as the player has it set.</summary>
        string JournalKey => capi.Input.GetHotKeyByCode("handbook")?.CurrentMapping?.ToString() ?? "H";

        void OnLibrary(LibraryPacket packet)
        {
            if (packet.Problem != null)
            {
                capi.TriggerIngameError(this, "research-library", Lang.Get(packet.Problem));
                return;
            }
            library.Show(packet);
            if (packet.Added > 0) capi.TriggerIngameDiscovery(this, "research-library", Lang.Get("research:library-added", packet.Added));
        }

        // ---- The inventory as a tab ----

        internal const string InventoryKey = "inventorydialog";
        const string CharacterKey = "characterdialog", CharacterSetting = "research-charactertab", InventorySetting = "research-inventorytab", InventoryComposer = "maininventory";

        /// <summary>It could not be laid out, so the game's own window is used until the next start.</summary>
        internal bool InventoryFailed;

        /// <summary>Whether the inventory is a tab of the journal, rather than the game's own window. Each player sets this for themselves.</summary>
        public bool InventoryInJournal => !InventoryFailed && JournalActive && IsSet(InventorySetting);
        bool IsSet(string setting) => !capi.Settings.Bool.Exists(setting) || capi.Settings.Bool[setting];

        GuiDialog Inventory => capi.Gui.LoadedGuis.Find(dialog => dialog.ToggleKeyCombinationCode == InventoryKey);

        TextCommandResult SetTab(TextCommandCallingArgs args)
        {
            if ((string)args[0] == "character")
            {
                bool shown = args.Parsers[1].IsMissing ? !IsSet(CharacterSetting) : (bool)args[1];
                if (Character?.IsOpened() == true) Character.TryClose();
                capi.Settings.Bool[CharacterSetting] = shown;
                journal?.MarkOutdated();
                return TextCommandResult.Success(Lang.Get(!shown ? "research:charactertab-off" : InventoryInJournal ? "research:charactertab-on" : "research:charactertab-needs"));
            }
            bool on = args.Parsers[1].IsMissing ? !InventoryInJournal : (bool)args[1];
            if (Inventory?.IsOpened() == true) Inventory.TryClose();
            capi.Settings.Bool[InventorySetting] = on;
            journal?.MarkOutdated();
            return TextCommandResult.Success(Lang.Get(on ? "research:inventorytab-on" : "research:inventorytab-off"));
        }

        internal GuiComposer ComposeInventory(GuiDialog dialog, IInventory bags, IInventory crafting)
        {
            inventoryPage ??= new InventoryPage(capi, new CraftNow(capi, Recipes, Families, IsAllowed), Bookmarks, Open)
            {
                Tabs = InventoryTabs,
                TabClicked = category => capi.Event.EnqueueMainThreadTask(() => LeaveInventory(category), "openjournaltab")
            };
            inventoryPage.Relayout = () => capi.Event.EnqueueMainThreadTask(LayOutInventory, "layoutinventory");
            inventoryPage.Facing = facing;
            inventoryPage.Shown = () => { if (facing) characterPage.Follow(); };
            inventoryPage.Pressed = args =>
            {
                if (!facing || capi.Input.GetHotKeyByCode(InventoryKey)?.DidPress(args, capi.World, capi.World.Player, true) != true) return false;
                capi.Event.EnqueueMainThreadTask(TurnToInventory, "turntoinventory");
                return true;
            };
            GuiComposer gui = inventoryPage.Compose(bags, crafting, packet => capi.Network.SendPacketClient(packet), () => dialog.TryClose());
            gui.Enabled = journal?.IsOpened() != true;
            return gui;
        }

        void LayOutInventory()
        {
            if (Inventory is not GuiDialog dialog || !dialog.IsOpened()) return;
            HarmonyLib.AccessTools.Method(dialog.GetType(), "ComposeGui").Invoke(dialog, new object[] { false });
            UncoverInventory();
        }

        // ---- The character as a tab, across from the bags ----

        CharacterPage characterPage;
        GuiDialog characterSeen, inventorySeen;
        /// <summary>The character is on the right page. The bags were opened for it. It was there before the journal was opened over it.</summary>
        bool facing, openedBags, covered;

        /// <summary>It could not be laid out, so the game's own window is used until the next start.</summary>
        internal bool CharacterFailed;

        /// <summary>For parts of the game that don't know the API.</summary>
        internal static ResearchClient Current { get; private set; }

        GuiDialogCharacterBase Character => capi.Gui.LoadedGuis.Find(dialog => dialog is GuiDialogCharacterBase) as GuiDialogCharacterBase;
        public bool CharacterInJournal => !CharacterFailed && InventoryInJournal && IsSet(CharacterSetting) && CharacterPage.Fits(capi) && Inventory != null;
        internal CharacterPage CharacterInBook => facing ? characterPage : null;

        /// <summary>Called when the game lays out its character window. Returns false to leave that to the game.</summary>
        internal bool ComposeCharacter(GuiDialogCharacterBase dialog)
        {
            if (!CharacterInJournal || dialog != Character)
            {
                facing = false;
                return false;
            }
            try
            {
                if (characterSeen != dialog)
                {
                    characterSeen = dialog;
                    characterPage = new CharacterPage(capi, dialog, () => inventoryPage.RightPage);
                    dialog.OnClosed += OnCharacterClosed;
                }
                GuiDialog bags = Inventory;
                if (inventorySeen != bags)
                {
                    inventorySeen = bags;
                    bags.OnClosed += () => { if (facing) characterSeen.TryClose(); };
                }
                if (!facing)
                {
                    facing = true;
                    if (journal.IsOpened()) journal.TryClose();
                    openedBags = !bags.IsOpened();
                    if (openedBags) bags.TryOpen(); else LayOutInventory();
                    if (InventoryFailed) throw new InvalidOperationException("there is no inventory page");
                }
                characterPage.Compose();
                OrderCharacter();
                return true;
            }
            catch (Exception e)
            {
                capi.Logger.Error("[research] Could not lay out the character page: {0}", e);
                CharacterFailed = true;
                facing = false;
                LayOutInventory();
                return false;
            }
        }

        internal void OrderCharacter()
        {
            if (!facing) return;
            CharacterPage.Order(capi.Gui.OpenedGuis, characterSeen, inventorySeen);
            CharacterPage.Order(capi.Gui.LoadedGuis, characterSeen, inventorySeen);
        }

        void OnCharacterClosed()
        {
            if (!facing) return;
            facing = false;
            if (covered) return;
            if (openedBags) inventorySeen.TryClose(); else LayOutInventory();
        }

        /// <summary>From the character to the list of what can be made.</summary>
        void TurnToInventory()
        {
            openedBags = false;
            if (facing) characterSeen.TryClose();
        }

        public void OpenCharacter()
        {
            covered = false;
            if (journal.IsOpened()) journal.TryClose();
            if (Character is GuiDialog dialog && !dialog.IsOpened()) dialog.TryOpen();
        }

        /// <summary>The game draws the figure of the player on top of everything, so the character makes way for a page that is looked up, and comes back afterwards.</summary>
        void CoverCharacter()
        {
            if (facing)
            {
                bool bags = openedBags;
                covered = true;
                characterSeen.TryClose();
                openedBags = bags;
                LayOutInventory();
            }
            UncoverInventory();
        }

        void UncoverCharacter()
        {
            UncoverInventory();
            if (!covered) return;
            covered = false;
            if (Inventory?.IsOpened() != true || !CharacterInJournal) return;
            bool bags = openedBags;
            Character.TryOpen();
            openedBags = bags;
        }

        void UncoverInventory()
        {
            if (Inventory is GuiDialog dialog && dialog.Composers.ContainsKey(InventoryComposer) && dialog.Composers[InventoryComposer] is GuiComposer { DialogName: InventoryPage.Name } gui) gui.Enabled = !journal.IsOpened();
        }

        /// <summary>From any other tab of the journal.</summary>
        public void OpenInventory()
        {
            covered = false;
            if (journal.IsOpened()) journal.TryClose();
            if (Inventory is GuiDialog dialog && !dialog.IsOpened()) dialog.TryOpen();
        }

        /// <summary>To another tab of the journal.</summary>
        void LeaveInventory(string category)
        {
            if (category == InventoryPage.Category)
            {
                TurnToInventory();
                return;
            }
            if (category == CharacterPage.Category)
            {
                OpenCharacter();
                return;
            }
            Inventory?.TryClose();
            if (category == JournalDialog.HandbookCategory)
            {
                OpenHandbook(null);
                return;
            }
            journal.Refresh();
            journal.TryOpen();
            journal.ShowTab(category);
        }

        /// <summary>The categories with something in them. Worked out without the journal's pages, which take longer to make than an inventory may take to open.</summary>
        HashSet<string> tabCategories;

        GuiTab[] InventoryTabs()
        {
            if (tabCategories == null)
            {
                tabCategories = new HashSet<string> { JournalDialog.GuideCategory };
                foreach (CollectibleObject thing in Book.Facts.Values.Select(fact => fact.Subject).Distinct().Select(subject => Subjects.Resolve(capi.World, subject)).Where(thing => thing != null))
                {
                    if (Families.Of(Subjects.Named(thing)) is WikiFamily family) tabCategories.Add(WikiFamilies.CategoryPrefix + family.Category);
                    if (thing is Block) tabCategories.Add(WikiFamilies.AllBlocks);
                }
            }
            var tabs = new List<GuiTab>();
            void Add(string category, string name) => tabs.Add(new HandbookTab { CategoryCode = category, Name = Lang.Get("research:" + name), PaddingTop = tabs.Count == 0 ? 0 : 6 });
            Add(InventoryPage.Category, "tab-inventory");
            if (CharacterInJournal) Add(CharacterPage.Category, "tab-character");
            int own = tabs.Count;
            if (News.Count > 0) Add(JournalDialog.NewCategory, "tab-new");
            if (Bookmarks.Any) Add(Bookmarks.Category, "tab-bookmarks");
            var groups = HandbookTabsPatch.Tabs(tabCategories, null, tabCategories.Contains);
            if (groups.Length > 0) groups[0].PaddingTop = 18;
            if (tabs.Count > own) tabs[own].PaddingTop = 18;
            tabs.AddRange(groups);
            if (system.Config.HandbookInJournal) tabs.Add(new HandbookTab { Name = Lang.Get("research:tab-handbook"), CategoryCode = JournalDialog.HandbookCategory, PaddingTop = 26 });
            for (int i = 0; i < tabs.Count; i++) tabs[i].DataInt = i;
            return tabs.ToArray();
        }

        // ---- Keys and links ----

        void TakeOverHandbook()
        {
            journal = new JournalDialog(capi, system.Content, () => Book);
            library = new LibraryDialog(capi, system.Content, channel.SendPacket);
            capi.Gui.RegisterDialog(journal, library);
            journal.OpenHandbook = () => OpenHandbook(null);
            journal.Looked = (page, all) => Look(page, all);
            symbol = new JournalSymbol(capi, () => JournalActive, () => HasNews, () => JournalKey, () => system.Config.JournalSymbol, () => { if (!journal.TryClose()) journal.TryOpen(); });
            symbol.TryOpen();
            journal.MarkOutdated();

            journal.Marked = () => inventoryPage?.Outdate();
            // The inventory lies under a page that is looked up from it, and is there again afterwards
            journal.OnOpened += CoverCharacter;
            journal.OnClosed += UncoverCharacter;
            Current = this;
            if (capi.Input.HotKeys.TryGetValue(InventoryKey, out HotKey inventoryKey))
            {
                ActionConsumable<KeyCombination> toggle = inventoryKey.Handler;
                capi.Input.SetHotKeyHandler(InventoryKey, combination =>
                {
                    if (facing)
                    {
                        TurnToInventory();
                        return true;
                    }
                    if (!InventoryInJournal || !journal.IsOpened()) return toggle?.Invoke(combination) == true;
                    OpenInventory();
                    return true;
                });
            }

            Override("handbook", "research:key-journal", OnJournalKey);
            Override("selectionhandbook", "research:key-examine", OnExamineKey);
            OverrideLink("handbook", OpenPage, target => library.OpenPage(target));
            OverrideLink("handbooksearch", target => journal.OpenSearch(target), target => library.OpenSearch(target));
        }

        void Override(string hotkey, string name, ActionConsumable<KeyCombination> handler)
        {
            if (!capi.Input.HotKeys.TryGetValue(hotkey, out HotKey key)) return;
            // The controls menu lists it under this name
            if (system.Config.ReplaceHandbook) key.Name = Lang.Get(name);
            ActionConsumable<KeyCombination> vanilla = key.Handler;
            capi.Input.SetHotKeyHandler(hotkey, combination => JournalActive ? handler(combination) : vanilla?.Invoke(combination) == true);
        }

        static string TargetOf(LinkTextComponent link, string protocol) => link.Href.Substring(protocol.Length + 3).Replace("\\", "");

        void OverrideLink(string protocol, Action<string> open, Action<string> openInLibrary)
        {
            if (!capi.LinkProtocols.TryGetValue(protocol, out Action<LinkTextComponent> vanilla)) return;
            capi.LinkProtocols[protocol] = link =>
            {
                if (library.IsOpened()) openInLibrary(TargetOf(link, protocol));
                else if (JournalActive && Wiki.Handbook(capi)?.IsOpened() != true) open(TargetOf(link, protocol));
                else vanilla(link);
            };
        }

        bool OnJournalKey(KeyCombination combination)
        {
            if (journal.IsOpened())
            {
                journal.TryClose();
                return true;
            }
            ItemStack hovered = capi.World.Player.InventoryManager.CurrentHoveredSlot?.Itemstack;
            string page = hovered == null ? null : GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(hovered.Collectible));
            journal.Refresh();
            journal.TryOpen();
            journal.ignoreNextKeyPress = true;
            if (hovered != null) OpenPage(page);
            return true;
        }

        void OpenPage(string pageCode)
        {
            if (!journal.IsOpened()) journal.Refresh();
            // What the player hasn't found has a page to look up how to get it
            if (!journal.HasPage(pageCode) && ThingOf(pageCode) is ItemStack stack) pageCode = JournalNews.PageOf(stack.Collectible);
            if (!journal.HasPage(pageCode) && ThingOf(pageCode) is ItemStack unfound) journal.Visit(unfound);
            journal.OpenPage(pageCode);
        }

        /// <summary>Opens the journal's page of a thing, found or not.</summary>
        public void Open(ItemStack stack) => OpenPage(JournalNews.PageOf(stack.Collectible));

        /// <summary>The thing that a page of the wiki is about.</summary>
        internal ItemStack ThingOf(string pageCode)
        {
            if (Families.Of(pageCode)?.Versions.Find(one => GuiHandbookItemStackPage.PageCodeForStack(one) == pageCode) is ItemStack stack) return stack;
            string[] split = pageCode.Split('-', 2);
            CollectibleObject thing = split.Length < 2 ? null : split[0] switch { "item" => capi.World.GetItem(new AssetLocation(split[1])), "block" => capi.World.GetBlock(new AssetLocation(split[1])), _ => null };
            return thing == null || thing.IsMissing || thing.Id == 0 ? null : new ItemStack(thing);
        }

        /// <param name="about">The item to open the page of, or null for the overview.</param>
        void OpenHandbook(ItemStack about)
        {
            GuiDialogHandbook handbook = Wiki.Handbook(capi);
            if (journal.IsOpened()) journal.TryClose();
            if (!handbook.IsOpened()) handbook.TryOpen();
            if (about != null && !handbook.OpenDetailPageFor(Wiki.PageOf(capi, about))) handbook.OpenDetailPageFor(GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(about.Collectible)));
        }

        /// <summary>Take a close look at the item under the mouse, else the block in view, else the item in hand.</summary>
        bool OnExamineKey(KeyCombination combination)
        {
            ItemStack stack = capi.World.Player.InventoryManager.CurrentHoveredSlot?.Itemstack;
            if (stack == null && capi.World.Player.CurrentEntitySelection?.Entity is Entity creature && Topics.PageOfCreature(creature.Code.ToString()) is WikiTopicPage about)
            {
                channel.SendPacket(new ExaminePacket { Entity = creature.EntityId });
                if (journal.IsOpened()) journal.TryClose();
                NoteAtOnce(Subjects.Creature(creature.Code.ToString()), Subjects.Met);
                journal.Refresh();
                journal.OpenPage(about.PageCode);
                journal.ignoreNextKeyPress = true;
                return true;
            }
            BlockPos pos = stack == null ? capi.World.Player.CurrentBlockSelection?.Position : null;
            CollectibleObject target = pos != null ? Subjects.At(capi.World, pos) : (stack ?? capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack)?.Collectible;
            if (target?.Code == null || target is Block { Id: 0 })
            {
                capi.TriggerIngameError(this, "research-nothing", Lang.Get("research:examine-nothing"));
                return true;
            }

            // A bowl with a meal has no page of its own without the meal
            if (target is BlockMeal && target.Attributes?["eatenBlock"].AsString() is string bowl) target = capi.World.GetBlock(AssetLocation.Create(bowl, target.Code.Domain)) ?? target;
            channel.SendPacket(new ExaminePacket { Block = pos?.Copy(), Subject = Subjects.Of(target) });
            if (journal.IsOpened()) journal.TryClose();
            NoteAtOnce(target);
            string page = JournalNews.PageOf(target);
            if (!Book.Opened.ContainsKey(page)) Look(page);
            journal.Refresh();
            journal.OpenPage(page);
            journal.ignoreNextKeyPress = true;
            return true;
        }

        void NoteAtOnce(string subject, string property)
        {
            if (!Book.Knows(subject, property)) Book.Learn(new Fact(subject, property) { Day = Math.Max(Book.NewestDay, capi.World.Calendar?.TotalDays ?? 0) });
            Outdate();
        }

        /// <summary>Writes down what the server is about to, so that the page can open right away. The journal may pause the game, and the server with it.</summary>
        void NoteAtOnce(CollectibleObject target)
        {
            string subject = Subjects.Of(target);
            double day = Math.Max(Book.NewestDay, capi.World.Calendar?.TotalDays ?? 0);
            void Note(string property, string value = null)
            {
                if (!Book.Knows(subject, property)) Book.Learn(new Fact(subject, property, value) { Day = day });
            }
            Note("examined");
            foreach (ObservationDef observation in system.Content.Observations.Where(observation => observation.Fits(target))) Note("observed/" + observation.Code, observation.Text);
            Outdate();
        }

        /// <summary>Makes a page for something the player hasn't found, so that they can look up how to get it.</summary>
        public bool Visit(ItemStack stack) => journal?.Visit(stack) == true;

        /// <summary>Opens a thing's page in the full wiki. Null if that is switched off or has no such page.</summary>
        public Action WikiPageOf(ItemStack stack)
        {
            if (!system.Config.HandbookInJournal || Wiki.Handbook(capi) == null || !WikiTopics.HasPage(capi, stack)) return null;
            // Not from within the click, which the journal is still working through
            return () => capi.Event.EnqueueMainThreadTask(() => OpenHandbook(stack), "openhandbook");
        }

        public void Dispose()
        {
            if (Current == this) Current = null;
            BookPainter.Forget();
            journal?.Dispose();
            library?.Dispose();
            symbol?.Dispose();
        }
    }
}

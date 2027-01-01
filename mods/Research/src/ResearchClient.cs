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
            capi.ChatCommands.Create("journaltab").WithDescription(Lang.Get("research:cmd-journaltab")).WithArgs(capi.ChatCommands.Parsers.Word("tab", new[] { "inventory", "character", "map" }), capi.ChatCommands.Parsers.OptionalBool("on")).HandleWith(SetTab);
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
            string code = ((string)args[0]).ToLowerInvariant();
            ModTab tab = modTabs.Find(one => one.Code.ToLowerInvariant() == code);
            string category = code switch { "inventory" => InventoryPage.Category, "character" => CharacterPage.Category, "map" => MapPage.Category, _ => tab?.Category };
            if (category == null) return TextCommandResult.Error(Lang.Get("research:journaltab-unknown", string.Join(", ", new[] { "inventory", "character", "map" }.Concat(modTabs.Select(one => one.Code)))));
            string setting = SettingOf(category), name = tab?.Name ?? Lang.Get("research:tab-" + code);
            bool on = args.Parsers[1].IsMissing ? !IsSet(setting) : (bool)args[1];
            CloseOthers(journal);
            CloseWindow(category);
            capi.Settings.Bool[setting] = on;
            journal?.MarkOutdated();
            return TextCommandResult.Success(Lang.Get(!on ? "research:sidetab-off" : category == CharacterPage.Category && !InventoryInJournal ? "research:charactertab-needs" : "research:sidetab-on", name));
        }

        internal GuiComposer ComposeInventory(GuiDialog dialog, IInventory bags, IInventory crafting)
        {
            inventoryPage ??= new InventoryPage(capi, new CraftNow(capi, Recipes, Families, IsAllowed), Bookmarks, Open)
            {
                Tabs = InventoryTabs,
                TabClicked = TurnLater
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
            gui.Enabled = !IsCovered;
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
        public CharacterPage CharacterInBook => facing ? characterPage : null;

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
                    covered = false;
                    CloseOthers();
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
            CloseOthers();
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
            if (!covered || IsCovered) return;
            covered = false;
            if (Inventory?.IsOpened() != true || !CharacterInJournal) return;
            bool bags = openedBags;
            Character.TryOpen();
            openedBags = bags;
        }

        void UncoverInventory()
        {
            if (Inventory is GuiDialog dialog && dialog.Composers.ContainsKey(InventoryComposer) && dialog.Composers[InventoryComposer] is GuiComposer { DialogName: InventoryPage.Name } gui) gui.Enabled = !IsCovered;
        }

        /// <summary>From any other tab of the journal.</summary>
        public void OpenInventory()
        {
            covered = false;
            CloseOthers();
            if (Inventory is GuiDialog dialog && !dialog.IsOpened()) dialog.TryOpen();
        }

        // ---- The map and the tabs of other mods ----

        const string MapSetting = "research-maptab";
        MapPage mapPage;
        ModTabDialog modDialog;
        List<ModTab> modTabs = new();
        /// <summary>The map is in the book right now.</summary>
        bool mapShown;

        /// <summary>It could not be laid out, so the game's own window is used until the next start.</summary>
        internal bool MapFailed;

        WorldMapManager Maps => capi.ModLoader.GetModSystem<WorldMapManager>();
        /// <summary>Some worlds have no map.</summary>
        public bool MapInJournal => !MapFailed && JournalActive && IsSet(MapSetting) && Maps?.mapAllowedClient() == true;
        internal MapPage MapInBook => mapPage;

        static string SettingOf(string category) => category switch
        {
            InventoryPage.Category => InventorySetting,
            CharacterPage.Category => CharacterSetting,
            MapPage.Category => MapSetting,
            _ => "research-tab-" + category.Substring(ModTab.Prefix.Length)
        };
        bool IsInJournal(ModTab tab) => JournalActive && IsSet(SettingOf(tab.Category)) && tab.IsVisible;

        /// <summary>Something else is open in the book, over the bags.</summary>
        bool IsCovered => journal?.IsOpened() == true || mapShown || modDialog?.IsOpened() == true;

        /// <summary>The tabs for whole windows, above those of the journal's own pages.</summary>
        public List<(string Code, string Name)> Sides
        {
            get
            {
                var sides = new List<(string, string)>();
                if (InventoryInJournal || IsPopped(InventoryPage.Category)) sides.Add((InventoryPage.Category, Lang.Get("research:tab-inventory")));
                if (CharacterInJournal || IsPopped(CharacterPage.Category)) sides.Add((CharacterPage.Category, Lang.Get("research:tab-character")));
                if (MapInJournal || IsPopped(MapPage.Category)) sides.Add((MapPage.Category, Lang.Get("research:tab-map")));
                sides.AddRange(modTabs.Where(tab => IsInJournal(tab) || IsPopped(tab.Category)).Select(tab => (tab.Category, tab.Name)));
                return sides;
            }
        }
        public bool IsSide(string category) => category is InventoryPage.Category or CharacterPage.Category or MapPage.Category || category.StartsWith(ModTab.Prefix);

        /// <summary>Called when the game lays out its large map. Returns null to leave that to the game.</summary>
        internal GuiComposer ComposeMap(GuiDialogWorldMap dialog)
        {
            if (!MapInJournal || dialog != Maps.worldMapDlg) return null;
            try
            {
                if (mapPage?.IsFor(dialog) != true) mapPage = new MapPage(capi, dialog) { Tabs = InventoryTabs, TabClicked = TurnLater, Close = () => dialog.TryClose() };
                return mapPage.Compose();
            }
            catch (Exception e)
            {
                capi.Logger.Error("[research] Could not lay out the map page: {0}", e);
                MapFailed = true;
                return null;
            }
        }

        /// <summary>The game's map was opened or closed, or went between the corner and the book.</summary>
        internal void MapTurned(GuiDialogWorldMap dialog, bool opened)
        {
            bool now = opened && mapPage?.IsFor(dialog) == true && mapPage.IsShown;
            if (now == mapShown) return;
            mapShown = now;
            if (now)
            {
                mapPage.Order();
                CloseOthers(dialog);
                CoverCharacter();
            }
            else UncoverCharacter();
        }

        /// <summary>Closes what lies over the bags in the book, except for one window.</summary>
        void CloseOthers(GuiDialog except = null)
        {
            if (journal != except && journal?.IsOpened() == true) journal.TryClose();
            if (modDialog != except && modDialog?.IsOpened() == true) modDialog.TryClose();
            // With the small map switched on, this puts it back in its corner
            if (mapShown && Maps.worldMapDlg != except) Maps.worldMapDlg.TryClose();
        }

        /// <summary>The key was pressed, or the tab was clicked.</summary>
        internal void ShowModTab(ModTab tab)
        {
            CloseOthers();
            if (!modDialog.Show(tab)) capi.TriggerIngameError(this, "research-tab", Lang.Get("research:sidetab-failed", tab.Name));
        }

        /// <summary>Other mods may add their tabs until the world is there.</summary>
        internal void ReadModTabs()
        {
            modTabs = ModTab.Read(capi, modTabs);
            foreach (ModTab tab in modTabs)
            {
                void Close() { if (modDialog.IsOpened() && modDialog.Tab == tab) modDialog.TryClose(); }
                tab.Offer(() => { if (modDialog.IsOpened() && modDialog.Tab == tab) modDialog.Compose(); }, () => { if (IsInJournal(tab) || IsPopped(tab.Category)) TurnTo(tab.Category); }, Close);
                if (tab.Hotkey == null || !capi.Input.HotKeys.TryGetValue(tab.Hotkey, out HotKey key)) continue;
                // Read again, it would call itself
                if (tab.OwnKey != null) continue;
                ActionConsumable<KeyCombination> own = tab.OwnKey = key.Handler;
                capi.Input.SetHotKeyHandler(tab.Hotkey, combination =>
                {
                    if (!IsInJournal(tab)) return own?.Invoke(combination) == true;
                    if (modDialog.IsOpened() && modDialog.Tab == tab) modDialog.TryClose();
                    else ShowModTab(tab);
                    return true;
                });
            }
            Outdate();
        }

        // ---- Out of the book and back ----

        ModTab TabOf(string category) => category.StartsWith(ModTab.Prefix) ? modTabs.Find(tab => tab.Category == category) : null;

        /// <summary>The player took it out of the book. It has its tab still, which opens its own window.</summary>
        internal bool IsPopped(string category) => JournalActive && category switch
        {
            InventoryPage.Category => !InventoryFailed && !IsSet(InventorySetting),
            // It lies across from the bags, so it goes with them
            CharacterPage.Category => !CharacterFailed && !InventoryFailed && (!IsSet(CharacterSetting) || !IsSet(InventorySetting)) && CharacterPage.Fits(capi),
            MapPage.Category => !MapFailed && !IsSet(MapSetting) && Maps?.mapAllowedClient() == true,
            _ => TabOf(category) is ModTab tab && tab.IsVisible && !IsSet(SettingOf(category))
        };

        /// <summary>The window that a tab has outside of the book.</summary>
        GuiDialog WindowOf(string category) => category switch
        {
            InventoryPage.Category => Inventory,
            CharacterPage.Category => Character,
            MapPage.Category => Maps?.worldMapDlg,
            _ => TabOf(category)?.WindowIn(capi)
        };

        bool IsWindowOpen(string category) => WindowOf(category) is GuiDialog window && window.IsOpened() && window is not GuiDialogWorldMap { DialogType: EnumDialogType.HUD };

        void CloseWindow(string category)
        {
            if (IsWindowOpen(category)) WindowOf(category).TryClose();
        }

        /// <summary>Opens the window of a tab that is not in the book, or brings it to the front.</summary>
        void OpenWindow(string category)
        {
            if (IsWindowOpen(category))
            {
                capi.Gui.RequestFocus(WindowOf(category));
                return;
            }
            if (category == MapPage.Category) Maps.ToggleMap(EnumDialogType.Dialog);
            else if (TabOf(category) is ModTab { OwnKey: not null } tab) tab.OwnKey(capi.Input.HotKeys[tab.Hotkey].CurrentMapping);
            else WindowOf(category)?.TryOpen();
        }

        bool CanPop(ModTab tab) => tab.OwnKey != null || tab.WindowIn(capi) != null;

        /// <summary>Takes a page out of the book into its own window. Its key opens that window until it is put back.</summary>
        internal void PopOut(string category)
        {
            covered = false;
            if (category == CharacterPage.Category) TurnToInventory();
            else if (category == InventoryPage.Category) Inventory?.TryClose();
            else CloseOthers(journal);
            capi.Settings.Bool[SettingOf(category)] = false;
            Outdate();
            OpenWindow(category);
            // The bags next to it have one tab that leads elsewhere now
            if (category == CharacterPage.Category) LayOutInventory();
        }

        /// <summary>Puts a window back into the book, and opens the book there.</summary>
        internal void PutBack(string category)
        {
            CloseWindow(category);
            if (category == CharacterPage.Category && !IsSet(InventorySetting))
            {
                CloseWindow(InventoryPage.Category);
                capi.Settings.Bool[InventorySetting] = true;
            }
            capi.Settings.Bool[SettingOf(category)] = true;
            Outdate();
            TurnTo(category);
        }

        /// <summary>What the button in a title bar does, or null if the window has none.</summary>
        internal (bool Out, Action Click)? WindowAction(GuiComposer gui)
        {
            if (gui == null || !JournalActive) return null;
            string page = gui.DialogName switch
            {
                InventoryPage.Name => facing ? CharacterPage.Category : InventoryPage.Category,
                MapPage.Name => MapPage.Category,
                ModTabDialog.Name => modDialog.Tab is ModTab tab && CanPop(tab) ? tab.Category : null,
                _ => null
            };
            if (page != null) return (true, () => PopOut(page));
            foreach (string category in new[] { InventoryPage.Category, CharacterPage.Category, MapPage.Category }.Concat(modTabs.Select(tab => tab.Category)))
            {
                if (!IsPopped(category) || WindowOf(category) is not GuiDialog window || !IsWindowOpen(category) || MainOf(window) != gui) continue;
                return (false, () => PutBack(category));
            }
            return null;
        }

        /// <summary>Some windows consist of several.</summary>
        static GuiComposer MainOf(GuiDialog window)
        {
            foreach (string key in new[] { "single", InventoryComposer, "playercharacter" }) if (window.Composers.ContainsKey(key)) return window.Composers[key];
            return window.Composers.Values.FirstOrDefault();
        }

        /// <summary>A click on a tab marks it as the open one, which it isn't if it has a window of its own.</summary>
        void MarkOpenTab()
        {
            if (journal.IsOpened()) journal.Retab();
            void Mark(GuiComposer gui, string key, string category)
            {
                if (gui?.GetElement(key) is not GuiElementVerticalTabs element) return;
                int at = Array.FindIndex((GuiTab[])HarmonyLib.AccessTools.Field(typeof(GuiElementVerticalTabs), "tabs").GetValue(element), tab => (tab as HandbookTab)?.CategoryCode == category);
                if (at >= 0) element.SetValue(at, false);
            }
            if (Inventory is GuiDialog bags && bags.IsOpened() && InventoryInJournal && bags.Composers.ContainsKey(InventoryComposer)) Mark(bags.Composers[InventoryComposer], "verticalTabs", facing ? CharacterPage.Category : InventoryPage.Category);
            if (mapShown) Mark(Maps.worldMapDlg.SingleComposer, "journaltabs", MapPage.Category);
            if (modDialog?.IsOpened() == true) Mark(modDialog.SingleComposer, "journaltabs", modDialog.Tab.Category);
        }

        // ---- From tab to tab ----

        /// <summary>Not from within the click, which a window is still working through.</summary>
        void TurnLater(string category) => capi.Event.EnqueueMainThreadTask(() => TurnTo(category), "openjournaltab");

        /// <summary>Opens the book at another tab.</summary>
        public void TurnTo(string category)
        {
            if (IsPopped(category))
            {
                OpenWindow(category);
                MarkOpenTab();
                return;
            }
            if (category == InventoryPage.Category)
            {
                if (facing) TurnToInventory(); else OpenInventory();
                return;
            }
            if (category == CharacterPage.Category)
            {
                OpenCharacter();
                return;
            }
            // The page was turned, so the bags are not to come back when the book is closed
            covered = false;
            if (InventoryInJournal) Inventory?.TryClose();
            if (category == MapPage.Category)
            {
                if (!mapShown) Maps.ToggleMap(EnumDialogType.Dialog);
                return;
            }
            if (category.StartsWith(ModTab.Prefix))
            {
                if (modTabs.Find(tab => tab.Category == category) is ModTab tab) ShowModTab(tab);
                return;
            }
            CloseOthers(journal);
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
            void Add(string category, string name) => tabs.Add(new HandbookTab { CategoryCode = category, Name = name, PaddingTop = tabs.Count == 0 ? 0 : 6 });
            foreach (var (side, name) in Sides) Add(side, name);
            int own = tabs.Count;
            if (News.Count > 0) Add(JournalDialog.NewCategory, Lang.Get("research:tab-new"));
            if (Bookmarks.Any) Add(Bookmarks.Category, Lang.Get("research:tab-bookmarks"));
            var groups = HandbookTabs.Tabs(tabCategories, null, tabCategories.Contains);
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
            _ = new LoreTab(capi);
            journal = new JournalDialog(capi, system.Content, () => Book);
            library = new LibraryDialog(capi, system.Content, channel.SendPacket);
            modDialog = new ModTabDialog(capi) { Tabs = InventoryTabs, TabClicked = TurnLater };
            modDialog.OnOpened += CoverCharacter;
            modDialog.OnClosed += UncoverCharacter;
            capi.Gui.RegisterDialog(journal, library, modDialog);
            journal.OpenHandbook = () => OpenHandbook(null);
            journal.Looked = (page, all) => Look(page, all);
            symbol = new JournalSymbol(capi, () => JournalActive, () => HasNews, () => JournalKey, () => system.Config.JournalSymbol, () => { if (!journal.TryClose()) journal.TryOpen(); });
            symbol.TryOpen();
            journal.MarkOutdated();

            journal.Marked = () => inventoryPage?.Outdate();
            // The inventory lies under a page that is looked up from it, and is there again afterwards
            journal.OnOpened += () =>
            {
                CloseOthers(journal);
                CoverCharacter();
            };
            journal.OnClosed += UncoverCharacter;
            Current = this;
            capi.Event.EnqueueMainThreadTask(ReadModTabs, "journaltabs");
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
                    if (!InventoryInJournal || !IsCovered) return toggle?.Invoke(combination) == true;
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
            GuiDialogSurvivalHandbook handbook = Wiki.Handbook(capi);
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
            modDialog?.Dispose();
            symbol?.Dispose();
        }
    }
}

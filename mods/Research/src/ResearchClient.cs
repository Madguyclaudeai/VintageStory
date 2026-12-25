using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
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
            Recipes = new KnownRecipes(capi, Families);
            Families.Sorted += Outdate;
            channel.SetMessageHandler<CreaturePacket>(packet => Topics.SetNature(packet));
            capi.ModLoader.GetModSystem<ModSystemSurvivalHandbook>().OnInitCustomPages += Topics.AddPages;

            capi.Event.LevelFinalize += TakeOverHandbook;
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
                Book = new KnowledgeBook { Experiments = packet.Experiments ?? new(), LastLooked = packet.LastLooked, Opened = packet.Opened ?? new(), LastVisit = packet.LastVisit };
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

        void Outdate()
        {
            news = null;
            journal?.MarkOutdated();
        }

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

        // ---- Keys and links ----

        void TakeOverHandbook()
        {
            journal = new JournalDialog(capi, system.Content, () => Book);
            library = new LibraryDialog(capi, system.Content, channel.SendPacket);
            capi.Gui.RegisterDialog(journal, library);
            journal.OpenHandbook = () => OpenHandbook(null);
            if (system.Config.HandbookInJournal) journal.OpenInHandbook = OpenPage;
            journal.Looked = (page, all) => Look(page, all);
            symbol = new JournalSymbol(capi, () => JournalActive, () => HasNews, () => JournalKey, () => system.Config.JournalSymbol, () => { if (!journal.TryClose()) journal.TryOpen(); });
            symbol.TryOpen();
            journal.MarkOutdated();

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
            if (hovered != null && !journal.HasPage(page) && system.Config.HandbookInJournal)
            {
                OpenHandbook(hovered);
                Wiki.Handbook(capi).ignoreNextKeyPress = true;
                return true;
            }
            journal.TryOpen();
            journal.ignoreNextKeyPress = true;
            if (hovered != null) journal.OpenDetailPageFor(page);
            return true;
        }

        void OpenPage(string pageCode)
        {
            if (!journal.IsOpened()) journal.Refresh();
            if (!journal.HasPage(pageCode) && system.Config.HandbookInJournal)
            {
                OpenHandbook(null);
                Wiki.Handbook(capi).OpenDetailPageFor(pageCode);
            }
            else journal.OpenPage(pageCode);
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
            BlockPos pos = stack == null ? capi.World.Player.CurrentBlockSelection?.Position : null;
            CollectibleObject target = pos != null ? capi.World.BlockAccessor.GetBlock(pos) : (stack ?? capi.World.Player.InventoryManager.ActiveHotbarSlot?.Itemstack)?.Collectible;
            if (target?.Code == null || target is Block { Id: 0 })
            {
                capi.TriggerIngameError(this, "research-nothing", Lang.Get("research:examine-nothing"));
                return true;
            }

            channel.SendPacket(new ExaminePacket { Block = pos?.Copy(), Subject = Subjects.Of(target) });
            if (system.Config.HandbookInJournal && OpenPageOf(target, pos, stack)) return true;

            string name = pos != null ? target is Block block ? block.GetPlacedBlockName(capi.World, pos) : "" : new ItemStack(target).GetName();
            var seen = system.Content.Observations.Where(observation => observation.Fits(target)).Select(observation => Lang.Get(observation.Text)).ToList();
            if (target is Block examined && ToolRatings.For(capi, examined).Where(rating => rating.Fit == ToolFit.Right && rating.Tool != null).Select(rating => rating.Name).ToList() is { Count: > 0 } right) seen.Add(Lang.Get("research:thing-suits", string.Join(", ", right)));
            capi.TriggerIngameDiscovery(this, "research-examine", name + ": " + (seen.Count == 0 ? Lang.Get("research:examine-plain") : string.Join(" ", seen)));
            return true;
        }

        /// <summary>Opens the handbook at what the player looks at. A block in the world often is a version without a page of its own, such as grown grass or a log on its side.</summary>
        bool OpenPageOf(CollectibleObject target, BlockPos pos, ItemStack stack)
        {
            GuiDialogHandbook handbook = Wiki.Handbook(capi);
            if (handbook == null) return false;
            ItemStack page = PageCandidates(capi, Families, target, pos, stack).FirstOrDefault(one => WikiTopics.HasPage(capi, one) || Topics.HasCreature(one));
            if (page == null) return false;
            if (!handbook.IsOpened()) OpenHandbook(null);
            handbook.ignoreNextKeyPress = true;
            // Whoever looks a thing up here doesn't need to be told of it in the journal
            string code = JournalNews.PageOf(target);
            if (!Book.Opened.ContainsKey(code)) Look(code);
            journal.MarkOutdated();
            return handbook.OpenDetailPageFor(Wiki.PageOf(capi, page));
        }

        /// <summary>The page to show for a thing, the most fitting first.</summary>
        public static IEnumerable<ItemStack> PageCandidates(ICoreClientAPI capi, WikiFamilies families, CollectibleObject target, BlockPos pos, ItemStack stack)
        {
            if (stack != null) yield return stack;
            if (pos != null && target is Block picked && picked.OnPickBlock(capi.World, pos) is { Collectible.Code: not null } pick) yield return pick;
            yield return new ItemStack(target);
            if (families.Of(target) is WikiFamily family) yield return family.Versions[0];
            if (target is not Block block) yield break;
            // The version most like it, by the parts of its code
            string[] parts = block.Code.Path.Split('-');
            WikiFamily alike = families.All.Where(one => one.Versions[0].Block is Block other && other.Code.Domain == block.Code.Domain && (other.FirstCodePart() == parts[0] || parts[0].StartsWith(other.FirstCodePart()) && other.FirstCodePart().Length > 6))
                .MaxBy(one => one.Versions.Max(version => version.Collectible.Code.Path.Split('-').Intersect(parts).Count()));
            if (alike != null) yield return alike.Versions.MaxBy(version => version.Collectible.Code.Path.Split('-').Intersect(parts).Count());
            foreach (BlockDropItemStack drop in block.Drops ?? Array.Empty<BlockDropItemStack>()) if (drop?.ResolvedItemstack != null) yield return drop.ResolvedItemstack;
        }

        public void Dispose()
        {
            journal?.Dispose();
            library?.Dispose();
            symbol?.Dispose();
        }
    }
}

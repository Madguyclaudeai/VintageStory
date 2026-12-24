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
    /// <summary>The local player's copy of their knowledge, the journal keys and the "you learned something" messages.</summary>
    public class ResearchClient
    {
        readonly ICoreClientAPI capi;
        readonly ResearchSystem system;
        readonly IClientNetworkChannel channel;
        JournalDialog journal;
        LibraryDialog library;
        public WikiTopics Topics { get; }
        public WikiFamilies Families { get; }
        /// <summary>A message stays on screen for 6 seconds and further ones queue up behind it.</summary>
        const long UpdateMessagePause = 10000;
        long nextUpdateMessage;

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
            channel.SetMessageHandler<CreaturePacket>(packet => Topics.SetCreatures(packet.Creatures));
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
                Book = new KnowledgeBook { Experiments = packet.Experiments ?? new() };
                foreach (Fact fact in packet.Facts ?? new()) Book.Facts[fact.Key] = fact;
                journal?.MarkOutdated();
                return;
            }

            var sectionsBefore = system.Content.Pages.ToDictionary(page => page, page => page.UnlockedSections(Book));
            var news = new List<string>();
            bool updated = false;
            foreach (Fact fact in packet.Facts ?? new())
            {
                bool isNew = !Book.Facts.ContainsKey(fact.Key);
                Book.Facts[fact.Key] = fact;
                updated |= isNew && library?.IsOpened() != true;
            }
            foreach (ExperimentEntry entry in packet.Experiments ?? new())
            {
                Book.Record(entry);
                news.Add(LabRules.Text(entry.Outcome, entry.Args));
            }
            foreach (JournalPageDef page in system.Content.Pages)
            {
                updated |= page.UnlockedSections(Book) > sectionsBefore[page];
            }

            journal?.MarkOutdated();
            if (news.Count > 0) capi.TriggerIngameDiscovery(this, "research-news", string.Join("\n", news.Take(3)));
            else if (updated) TellJournalUpdated();
        }

        /// <summary>Says that there is something new to read, without saying what. Findings that come in quick succession share one message.</summary>
        void TellJournalUpdated()
        {
            long now = capi.ElapsedMilliseconds;
            if (now < nextUpdateMessage) return;
            nextUpdateMessage = now + UpdateMessagePause;
            capi.TriggerIngameDiscovery(this, "research-updated", Lang.Get("research:news-updated", JournalKey));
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
            string name = pos != null ? target is Block block ? block.GetPlacedBlockName(capi.World, pos) : "" : new ItemStack(target).GetName();
            var seen = system.Content.Observations.Where(observation => observation.Fits(target)).Select(observation => Lang.Get(observation.Text)).ToList();
            capi.TriggerIngameDiscovery(this, "research-examine", name + ": " + (seen.Count == 0 ? Lang.Get("research:examine-plain") : string.Join(" ", seen)));
            return true;
        }

        public void Dispose()
        {
            journal?.Dispose();
            library?.Dispose();
        }
    }
}

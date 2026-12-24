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
            foreach (Fact fact in packet.Facts ?? new())
            {
                bool isNew = !Book.Facts.ContainsKey(fact.Key);
                Book.Facts[fact.Key] = fact;
                if (isNew && fact.Property == "known" && fact.Subject.StartsWith("shape:", StringComparison.Ordinal)) news.Add(ShapeNews(fact));
                else if (isNew && library?.IsOpened() != true) news.Add(IdeaNews(fact));
            }
            foreach (ExperimentEntry entry in packet.Experiments ?? new())
            {
                Book.Record(entry);
                news.Add(LabRules.Text(entry.Outcome, entry.Args));
            }
            foreach (JournalPageDef page in system.Content.Pages)
            {
                if (page.UnlockedSections(Book) > sectionsBefore[page]) news.Add(Lang.Get("research:news-page", Lang.Get(page.Title)));
            }

            journal?.MarkOutdated();
            news.RemoveAll(line => line == null);
            if (news.Count > 0) capi.TriggerIngameDiscovery(this, "research-news", string.Join("\n", news.Take(3)));
        }

        /// <summary>First thoughts about something just picked up or broken.</summary>
        string IdeaNews(Fact fact)
        {
            string idea = fact.Property.StartsWith("observed/", StringComparison.Ordinal) ? Lang.Get(fact.Value) : fact.Property == "suits" ? ThingPage.DescribeTools(fact) : null;
            CollectibleObject thing = idea == null ? null : Subjects.Resolve(capi.World, fact.Subject);
            return thing == null ? null : Lang.Get("research:news-idea", new ItemStack(thing).GetName(), idea);
        }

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

        string ShapeNews(Fact fact)
        {
            CollectibleObject made = Subjects.Resolve(capi.World, fact.Value ?? "");
            return made == null ? null : Lang.Get("research:news-shape", new ItemStack(made).GetName());
        }

        // ---- Keys and links ----

        void TakeOverHandbook()
        {
            journal = new JournalDialog(capi, system.Content, () => Book);
            library = new LibraryDialog(capi, system.Content, channel.SendPacket);
            capi.Gui.RegisterDialog(journal, library);

            Override("handbook", OnJournalKey);
            Override("selectionhandbook", OnExamineKey);
            OverrideLink("handbook", target => journal.OpenPage(target), target => library.OpenPage(target));
            OverrideLink("handbooksearch", target => journal.OpenSearch(target), target => library.OpenSearch(target));
        }

        void Override(string hotkey, ActionConsumable<KeyCombination> handler)
        {
            if (!capi.Input.HotKeys.TryGetValue(hotkey, out HotKey key)) return;
            ActionConsumable<KeyCombination> vanilla = key.Handler;
            capi.Input.SetHotKeyHandler(hotkey, combination => JournalActive ? handler(combination) : vanilla?.Invoke(combination) == true);
        }

        static string TargetOf(LinkTextComponent link, string protocol) => link.Href.Substring(protocol.Length + 3).Replace("\\", "");

        void OverrideLink(string protocol, Action<string> open, Action<string> openInLibrary)
        {
            if (!capi.LinkProtocols.TryGetValue(protocol, out Action<LinkTextComponent> vanilla)) return;
            capi.LinkProtocols[protocol] = link =>
            {
                if (library.IsOpened() && openInLibrary != null) openInLibrary(TargetOf(link, protocol));
                else if (JournalActive) open(TargetOf(link, protocol));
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
            journal.TryOpen();
            journal.ignoreNextKeyPress = true;
            ItemStack hovered = capi.World.Player.InventoryManager.CurrentHoveredSlot?.Itemstack;
            if (hovered != null) journal.OpenDetailPageFor(GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(hovered.Collectible)));
            return true;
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

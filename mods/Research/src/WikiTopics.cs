using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>A written page about how something works, from config/wiki/&lt;language&gt;/*.txt of any mod.</summary>
    public class WikiTopic
    {
        public string Code, Title, Text;
        /// <summary>The tab of the handbook it is listed in.</summary>
        public string Tab = "wikitopic";
        /// <summary>The items and blocks whose pages point here. Each part may contain *.</summary>
        public AssetLocation[] Things = Array.Empty<AssetLocation>();

        /// <summary>The mod it came with.</summary>
        public string Mod = "research";
        /// <summary>It is about one thing, so it stands on that thing's own page and isn't listed.</summary>
        public bool Inside;

        /// <summary>What a player has to find for the page to be in their journal, apart from the things it is about. Null if only those count.</summary>
        public AssetLocation[] Opens;

        /// <summary>A page that isn't about certain things, or says that it opens with nothing, is there from the start.</summary>
        public bool OpensWhen(Uncovered seen) => (Opens ?? Things).Length == 0 || seen.FoundAny(Things) || Opens != null && seen.FoundAny(Opens);

        public bool IsAbout(CollectibleObject thing) => Things.Any(pattern => WildcardUtil.Match(pattern, thing.Code));

        /// <summary>
        /// Reads pages in this form, where "things", "tab", "opens" and "inside" may be left out:
        /// <code>
        /// == code | Title
        /// things: game:quern-*, game:flour-*
        /// tab: wikistory
        /// opens: game:locatormap-*
        /// inside: yes
        /// Text. # starts a heading, - a list line, [words](page) is a link.
        /// </code>
        /// A "tab" before the first page counts for all that don't name one.
        /// </summary>
        public static IEnumerable<WikiTopic> Read(string file)
        {
            string[] parts = Regex.Split(file.Replace("\r", ""), @"^== ", RegexOptions.Multiline);
            string tab = parts[0].Split('\n').FirstOrDefault(line => line.StartsWith("tab:"))?.Substring("tab:".Length).Trim();
            foreach (string part in parts.Skip(1))
            {
                var lines = part.Split('\n').ToList();
                string[] head = lines[0].Split('|', 2);
                var topic = new WikiTopic { Code = head[0].Trim(), Title = head[^1].Trim() };
                if (tab != null) topic.Tab = tab;
                lines.RemoveAt(0);
                for (; lines.Count > 0; lines.RemoveAt(0))
                {
                    if (lines[0].StartsWith("things:")) topic.Things = Patterns(lines[0].Substring("things:".Length).Split(','));
                    else if (lines[0].StartsWith("tab:")) topic.Tab = lines[0].Substring("tab:".Length).Trim();
                    else if (lines[0].StartsWith("opens:")) topic.Opens = Patterns(lines[0].Substring("opens:".Length).Split(','));
                    else if (lines[0].StartsWith("inside:")) topic.Inside = lines[0].Substring("inside:".Length).Trim() == "yes";
                    else break;
                }
                topic.Text = string.Join("\n", lines).Trim();
                yield return topic;
            }
        }

        public static AssetLocation[] Patterns(IEnumerable<string> codes) => codes.Select(code => code.Trim()).Where(code => code.Length > 0).Select(code => new AssetLocation(code)).ToArray();
    }

    /// <summary>Pages of the wiki that aren't about one item: how things work, tables and creatures.</summary>
    public class WikiTopics
    {
        const string Folder = "config/wiki/";

        readonly ICoreClientAPI capi;
        /// <summary>The game's own guides, by page code.</summary>
        readonly List<WikiTopic> guides = new();
        readonly Dictionary<string, string> creaturePages = new();
        readonly Dictionary<string, WikiCreaturePage> creatureItems = new();
        public List<WikiTopic> Written { get; } = new();
        /// <summary>Texts that stand on the page of the thing they are about.</summary>
        public List<WikiTopic> Inside { get; } = new();
        /// <summary>Every page that item pages can point to.</summary>
        public IEnumerable<WikiTopic> AllLinked => guides.Concat(Written);
        public List<WikiCreature> Creatures { get; private set; } = new();

        public WikiTopics(ICoreClientAPI capi)
        {
            this.capi = capi;
            string language = Folder + Lang.CurrentLocale + "/";
            var texts = capi.Assets.GetMany(Folder + "en/", loadAsset: true).OrderBy(text => text.Location.ToString(), StringComparer.Ordinal).ToList();
            var topics = new Dictionary<string, WikiTopic>();
            // A translation takes the place of the English page with the same code
            foreach (IAsset text in texts.Concat(language == Folder + "en/" ? Enumerable.Empty<IAsset>() : capi.Assets.GetMany(language, loadAsset: true)))
            {
                foreach (WikiTopic topic in WikiTopic.Read(text.ToText()))
                {
                    topic.Mod = text.Location.Domain;
                    if (topics.TryGetValue(topic.Code, out WikiTopic english))
                    {
                        english.Title = topic.Title;
                        english.Text = topic.Text;
                    }
                    else
                    {
                        topics[topic.Code] = topic;
                        (topic.Inside ? Inside : Written).Add(topic);
                    }
                }
            }
            foreach (var (asset, links) in capi.Assets.GetMany<Dictionary<string, string[]>>(capi.Logger, Folder + "guides.json"))
            {
                guides.AddRange(links.Select(link => new WikiTopic { Code = link.Key, Things = WikiTopic.Patterns(link.Value) }));
            }
        }

        /// <summary>For the pages of things that come apart into others.</summary>
        public WikiFamilies Families;

        public List<WikiPlace> Places { get; private set; } = new();
        List<WikiClothesPage> clothes = new();

        public void SetNature(CreaturePacket packet) => (Creatures, Places) = (packet.Creatures ?? new(), packet.Places ?? new());

        public void AddPages(List<IFlatListItem> pages)
        {
            foreach (WikiTopic topic in Written.OrderBy(topic => topic.Title, StringComparer.CurrentCulture)) 
            {
                // What the search finds would give the story away
                bool story = topic.Tab == WikiTopicPage.StoryTab;
                pages.Add(new WikiTopicPage(topic.Code, topic.Title, story ? "" : TextOf(topic), () => (story ? Lang.Get("research:wiki-spoilers") + "\n\n" : "") + (topic.Mod == "research" ? WithNote(topic.Text) : TextOf(topic)), topic.Tab) { OpensWhen = topic.OpensWhen });
            }
            foreach (var (code, make) in WikiTables.All) pages.Add(new WikiTopicPage("table-" + code, Lang.Get("research:table-" + code), "", () => make(capi, this), WikiTables.TabOf(code)) { OpensWhen = seen => WikiTables.OpensWhen(code, seen), Partly = seen => WikiTables.Partly(code, seen, () => make(capi, this), this) });
            traders = WikiTables.Traders(capi).ToList();
            pages.AddRange(traders);
            pages.AddRange(WikiTables.Lore(capi));
            clothes = WikiClothesPage.All(capi);
            pages.AddRange(clothes);
            foreach (var group in WikiCreature.Groups(capi))
            {
                var page = new WikiCreaturePage(group.Key, group.ToList(), () => Creatures);
                pages.Add(page);
                foreach (EntityProperties type in group)
                {
                    creaturePages[WikiCreature.NameOf(type)] = page.PageCode;
                    creatureItems["creature-" + type.Code.Path] = page;
                }
                creaturePages[page.Title] = page.PageCode;
            }
            foreach (WikiTopicPage page in pages.OfType<WikiTopicPage>()) page.Families = () => Families;
        }

        /// <summary>The page of a kind of creature or trader, by its code. Null if it has none.</summary>
        public WikiTopicPage PageOfCreature(string code) => (WikiTopicPage)creatureItems.GetValueOrDefault("creature-" + new AssetLocation(code).Path) ?? traders.Find(page => page.Kinds.Contains(code));
        List<WikiTraderPage> traders = new();

        /// <summary>The page of creatures with this page code, or null.</summary>
        public WikiCreaturePage CreaturePage(string pageCode) => creatureItems.Values.FirstOrDefault(page => page.PageCode == pageCode);

        public bool HasCreature(ItemStack stack) => creatureItems.ContainsKey(stack.Collectible.Code.Path);

        /// <summary>The page of the creature that an item places, or null.</summary>
        public string CreaturePageFor(string pageCode) => pageCode != null && pageCode.StartsWith("item-") ? creatureItems.GetValueOrDefault(pageCode.Substring("item-".Length))?.PageCode : null;

        /// <summary>A page's text with its numbers filled in and its links to things' own pages made out.</summary>
        public string TextOf(WikiTopic topic) => Regex.Replace(WikiNumbers.Fill(capi, topic.Text), @"\]\(([^)]+)\)", match => Inside.Find(one => one.Code == match.Groups[1].Value) is WikiTopic inside && FirstThing(inside) is ItemStack stack ? "](" + Wiki.PageOf(capi, stack) + ")" : match.Value);

        ItemStack FirstThing(WikiTopic topic) => (ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks") ?? Array.Empty<ItemStack>()).FirstOrDefault(stack => topic.IsAbout(stack.Collectible));

        /// <summary>What mods have written about a thing for its own page, or null.</summary>
        public string InsideFor(ItemStack stack, Uncovered seen = null)
        {
            if (seen?.Found(stack) == false) return null;
            var texts = Inside.Where(topic => topic.IsAbout(stack.Collectible)).Select(topic => Format(TextOf(topic)).TrimEnd()).ToList();
            return texts.Count == 0 ? null : string.Join("\n\n", texts);
        }

        static string WithNote(string text) => text + "\n\n" + Lang.Get("research:wiki-numbers");

        /// <summary>Links to the pages of what a thing is a part of, or null.</summary>
        public string WholesFor(WikiFamily part, Uncovered seen = null)
        {
            var links = new List<string>();
            foreach (WikiWhole whole in Families?.Wholes?.WholesOf(part) ?? Enumerable.Empty<WikiWhole>())
            {
                if (whole.Family != null && (seen == null ? whole.Family.Versions[0] : whole.Family.Versions.Find(seen.Found)) is ItemStack stack) links.Add(Link(capi, stack, whole.Family.Title));
                else if (Written.Find(topic => WikiTopicPage.Prefix + topic.Code == whole.Page) is WikiTopic written) links.Add(Link(whole.Page, written.Title));
                else if (CreaturePage(whole.Page) is WikiCreaturePage creature && seen?.Opens(creature) != false) links.Add(Link(whole.Page, creature.Title));
            }
            return links.Count == 0 ? null : string.Join(", ", links);
        }

        /// <summary>Links to the pages that explain how to use a thing, or null.</summary>
        public string LinksFor(ItemStack stack, Uncovered seen = null)
        {
            var links = guides.Where(guide => guide.IsAbout(stack.Collectible)).Select(guide => Link(guide.Code, GuideTitle(guide.Code)))
                .Concat(Written.Where(topic => topic.IsAbout(stack.Collectible) && seen?.Found(stack) != false).Select(topic => Link(WikiTopicPage.Prefix + topic.Code, topic.Title))).ToList();
            if (creatureItems.TryGetValue(stack.Collectible.Code.Path, out WikiCreaturePage creature) && seen?.Opens(creature) != false) links.Insert(0, Link(creature.PageCode, creature.Title));
            links.AddRange(clothes.Where(set => set.Holds(stack) && seen?.Opens(set) != false).Select(set => Link(set.PageCode, set.Title)));
            return links.Count == 0 ? null : string.Join("\n", links.Select(link => "• " + link));
        }

        /// <summary>The game lists creatures by name only, such as those that eat a thing. Turns the names into links to their pages, or gives null if it isn't such a list.</summary>
        string LinkCreatures(string text)
        {
            string[] names = text.Trim().Split(", ");
            if (names.Count(creaturePages.ContainsKey) * 2 < names.Length) return null;
            return string.Join(", ", names.Select(name => creaturePages.TryGetValue(name, out string page) ? Link(page, name) : name)) + "\n";
        }

        public IEnumerable<RichTextComponentBase> LinkCreatures(RichTextComponentBase[] parts)
        {
            foreach (RichTextComponentBase part in parts)
            {
                string links = part.GetType() == typeof(RichTextComponent) ? LinkCreatures(((RichTextComponent)part).DisplayText) : null;
                if (links == null)
                {
                    yield return part;
                    continue;
                }
                var linked = VtmlUtil.Richtextify(capi, links, ((RichTextComponent)part).Font);
                linked[0].PaddingLeft = part.PaddingLeft;
                foreach (RichTextComponentBase link in linked) yield return link;
                part.Dispose();
            }
        }

        public static string Link(string page, string words) => "<a href=\"handbook://" + page + "\">" + words + "</a>";

        public static string Link(ICoreClientAPI capi, ItemStack stack, string words = null)
        {
            string page = Wiki.PageOf(capi, stack);
            words ??= stack.GetName();
            // Some codes have attributes in quotes, which a link can't hold
            return page.Contains('"') || !HasPage(capi, stack) ? words : Link(page, words);
        }

        static ItemStack[] listed;
        static HashSet<string> listedPages = new();

        /// <summary>Whether the handbook lists a thing; not all things that can be traded or found have a page.</summary>
        public static bool HasPage(ICoreClientAPI capi, ItemStack stack)
        {
            var all = ObjectCacheUtil.TryGet<ItemStack[]>(capi, "handbookallstacks");
            if (all != listed) (listed, listedPages) = (all, (all ?? Array.Empty<ItemStack>()).Select(one => Wiki.PageOf(capi, one)).ToHashSet());
            return listedPages.Contains(Wiki.PageOf(capi, stack));
        }

        /// <summary>"Game Mechanic: Farming" is just "Farming".</summary>
        static string GuideTitle(string code)
        {
            string title = Lang.Get(code + "-title");
            int colon = title.IndexOf(": ", StringComparison.Ordinal);
            return colon > 0 ? title.Substring(colon + 2) : title;
        }

        /// <summary>Turns the plain form of the text files into what the game's text windows read.</summary>
        public static string Format(string text)
        {
            var result = new StringBuilder();
            foreach (string line in text.Split('\n'))
            {
                if (line.StartsWith("# ")) result.Append("<strong>").Append(line.AsSpan(2)).Append("</strong>");
                else if (line.StartsWith("- ")) result.Append("• ").Append(line.AsSpan(2));
                else result.Append(line);
                result.Append('\n');
            }
            string formatted = Regex.Replace(result.ToString(), @"\*\*(.+?)\*\*", "<strong>$1</strong>");
            return Regex.Replace(formatted, @"\[([^\]]+)\]\(([^)]+)\)", match => Link(PageCode(match.Groups[2].Value), match.Groups[1].Value));
        }

        /// <summary>Links in a text name another page of the wiki, or a page of the game's by its full code.</summary>
        public static string PageCode(string target) => Regex.IsMatch(target, "^(craftinginfo|gamemechanicinfo|item|block)-") ? target : WikiTopicPage.Prefix + target;
    }

    public class WikiTopicPage : GuiHandbookTextPage
    {
        public const string Prefix = "wiki-", StoryTab = "wikistory";
        readonly System.Func<string> body;
        /// <summary>Whether a player has uncovered the page.</summary>
        public System.Func<Uncovered, bool> OpensWhen = _ => true;
        /// <summary>The text for a player who has uncovered only some of it. Null if the page is either there or not.</summary>
        public System.Func<Uncovered, string> Partly;
        public System.Func<WikiFamilies> Families;

        /// <param name="searchText">What the search box looks through.</param>
        /// <param name="body">Makes the text when the page is opened, since tables take a moment and creatures arrive from the server later.</param>
        public WikiTopicPage(string code, string title, string searchText, System.Func<string> body, string category = "wikitopic")
        {
            pageCode = Prefix + code;
            Title = title;
            Text = searchText;
            categoryCode = category;
            this.body = body;
        }

        public override PageText GetPageText() => new() { Title = Title.ToSearchFriendly(), Text = Text };

        public virtual RichTextComponentBase[] Parts(ICoreClientAPI capi, ActionConsumable<string> openPage, Uncovered seen = null)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2);
            var title = VtmlUtil.Richtextify(capi, "<strong>" + Title + "</strong>\n\n", CairoFont.WhiteSmallishText());
            if (Families?.Invoke()?.Wholes?.PartsOf(PageCode) is { Count: > 0 } its) title = title.Concat(WikiWholes.Section(capi, "research:part-whole", its, seen, openPage)).ToArray();
            return title.Concat(VtmlUtil.Richtextify(capi, WikiTopics.Format(seen != null && Partly != null ? Partly(seen) : body()), font)).ToArray();
        }

        public override void ComposePage(GuiComposer detailViewGui, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openDetailPageFor) =>
            detailViewGui.AddRichtext(Parts(detailViewGui.Api, openDetailPageFor), textBounds, "richtext");
    }
}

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

        public bool IsAbout(CollectibleObject thing) => Things.Any(pattern => WildcardUtil.Match(pattern, thing.Code));

        /// <summary>
        /// Reads pages in this form, where "things" and "tab" may be left out:
        /// <code>
        /// == code | Title
        /// things: game:quern-*, game:flour-*
        /// tab: wikistory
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
                    if (topics.TryGetValue(topic.Code, out WikiTopic english))
                    {
                        english.Title = topic.Title;
                        english.Text = topic.Text;
                    }
                    else
                    {
                        topics[topic.Code] = topic;
                        Written.Add(topic);
                    }
                }
            }
            foreach (var (asset, links) in capi.Assets.GetMany<Dictionary<string, string[]>>(capi.Logger, Folder + "guides.json"))
            {
                guides.AddRange(links.Select(link => new WikiTopic { Code = link.Key, Things = WikiTopic.Patterns(link.Value) }));
            }
        }

        public List<WikiPlace> Places { get; private set; } = new();
        List<WikiClothesPage> clothes = new();

        public void SetNature(CreaturePacket packet) => (Creatures, Places) = (packet.Creatures ?? new(), packet.Places ?? new());

        public void AddPages(List<GuiHandbookPage> pages)
        {
            foreach (WikiTopic topic in Written.OrderBy(topic => topic.Title, StringComparer.CurrentCulture)) 
            {
                // What the search finds would give the story away
                bool story = topic.Tab == WikiTopicPage.StoryTab;
                pages.Add(new WikiTopicPage(topic.Code, topic.Title, story ? "" : topic.Text, () => (story ? Lang.Get("research:wiki-spoilers") + "\n\n" : "") + WithNote(topic.Text), topic.Tab));
            }
            foreach (var (code, make) in WikiTables.All) pages.Add(new WikiTopicPage("table-" + code, Lang.Get("research:table-" + code), "", () => make(capi, this), WikiTables.TabOf(code)));
            pages.AddRange(WikiTables.Traders(capi));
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
        }

        public bool HasCreature(ItemStack stack) => creatureItems.ContainsKey(stack.Collectible.Code.Path);

        /// <summary>The page of the creature that an item places, or null.</summary>
        public string CreaturePageFor(string pageCode) => pageCode != null && pageCode.StartsWith("item-") ? creatureItems.GetValueOrDefault(pageCode.Substring("item-".Length))?.PageCode : null;

        static string WithNote(string text) => text + "\n\n" + Lang.Get("research:wiki-numbers");

        /// <summary>Links to the pages that explain how to use a thing, or null.</summary>
        public string LinksFor(ItemStack stack)
        {
            var links = guides.Where(guide => guide.IsAbout(stack.Collectible)).Select(guide => Link(guide.Code, GuideTitle(guide.Code)))
                .Concat(Written.Where(topic => topic.IsAbout(stack.Collectible)).Select(topic => Link(WikiTopicPage.Prefix + topic.Code, topic.Title))).ToList();
            if (creatureItems.TryGetValue(stack.Collectible.Code.Path, out WikiCreaturePage creature)) links.Insert(0, Link(creature.PageCode, creature.Title));
            links.AddRange(clothes.Where(set => set.Holds(stack)).Select(set => Link(set.PageCode, set.Title)));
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

        public virtual RichTextComponentBase[] Parts(ICoreClientAPI capi, ActionConsumable<string> openPage)
        {
            CairoFont font = CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2);
            var title = VtmlUtil.Richtextify(capi, "<strong>" + Title + "</strong>\n\n", CairoFont.WhiteSmallishText());
            return title.Concat(VtmlUtil.Richtextify(capi, WikiTopics.Format(body()), font)).ToArray();
        }

        public override void ComposePage(GuiComposer detailViewGui, ElementBounds textBounds, ItemStack[] allstacks, ActionConsumable<string> openDetailPageFor) =>
            detailViewGui.AddRichtext(Parts(detailViewGui.Api, openDetailPageFor), textBounds, "richtext");
    }
}

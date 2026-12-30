using System;
using System.Collections.Generic;
using System.Linq;
using Cairo;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Something that comes apart into things of its own, such as a tree or an animal. Its parts are told on its page instead of being listed. From config/wiki/pages.json of any mod.</summary>
    public class WikiWholeRule
    {
        /// <summary>The item or block whose page it is.</summary>
        public string[] Things = Array.Empty<string>();
        /// <summary>Or the pages of the wiki that aren't about a thing, without "wiki-". "creatures" stands for every creature that leaves the parts.</summary>
        public string[] Pages = Array.Empty<string>();
        public string[] Parts = Array.Empty<string>();
    }

    /// <summary>One page and what it has the parts of.</summary>
    public record WikiWhole(WikiFamily Family, string Page, List<WikiFamily> Parts);

    /// <summary>Knows what is a part of what.</summary>
    public class WikiWholes
    {
        /// <summary>The page of a <see cref="WikiWhole"/> that stands for every creature that leaves the parts.</summary>
        public const string AnyCreature = "wiki-creatures";

        readonly List<WikiWhole> all = new();
        readonly ILookup<WikiFamily, WikiWhole> byPart;

        public WikiWholes(IEnumerable<WikiWholeRule> rules, List<WikiFamily> families)
        {
            List<WikiFamily> Fitting(string[] codes)
            {
                AssetLocation[] patterns = WikiTopic.Patterns(codes);
                return families.Where(family => family.Versions.Any(stack => patterns.Any(pattern => WildcardUtil.Match(pattern, stack.Collectible.Code)))).ToList();
            }
            foreach (WikiWholeRule rule in rules)
            {
                WikiFamily whole = rule.Things.Length == 0 ? null : Fitting(rule.Things).FirstOrDefault();
                var parts = Fitting(rule.Parts).Where(part => part != whole).ToList();
                if (parts.Count == 0) continue;
                if (whole != null) all.Add(new WikiWhole(whole, null, parts));
                all.AddRange(rule.Pages.Select(page => new WikiWhole(null, WikiTopicPage.Prefix + page, parts)));
            }
            byPart = all.SelectMany(whole => whole.Parts.Select(part => (part, whole))).ToLookup(pair => pair.part, pair => pair.whole);
        }

        public bool IsPart(WikiFamily family) => byPart.Contains(family);
        /// <summary>Whether its place in the list is on the page of the whole. What a plant gives to eat is listed under Food too.</summary>
        public static bool IsTucked(WikiFamily part) => WikiFamilies.GroupOf(WikiFamilies.CategoryPrefix + part.Category) != "food";
        public IEnumerable<WikiWhole> WholesOf(WikiFamily part) => byPart[part];
        public List<WikiFamily> PartsOf(WikiFamily whole) => all.Where(one => one.Family != null && one.Family == whole).SelectMany(one => one.Parts).Distinct().ToList();
        public List<WikiFamily> PartsOf(string page) => all.Where(one => one.Page == page).SelectMany(one => one.Parts).Distinct().ToList();

        /// <summary>Pictures and names of the parts. In a journal, of those the player has found.</summary>
        public static List<RichTextComponentBase> Section(ICoreClientAPI capi, string title, List<WikiFamily> parts, Uncovered seen, ActionConsumable<string> openPage)
        {
            var known = parts.Select(part => (part, stack: seen == null ? part.Versions[0] : part.Versions.Find(seen.Found))).Where(one => one.stack != null).ToList();
            if (parts.Count == 0) return new();
            var section = Wiki.Section(capi, title, null);
            if (known.Count > 0)
            {
                section.Add(new WikiListTile(capi, known.Select(one => one.stack).ToList(), stack => openPage(Wiki.PageOf(capi, stack))));
                section.Add(new ClearFloatTextComponent(capi, 3));
                section.AddRange(VtmlUtil.Richtextify(capi, string.Join(", ", known.Select(one => WikiTopics.Link(capi, one.stack, one.part.Title))) + "\n", CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2)));
            }
            if (known.Count < parts.Count) section.AddRange(VtmlUtil.Richtextify(capi, Uncovered.Grey(Lang.Get("research:part-parts", parts.Count - known.Count)) + "\n", CairoFont.WhiteDetailText()));
            section.Add(new ClearFloatTextComponent(capi, 7));
            return section;
        }
    }
}

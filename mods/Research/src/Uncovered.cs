using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>
    /// How much of the wiki a player has uncovered. The journal is the wiki seen through this: the same pages, with only the kinds of a thing
    /// that were found, and with each section filled in once the player has done what it is about. All rules on what uncovers what are here.
    /// </summary>
    public class Uncovered
    {
        readonly ICoreClientAPI capi;
        readonly KnownRecipes recipes;
        readonly WikiFamilies families;
        readonly HashSet<CollectibleObject> found = new();
        readonly HashSet<string> names = new(), met = new(), hunted = new();
        /// <summary>What was done with any version of a thing.</summary>
        readonly Dictionary<object, HashSet<string>> deeds = new();
        readonly Dictionary<CollectibleObject, bool> foundByName = new();
        public KnowledgeBook Book { get; }

        /// <summary>What a player can do to learn about a thing, as facts note it.</summary>
        public const string Broke = "drops", Burned = "fuel", Alloyed = "alloyed";

        public Uncovered(ICoreClientAPI capi, KnowledgeBook book, KnownRecipes recipes, WikiFamilies families)
        {
            this.capi = capi;
            this.recipes = recipes;
            this.families = families;
            Book = book;
            foreach (Fact fact in book.Facts.Values)
            {
                if (Subjects.CreatureOf(fact.Subject) is string creature)
                {
                    met.Add(creature);
                    if (fact.Property == Subjects.Hunted) hunted.Add(creature);
                    continue;
                }
                if (Subjects.Resolve(capi.World, fact.Subject) is not CollectibleObject thing) continue;
                if (found.Add(thing)) names.Add(NameOf(thing));
                object kind = KindOf(thing);
                if (!deeds.TryGetValue(kind, out var done)) done = deeds[kind] = new();
                done.Add(fact.Property.Split('/')[0]);
            }
        }

        object KindOf(CollectibleObject thing) => (object)families?.Of(thing) ?? thing;

        static string NameOf(CollectibleObject thing)
        {
            thing = Subjects.Named(thing);
            return thing.ItemClass + thing.Code.Domain + thing.FirstCodePart() + "|" + new ItemStack(thing).GetName();
        }

        /// <summary>Whether the player has come across this kind of a thing, such as walnut logs. Which way a log lies makes no difference.</summary>
        public bool Found(ItemStack stack)
        {
            if (found.Contains(stack.Collectible)) return true;
            if (!foundByName.TryGetValue(stack.Collectible, out bool known)) known = foundByName[stack.Collectible] = names.Contains(NameOf(stack.Collectible));
            return known;
        }

        /// <summary>Found it, or knows how to make it.</summary>
        public bool Knows(ItemStack stack) => Found(stack) || families?.Of(stack) is WikiFamily family && recipes?.Known().ContainsKey(family.Key) == true;

        /// <summary>What was learned with one kind of a thing counts for all kinds.</summary>
        public bool Did(string deed, ItemStack stack) => deeds.GetValueOrDefault(KindOf(stack.Collectible))?.Contains(deed) == true;

        public bool Met(string creature) => met.Contains(creature);
        public bool HasHunted(string creature) => hunted.Contains(creature);

        public bool FoundAny(IEnumerable<AssetLocation> patterns) => found.Any(thing => patterns.Any(pattern => WildcardUtil.Match(pattern, thing.Code)));
        public bool FoundAny(System.Func<CollectibleObject, bool> fits) => found.Any(fits);
        public bool DidAny(string deed) => deeds.Values.Any(done => done.Contains(deed));

        /// <summary>Whether the journal has this page of the wiki. Things aren't asked about here, since the journal makes their pages from what was found.</summary>
        public bool Opens(GuiHandbookPage page) => page switch
        {
            WikiCreaturePage creature => creature.OpensWhen(this),
            WikiTopicPage topic => topic.OpensWhen(this) || families?.Wholes?.PartsOf(topic.PageCode).Any(part => part.Versions.Any(Found)) == true,
            GuiHandbookMealRecipePage => FoundAny(Cookware),
            // The game's own guides are for everyone from the start
            GuiHandbookTextPage => true,
            _ => false
        };
        static readonly AssetLocation[] Cookware = WikiTopic.Patterns(new[] { "game:claypot-*", "game:bowl-*", "game:crock-*" });

        /// <summary>Whether what a link leads to has been uncovered.</summary>
        bool Opens(string pageCode, WikiTopics topics)
        {
            if (families?.Of(pageCode) is WikiFamily family) return family.Versions.Any(stack => GuiHandbookItemStackPage.PageCodeForStack(stack) == pageCode && Knows(stack));
            return topics?.CreaturePage(pageCode) is not WikiCreaturePage creature || Opens(creature);
        }

        /// <summary>Leaves out the lines of a table about what the player hasn't found, and says how many there are.</summary>
        public string Rows(string text, WikiTopics topics)
        {
            var kept = new List<string>();
            string heading = null;
            int missing = 0;
            foreach (string line in text.Split('\n'))
            {
                if (line.StartsWith("# "))
                {
                    heading = line;
                    continue;
                }
                var links = Regex.Matches(line, "handbook://([^\"]+)\"").Select(match => match.Groups[1].Value).ToList();
                if (line.StartsWith("- ") && links.Count > 0 && !links.Any(link => Opens(link, topics)))
                {
                    missing++;
                    continue;
                }
                if (heading != null && line.Trim().Length > 0)
                {
                    kept.Add("");
                    kept.Add(heading);
                    heading = null;
                }
                if (line.Length > 0 || kept.Count > 0 && kept[^1].Length > 0) kept.Add(line);
            }
            string rows = string.Join("\n", kept).TrimEnd();
            return missing == 0 ? rows : rows + "\n\n" + Grey(Lang.Get("research:part-rows", missing));
        }

        public static string Grey(string words) => "<font color=\"#9a9184\">" + words + "</font>";
    }
}

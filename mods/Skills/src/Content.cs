using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Skills
{
    /// <summary>Content that is only used while at least one of the listed mods is installed.</summary>
    public abstract class SkillsDef
    {
        /// <summary>The mod whose file this came from.</summary>
        [JsonIgnore] public string Domain;
        public string[] RequiresMods = Array.Empty<string>();

        public bool Available(ICoreAPI api) => RequiresMods.Length == 0 || RequiresMods.Any(api.ModLoader.IsModEnabled);
    }

    /// <summary>config/skills/categories</summary>
    public class CategoryDef : SkillsDef
    {
        public string Code;
        public double Order = 100;
        /// <summary>Lang key.</summary>
        public string Name;
    }

    /// <summary>config/skills/perks</summary>
    public class PerkDef : SkillsDef
    {
        public string Code;
        public string Category;
        public double Order = 100;
        /// <summary>Lang keys. The text gets the change per rank of each stat, in order.</summary>
        public string Name, Text;
        /// <summary>Experience for each rank; the number of entries is the number of ranks.</summary>
        public int[] Cost = Array.Empty<int>();
        /// <summary>A perk of the same category that has to be learned first, and to which rank.</summary>
        public string Requires;
        public int RequiresRank = 1;
        /// <summary>Added to these player stats for every rank.</summary>
        public Dictionary<string, float> Stats = new();
        /// <summary>The stats are plain numbers (health, degrees) and not shares.</summary>
        public bool Flat;

        public int Ranks => Cost.Length;
    }

    /// <summary>config/skills/xp</summary>
    public class XpRule : SkillsDef
    {
        /// <summary>What was done, see <see cref="Activities"/>. A name with a colon is an event on the server's event bus.</summary>
        public string Activity;
        /// <summary>Codes this applies to, with * as wildcard.</summary>
        public string[] Match = { "*" };
        public string[] Except = Array.Empty<string>();
        public string Category;
        public double Xp;
        /// <summary>How many can be done in a short time before they earn less.</summary>
        public double Free = 10;
        /// <summary>Counts all matching codes as the same task. Without it each code is its own task.</summary>
        public string Task;
        /// <summary>For bus events: the event's attributes that make up the code.</summary>
        public string[] CodeFrom = Array.Empty<string>();
        /// <summary>For bus events: only when at least one of these attributes is true.</summary>
        public string[] WhenAny = Array.Empty<string>();

        /// <summary>Length of the longest pattern that fits, or -1. The most specific rule wins.</summary>
        public int Fit(string code)
        {
            if (Except.Any(pattern => WildcardUtil.Match(pattern, code))) return -1;
            int best = -1;
            foreach (string pattern in Match)
            {
                if (pattern.Length > best && WildcardUtil.Match(pattern, code)) best = pattern.Length;
            }
            return best;
        }
    }

    /// <summary>config/skills/classes</summary>
    public class ClassDef : SkillsDef
    {
        public string Class;
        /// <summary>Skills in which this class earns extra experience.</summary>
        public string[] Categories = Array.Empty<string>();
        /// <summary>Added to the share of general experience.</summary>
        public double GeneralShare;
    }

    /// <summary>All skills, perks and experience rules, from this mod and any other that has files in config/skills.</summary>
    public class SkillsContent
    {
        const string Folder = "config/skills/";

        public List<CategoryDef> Categories { get; private set; } = new();
        public Dictionary<string, PerkDef> Perks { get; private set; } = new();
        public ILookup<string, XpRule> Rules { get; private set; } = Array.Empty<XpRule>().ToLookup(rule => rule.Activity);
        public Dictionary<string, ClassDef> Classes { get; private set; } = new();
        public List<string> Problems { get; } = new();

        public CategoryDef Category(string code) => Categories.Find(category => category.Code == code);
        public IEnumerable<PerkDef> PerksOf(string category) => Perks.Values.Where(perk => perk.Category == category).OrderBy(perk => perk.Order);

        public static SkillsContent Load(ICoreAPI api)
        {
            var content = new SkillsContent();
            var inactive = new HashSet<string>();
            content.Categories = content.Read<CategoryDef>(api, "categories", skipped => inactive.Add(skipped.Code)).GroupBy(category => category.Code).Select(same => same.Last()).OrderBy(category => category.Order).ToList();
            foreach (ClassDef def in content.Read<ClassDef>(api, "classes")) content.Classes[def.Class] = def;

            foreach (PerkDef perk in content.Read<PerkDef>(api, "perks"))
            {
                if (inactive.Contains(perk.Category) && content.Category(perk.Category) == null) continue;
                if (content.Category(perk.Category) == null) content.Problems.Add($"perk {perk.Code}: no category {perk.Category}");
                else if (perk.Ranks == 0 || perk.Cost.Any(cost => cost < 0)) content.Problems.Add($"perk {perk.Code}: needs a cost for each rank");
                else content.Perks[perk.Code] = perk;
            }
            foreach (PerkDef perk in content.Perks.Values.ToList())
            {
                if (perk.Requires == null) continue;
                PerkDef needed = content.Perks.Get(perk.Requires);
                if (needed != null && needed.Category == perk.Category && needed.Ranks >= perk.RequiresRank) continue;
                content.Problems.Add($"perk {perk.Code}: requires {perk.Requires} rank {perk.RequiresRank}, which {perk.Category} doesn't have; ignoring that");
                perk.Requires = null;
            }

            var rules = content.Read<XpRule>(api, "xp");
            foreach (string category in rules.Select(rule => rule.Category).Distinct().Where(code => content.Category(code) == null && !inactive.Contains(code)))
            {
                content.Problems.Add($"experience rules: no category {category}");
            }
            content.Rules = rules.Where(rule => content.Category(rule.Category) != null).ToLookup(rule => rule.Activity);

            foreach (string problem in content.Problems) api.Logger.Warning("[skills] " + problem);
            return content;
        }

        /// <summary>Every file holds a list. Files are read in a fixed order, so a later mod can replace a perk or category by its code.</summary>
        List<T> Read<T>(ICoreAPI api, string kind, Action<T> onSkipped = null) where T : SkillsDef
        {
            var all = new List<T>();
            foreach (IAsset asset in api.Assets.GetMany(Folder + kind + "/").OrderBy(asset => asset.Location.Domain != "skills").ThenBy(asset => asset.Location.ToString(), StringComparer.Ordinal))
            {
                try
                {
                    foreach (T def in JsonConvert.DeserializeObject<List<T>>(asset.ToText()))
                    {
                        def.Domain = asset.Location.Domain;
                        if (def.Available(api)) all.Add(def);
                        else onSkipped?.Invoke(def);
                    }
                }
                catch (JsonException e)
                {
                    Problems.Add($"{asset.Location}: {e.Message}");
                }
            }
            return all;
        }

        /// <summary>The rule that applies in each category for something a player did.</summary>
        public IEnumerable<XpRule> RulesFor(string activity, string code) =>
            Rules[activity]
                .Select(rule => (rule, fit: rule.Fit(code)))
                .Where(entry => entry.fit >= 0)
                .GroupBy(entry => entry.rule.Category)
                .Select(same => same.MaxBy(entry => entry.fit).rule);
    }
}

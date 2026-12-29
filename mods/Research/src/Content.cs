using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Util;

namespace Research
{
    /// <summary>A journal page from assets/*/config/research/pages/. Its sections appear as the player learns the facts they need.</summary>
    public class JournalPageDef
    {
        public string Code;
        /// <summary>Lang key.</summary>
        public string Title;
        public double Order = 100;
        /// <summary>If set, lists the experiments recorded for this process at the end of the page.</summary>
        public string Process;
        /// <summary>Pages of the wiki that explain it, by page code. The titles are lang keys.</summary>
        public Dictionary<string, string> Links = new();
        public JournalSection[] Sections = Array.Empty<JournalSection>();

        public bool IsUnlocked(KnowledgeBook book) => UnlockedSections(book) > 0;
        public int UnlockedSections(KnowledgeBook book) => Sections.Count(section => section.IsUnlocked(book));
    }

    public class JournalSection
    {
        /// <summary>Lang key.</summary>
        public string Text;
        /// <summary>Lang key, shown in place of the text while the section is locked. Without one, a locked section stays hidden.</summary>
        public string Hint;
        /// <summary>Any one of these fact patterns ("subject|property", * allowed) unlocks the section. Empty means always unlocked.</summary>
        public string[] When = Array.Empty<string>();
        /// <summary>All of these are needed as well.</summary>
        public string[] All = Array.Empty<string>();
        /// <summary>The first that applies takes the place of the text.</summary>
        public SectionSwap[] Swaps = Array.Empty<SectionSwap>();

        public SectionSwap SwapIn(IWorldAccessor world) => Swaps.FirstOrDefault(swap => swap.Applies(world));
        public string TextIn(IWorldAccessor world) => SwapIn(world)?.Text ?? Text;

        public bool IsUnlocked(KnowledgeBook book) =>
            (When.Length == 0 || When.Any(book.Matches)) && All.All(book.Matches);
    }

    /// <summary>Something a player notices when examining a thing. From assets/*/config/research/observations/.</summary>
    public class ObservationDef
    {
        public string Code;
        /// <summary>Lang key.</summary>
        public string Text;
        /// <summary>Subject patterns such as "item:game:stone-*".</summary>
        public string[] Match = Array.Empty<string>();
        /// <summary>Optional: a true/false attribute of the item or block...</summary>
        public string Attribute;
        /// <summary>...and the value it must have.</summary>
        public bool AttributeValue = true;
        /// <summary>Only things that burn as fuel.</summary>
        public bool Burns;
        /// <summary>Only things that can be eaten as they are.</summary>
        public bool Edible;

        public bool Fits(CollectibleObject collectible)
        {
            string subject = Subjects.Of(collectible);
            if (Match.Length > 0 && !Match.Any(pattern => WildcardUtil.Match(pattern, subject))) return false;
            if (Attribute != null && (collectible.Attributes?[Attribute].AsBool(false) ?? false) != AttributeValue) return false;
            if (Burns && !(collectible.CombustibleProps?.BurnTemperature > 0)) return false;
            if (Edible && collectible.NutritionProps == null) return false;
            return true;
        }
    }

    /// <summary>One of the library's tabs, from assets/*/config/research/library/categories.json. The first that fits a thing gets it.</summary>
    public class CategoryDef
    {
        public string Code;
        /// <summary>Lang key.</summary>
        public string Title;
        /// <summary>Subject patterns. A category without any condition takes everything left over.</summary>
        public string[] Match = Array.Empty<string>();
        /// <summary>Block materials.</summary>
        public string[] Materials = Array.Empty<string>();
        public bool Tools, Food;

        public bool Fits(CollectibleObject thing)
        {
            if (Match.Length == 0 && Materials.Length == 0 && !Tools && !Food) return true;
            string subject = Subjects.Of(thing);
            return (Tools && thing.Tool != null) || (Food && thing.NutritionProps != null) || Match.Any(pattern => WildcardUtil.Match(pattern, subject))
                || (thing is Block block && Materials.Contains(block.BlockMaterial.ToString()));
        }
    }

    /// <summary>Something the library points out as not found out yet, from assets/*/config/research/library/questions.json.</summary>
    public class QuestionDef
    {
        public string Code;
        /// <summary>Lang key.</summary>
        public string Text;
        /// <summary>Asked about things with any one of these properties (* allowed)...</summary>
        public string[] When = Array.Empty<string>();
        /// <summary>...until any one of these is known...</summary>
        public string[] Unless = Array.Empty<string>();
        /// <summary>...or this property has both a lower and an upper end.</summary>
        public string Range;

        public bool IsOpen(KnowledgeBook book, string subject)
        {
            if (!When.Any(property => book.Matches(subject + "|" + property)) || Unless.Any(property => book.Matches(subject + "|" + property))) return false;
            return Range == null || book.Get(subject, Range) is not { Low: not null, High: not null };
        }
    }

    public class ResearchContent
    {
        public List<JournalPageDef> Pages = new();
        public List<ObservationDef> Observations = new();
        public List<CategoryDef> Categories = new();
        public List<QuestionDef> Questions = new();
        /// <summary>What the test bench offers.</summary>
        public List<LabTestDef> Tests = new();

        /// <summary>One heat test serves every sample; another mod's file can't add a second, only new mixing tests.</summary>
        public LabTestDef HeatTest => Tests.Find(test => test.Kind == LabTestDef.Heat) ?? DefaultHeat;
        static readonly LabTestDef DefaultHeat = new() { Code = "heat", Kind = LabTestDef.Heat };

        public static ResearchContent Load(ICoreAPI api)
        {
            var content = new ResearchContent();
            foreach (var pair in api.Assets.GetMany<JournalPageDef[]>(api.Logger, "config/research/pages/")) content.Pages.AddRange(pair.Value);
            foreach (var pair in api.Assets.GetMany<ObservationDef[]>(api.Logger, "config/research/observations/")) content.Observations.AddRange(pair.Value);
            foreach (var pair in api.Assets.GetMany<LabTestDef[]>(api.Logger, "config/research/tests/")) content.Tests.AddRange(pair.Value);

            foreach (var pair in api.Assets.GetMany<CategoryDef[]>(api.Logger, "config/research/library/categories")) content.Categories.AddRange(pair.Value);
            foreach (var pair in api.Assets.GetMany<QuestionDef[]>(api.Logger, "config/research/library/questions")) content.Questions.AddRange(pair.Value);

            // The one that takes everything comes last, whoever added more
            content.Categories = content.Categories.OrderBy(category => category.Match.Length == 0 && category.Materials.Length == 0 && !category.Tools && !category.Food).ToList();
            content.Pages = content.Pages.OrderBy(page => page.Order).ThenBy(page => page.Code, StringComparer.Ordinal).ToList();
            return content;
        }
    }
}

using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Finds the journal's pages that the player hasn't opened since there was something new on them.</summary>
    public static class JournalNews
    {
        public const string MakePrefix = "research-make-", TextPrefix = "research-";

        /// <summary>The code of each such page, with the day of what is new.</summary>
        public static Dictionary<string, double> Of(IWorldAccessor world, KnowledgeBook book, ResearchContent content, KnownRecipes recipes)
        {
            var news = new Dictionary<string, double>();
            // Things and recipes stay as they are once seen; written pages grow
            foreach (var facts in book.Facts.Values.GroupBy(fact => fact.Subject))
            {
                double day = facts.Min(fact => fact.Day);
                if (book.IsNew(day) && Subjects.CreatureOf(facts.Key) != null) Add(facts.Key, day);
                if (book.IsNew(day) && Subjects.Resolve(world, facts.Key) is CollectibleObject thing) Add(PageOf(thing), day);
            }
            if (recipes != null) foreach (Makeable makeable in recipes.Known().Values) if (book.IsNew(makeable.Day)) Add(MakePrefix + makeable.Family.Key, makeable.Day);
            foreach (JournalPageDef page in content.Pages.Where(page => page.IsUnlocked(book)))
            {
                string code = TextPrefix + page.Code;
                double seen = System.Math.Max(book.LastLooked ?? -1, book.Opened.TryGetValue(code, out double opened) ? opened : -1);
                double attempt = page.Process == null ? -1 : book.Experiments.Where(entry => entry.Process == page.Process).Select(entry => entry.Day).DefaultIfEmpty(-1).Max();
                if (attempt > seen) news[code] = attempt;
                else if (page.UnlockedSections(book) > page.UnlockedSections(book.AsOf(seen)))
                {
                    // The day that the last of its sections came in
                    int all = page.UnlockedSections(book);
                    news[code] = book.Facts.Values.Select(fact => fact.Day).Where(day => day > seen).Distinct().OrderBy(day => day).First(day => page.UnlockedSections(book.AsOf(day)) == all);
                }
            }
            return news;

            void Add(string code, double day)
            {
                if (!book.Opened.ContainsKey(code)) news[code] = day;
            }
        }

        public static string PageOf(CollectibleObject thing) => GuiHandbookItemStackPage.PageCodeForStack(new ItemStack(thing));
    }
}

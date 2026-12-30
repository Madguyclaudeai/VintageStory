using System;
using System.Linq;
using System.Text;
using Vintagestory.API.Common;
using Vintagestory.API.Config;

namespace FoodAndCooking
{
    /// <summary>Wording shared by tooltips, the chat command and the dialog.</summary>
    public static class FoodText
    {
        private static readonly string[] Roman = { "", "I", "II", "III", "IV", "V" };

        public static string Level(int level) => level < Roman.Length ? Roman[level] : level.ToString();

        public static string PerkName(string code) => Lang.Get("foodandcooking:perk-" + code);

        public static string Effect(string effect, float value)
        {
            float shown = effect is "warmth" or "maxhealthExtraPoints" or "perkhours" or "perkslots" ? value : Math.Abs(value) * 100;
            return Lang.Get("foodandcooking:effect-" + effect, Math.Round(shown, 1));
        }

        /// <summary>Lang key of a sauce's own name, from its item code.</summary>
        public static string SauceKey(string sauce)
        {
            var code = new AssetLocation(sauce);
            return code.Domain + ":item-" + code.Path;
        }

        public static string KindKey(string kind) => "foodandcooking:kind-" + kind;

        /// <summary>What the player found out about one sauce. Null if nothing yet.</summary>
        public static string Tried(PlayerFoodState state, string sauce, SaucePairings pairings)
        {
            var kinds = state.TriedPairings.Where(p => p.StartsWith(sauce + "|", StringComparison.Ordinal)).Select(p => p.Substring(sauce.Length + 1)).ToList();
            if (kinds.Count == 0) return null;

            string Names(bool fits) => string.Join(", ", kinds.Where(k => pairings.Fits(sauce, k) == fits).Select(k => Lang.Get(KindKey(k))));
            var parts = new[] { (Names(true), "sauce-good"), (Names(false), "sauce-plain") }.Where(p => p.Item1.Length > 0).Select(p => Lang.Get("foodandcooking:" + p.Item2, p.Item1));
            return string.Join(" ", parts);
        }

        public static string Sauces(PlayerFoodState state, SaucePairings pairings)
        {
            var lines = pairings.Sauces.Select(s => (Name: Lang.Get(SauceKey(s)), Text: Tried(state, s, pairings))).Where(s => s.Text != null).Select(s => s.Name + ": " + s.Text).ToList();
            return lines.Count == 0 ? Lang.Get("foodandcooking:summary-nosauces") : string.Join("\n", lines);
        }

        /// <summary>Until the player knows that a sauce suits the food, its bonus is not given away.</summary>
        public static void AppendRating(StringBuilder dsc, MealRating rating, PlayerFoodState state, SaucePairings pairings)
        {
            if (rating == null) return;
            int level = rating.Level;
            if (rating.Sauce != null)
            {
                bool known = rating.Paired && state != null && rating.Kinds.Any(k => pairings.Fits(rating.Sauce, k) && state.TriedPairings.Contains(PlayerFoodState.Pairing(rating.Sauce, k)));
                if (!known) level = rating.PlainLevel;
                dsc.AppendLine(Lang.Get("foodandcooking:food-sauce" + (known ? "good" : ""), Lang.Get(SauceKey(rating.Sauce))));
            }
            if (rating.Perks.Count == 0) return;
            dsc.AppendLine(Lang.Get("foodandcooking:meal-perks", string.Join(", ",
                rating.Perks.Select(p => PerkName(p.Code) + " " + Level(level) + " (" + Effect(p.Effect, p.PerLevel * level) + ")"))));
        }

        /// <summary>Everything as one text, for the command and the mod's own window.</summary>
        public static string Summary(PlayerFoodState state, FoodPerkConfig config, SaucePairings pairings, double now)
        {
            return string.Join("\n", PerksTitle(state), Perks(state, config, now), "", DishesTitle(state), Dishes(state), "", SaucesTitle, Sauces(state, pairings)).TrimEnd();
        }

        public static string PerksTitle(PlayerFoodState state) => Lang.Get("foodandcooking:summary-perks", state.Active.Count, state.PerkSlots);

        public static string Perks(PlayerFoodState state, FoodPerkConfig config, double now)
        {
            var active = state.Active.Where(a => config.Perk(a.Code) != null).OrderBy(a => a.Until).ToList();
            if (active.Count == 0) return Lang.Get("foodandcooking:summary-noperks");

            return string.Join("\n", active.Select(perk =>
            {
                PerkDef def = config.Perk(perk.Code);
                return Lang.Get("foodandcooking:summary-perk", PerkName(perk.Code), Level(perk.Level),
                    Effect(def.Effect, def.PerLevel * perk.Level), Math.Round(perk.Until - now, 1));
            }));
        }

        public static string DishesTitle(PlayerFoodState state) => Lang.Get("foodandcooking:summary-dishes", state.Dishes.Length);

        public static string SaucesTitle => Lang.Get("foodandcooking:summary-sauces");

        public static string Dishes(PlayerFoodState state)
        {
            var lines = state.Reached.Select(m => Lang.Get("foodandcooking:summary-reached", m.Dishes, Effect(m.Effect, m.Value))).ToList();
            if (state.Next is MilestoneDef next) lines.Add(Lang.Get("foodandcooking:summary-next", next.Dishes, Effect(next.Effect, next.Value)));
            return string.Join("\n", lines);
        }
    }
}

using System;
using System.Linq;
using System.Text;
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

        public static void AppendRating(StringBuilder dsc, MealRating rating)
        {
            if (rating == null || rating.Perks.Count == 0) return;
            dsc.AppendLine(Lang.Get("foodandcooking:meal-perks", string.Join(", ",
                rating.Perks.Select(p => PerkName(p.Code) + " " + Level(rating.Level) + " (" + Effect(p.Effect, p.PerLevel * rating.Level) + ")"))));
        }

        /// <summary>Everything as one text, for the command and the mod's own window.</summary>
        public static string Summary(PlayerFoodState state, FoodPerkConfig config, double now)
        {
            return string.Join("\n", PerksTitle(state), Perks(state, config, now), "", DishesTitle(state), Dishes(state)).TrimEnd();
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

        public static string Dishes(PlayerFoodState state)
        {
            var lines = state.Reached.Select(m => Lang.Get("foodandcooking:summary-reached", m.Dishes, Effect(m.Effect, m.Value))).ToList();
            if (state.Next is MilestoneDef next) lines.Add(Lang.Get("foodandcooking:summary-next", next.Dishes, Effect(next.Effect, next.Value)));
            return string.Join("\n", lines);
        }
    }
}

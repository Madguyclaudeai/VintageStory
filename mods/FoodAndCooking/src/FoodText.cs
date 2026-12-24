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

        public static string Summary(PlayerFoodState state, FoodPerkConfig config, double now)
        {
            var sb = new StringBuilder();
            var active = state.Active;
            sb.AppendLine(Lang.Get("foodandcooking:summary-perks", active.Count, state.PerkSlots));
            foreach (ActivePerk perk in active.OrderBy(a => a.Until))
            {
                if (config.Perk(perk.Code) is not PerkDef def) continue;
                sb.AppendLine(Lang.Get("foodandcooking:summary-perk", PerkName(perk.Code), Level(perk.Level),
                    Effect(def.Effect, def.PerLevel * perk.Level), Math.Round(perk.Until - now, 1)));
            }
            sb.AppendLine();
            sb.AppendLine(Lang.Get("foodandcooking:summary-dishes", state.Dishes.Length));
            foreach (MilestoneDef reached in state.Reached)
            {
                sb.AppendLine(Lang.Get("foodandcooking:summary-reached", reached.Dishes, Effect(reached.Effect, reached.Value)));
            }
            if (state.Next is MilestoneDef next) sb.AppendLine(Lang.Get("foodandcooking:summary-next", next.Dishes, Effect(next.Effect, next.Value)));
            return sb.ToString().TrimEnd();
        }
    }
}

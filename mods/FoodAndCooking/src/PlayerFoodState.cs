using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace FoodAndCooking
{
    public class ActivePerk
    {
        public string Code;
        public int Level;
        public double Until;
    }

    /// <summary>
    /// Active perks and eaten dishes of one entity. Kept in its watched attributes, so it is saved with the
    /// player and its owner's client can show it.
    /// </summary>
    public class PlayerFoodState
    {
        private const string TreeKey = "foodandcooking";
        private const string StatCode = "foodandcooking";

        private readonly EntityAgent entity;
        private readonly FoodPerkConfig config;

        public PlayerFoodState(EntityAgent entity, FoodPerkConfig config)
        {
            this.entity = entity;
            this.config = config;
        }

        private ITreeAttribute Tree => entity.WatchedAttributes.GetOrAddTreeAttribute(TreeKey);
        private double Now => entity.World.Calendar.TotalHours;

        public string[] Dishes => (Tree["dishes"] as StringArrayAttribute)?.value ?? Array.Empty<string>();

        public List<ActivePerk> Active
        {
            get
            {
                var list = new List<ActivePerk>();
                foreach (var entry in Tree.GetOrAddTreeAttribute("active"))
                {
                    if (entry.Value is not ITreeAttribute perk) continue;
                    var active = new ActivePerk { Code = entry.Key, Level = perk.GetInt("level"), Until = perk.GetDouble("until") };
                    if (active.Until > Now) list.Add(active);
                }
                return list;
            }
        }

        public IEnumerable<MilestoneDef> Reached => config.Milestones.Where(m => Dishes.Length >= m.Dishes);
        public MilestoneDef Next => config.Milestones.Where(m => m.Dishes > Dishes.Length).OrderBy(m => m.Dishes).FirstOrDefault();

        private float Bonus(string effect) => Reached.Where(m => m.Effect == effect).Sum(m => m.Value);
        public float PerkHours => config.PerkHours + Bonus("perkhours");
        public int PerkSlots => config.PerkSlots + (int)Bonus("perkslots");

        /// <summary>Applies a rated meal. Returns true if the dish was new to this eater.</summary>
        public bool Eat(MealRating rating)
        {
            bool isNew = !Dishes.Contains(rating.Dish);
            if (isNew) Tree["dishes"] = new StringArrayAttribute(Dishes.Append(rating.Dish).ToArray());

            List<ActivePerk> active = Active;
            foreach (PerkDef perk in rating.Perks)
            {
                ActivePerk current = active.FirstOrDefault(a => a.Code == perk.Code);
                // A plainer meal never takes a better perk away.
                if (current != null && current.Level > rating.Level) continue;
                if (current == null) active.Add(current = new ActivePerk { Code = perk.Code });
                current.Level = rating.Level;
                current.Until = Now + PerkHours;
            }

            var tree = new TreeAttribute();
            foreach (ActivePerk perk in active.OrderByDescending(a => a.Until).ThenByDescending(a => a.Level).Take(PerkSlots))
            {
                var entry = new TreeAttribute();
                entry.SetInt("level", perk.Level);
                entry.SetDouble("until", perk.Until);
                tree[perk.Code] = entry;
            }
            Tree["active"] = tree;
            MarkDirty();
            return isNew;
        }

        /// <summary>Sauces tried on kinds of food, as "sauce|kind".</summary>
        public string[] TriedPairings => (Tree["pairings"] as StringArrayAttribute)?.value ?? Array.Empty<string>();

        public static string Pairing(string sauce, string kind) => sauce + "|" + kind;

        /// <summary>Remembers what a sauce was tried with. Returns the kinds that are new.</summary>
        public string[] Try(string sauce, IEnumerable<string> kinds)
        {
            string[] known = TriedPairings;
            string[] news = kinds.Where(k => !known.Contains(Pairing(sauce, k))).ToArray();
            if (news.Length > 0)
            {
                Tree["pairings"] = new StringArrayAttribute(known.Concat(news.Select(k => Pairing(sauce, k))).ToArray());
                MarkDirty();
            }
            return news;
        }

        public void Reset()
        {
            entity.WatchedAttributes.RemoveAttribute(TreeKey);
            MarkDirty();
        }

        private void MarkDirty() => entity.WatchedAttributes.MarkPathDirty(TreeKey);

        /// <summary>Total of every running perk and reached milestone, by effect.</summary>
        public Dictionary<string, float> Effects()
        {
            var effects = new Dictionary<string, float>();
            foreach (PerkDef perk in config.Perks) effects[perk.Effect] = 0;
            foreach (MilestoneDef milestone in config.Milestones) effects[milestone.Effect] = 0;

            foreach (ActivePerk active in Active)
            {
                if (config.Perk(active.Code) is PerkDef perk) effects[perk.Effect] += perk.PerLevel * active.Level;
            }
            foreach (MilestoneDef milestone in Reached) effects[milestone.Effect] += milestone.Value;
            return effects;
        }

        /// <summary>Sets the stats that differ from what was applied before.</summary>
        public void ApplyStats(Dictionary<string, float> effects, Dictionary<string, float> applied)
        {
            foreach (var effect in effects)
            {
                if (IsSpecial(effect.Key)) continue;
                if (applied.TryGetValue(effect.Key, out float old) && old == effect.Value) continue;

                entity.Stats.Set(effect.Key, StatCode, effect.Value);
                applied[effect.Key] = effect.Value;
                if (effect.Key == "maxhealthExtraPoints") entity.GetBehavior<EntityBehaviorHealth>()?.MarkDirty();
            }
        }

        private static bool IsSpecial(string effect) => effect is "warmth" or "breath" or "perkhours" or "perkslots";

        /// <summary>Slows the loss of breath by the given share while under water.</summary>
        public void ApplyBreath(float share, float seconds)
        {
            var breathe = entity.GetBehavior<EntityBehaviorBreathe>();
            if (share <= 0 || breathe == null || breathe.HasAir || breathe.Oxygen <= 0) return;
            breathe.Oxygen = Math.Min(breathe.MaxOxygen, breathe.Oxygen + Math.Min(share, 0.75f) * seconds * 1000);
        }

        /// <summary>Warms a cold body by the given degrees per in-game hour, never past normal.</summary>
        public void ApplyWarmth(float degreesPerHour, double hours)
        {
            var body = entity.GetBehavior<EntityBehaviorBodyTemperature>();
            if (degreesPerHour <= 0 || hours <= 0 || body == null || body.CurBodyTemperature >= body.NormalBodyTemperature) return;
            body.CurBodyTemperature = Math.Min(body.NormalBodyTemperature, body.CurBodyTemperature + degreesPerHour * (float)Math.Min(hours, 1));
        }
    }
}

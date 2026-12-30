using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Util;

namespace Skills
{
    /// <summary>A learned perk and what was paid for it, so that unlearning gives each kind of experience back.</summary>
    [ProtoContract]
    public class LearnedPerk
    {
        [ProtoMember(1)] public int Rank;
        [ProtoMember(2)] public double PaidXp;
        [ProtoMember(3)] public double PaidGeneral;
        [ProtoMember(4)] public string Category;
    }

    /// <summary>How often a task was done lately.</summary>
    [ProtoContract]
    public class TaskCount
    {
        [ProtoMember(1)] public double Count;
        [ProtoMember(2)] public double Day;
    }

    public enum LearnResult { Learned, Unknown, MaxRank, NeedsPerk, NeedsXp }

    /// <summary>One player's experience and perks.</summary>
    [ProtoContract]
    public class SkillBook
    {
        /// <summary>Unspent experience by category.</summary>
        [ProtoMember(1)] public Dictionary<string, double> Xp = new();
        /// <summary>Unspent general experience.</summary>
        [ProtoMember(2)] public double General;
        [ProtoMember(3)] public Dictionary<string, LearnedPerk> Perks = new();
        /// <summary>By category and task. A task that has an entry was done before.</summary>
        [ProtoMember(4)] public Dictionary<string, TaskCount> Tasks = new();
        /// <summary>Areas of land the player has been to.</summary>
        [ProtoMember(5)] public HashSet<long> Visited = new();

        public bool Dirty;

        public double XpIn(string category) => Xp.Get(category);
        public int RankOf(string perk) => Perks.Get(perk)?.Rank ?? 0;

        // ---- Earning ----

        /// <summary>
        /// The share of its normal experience a task is worth now, and counts it as done. The first time is worth more;
        /// past the free amount it is worth less and less, and it recovers with time.
        /// </summary>
        public double Practise(SkillsConfig config, string category, string task, double quantity, double free, double day)
        {
            string key = category + "|" + task;
            double worth;
            if (Tasks.TryGetValue(key, out TaskCount done))
            {
                double rested = Math.Max(0, day - done.Day) * free * config.RepeatRecovery;
                done.Count = Math.Max(0, done.Count - rested);
                double over = done.Count + quantity - free;
                worth = over <= 0 || free <= 0 ? 1 : Math.Max(config.RepeatFloor, Math.Pow(0.5, over / free));
            }
            else
            {
                Tasks[key] = done = new TaskCount();
                // The bonus is for one, however many were made at once
                worth = 1 + config.FirstTimeBonus / Math.Max(1, quantity);
            }
            done.Count += quantity;
            done.Day = day;
            Dirty = true;
            return worth;
        }

        public void Earn(string category, double xp, double general)
        {
            Xp[category] = XpIn(category) + xp;
            General += general;
            Dirty = true;
        }

        // ---- Spending ----

        /// <summary>Whether the next rank can be learned. Pays with the category's own experience first and general experience for the rest.</summary>
        public LearnResult CanLearn(SkillsContent content, string code, out int cost, out double fromGeneral)
        {
            cost = 0;
            fromGeneral = 0;
            PerkDef perk = content.Perks.Get(code);
            if (perk == null) return LearnResult.Unknown;
            int rank = RankOf(code);
            if (rank >= perk.Ranks) return LearnResult.MaxRank;
            cost = perk.Cost[rank];
            double own = XpIn(perk.Category);
            fromGeneral = Math.Max(0, cost - own);
            if (perk.Requires != null && RankOf(perk.Requires) < perk.RequiresRank) return LearnResult.NeedsPerk;
            return fromGeneral > General ? LearnResult.NeedsXp : LearnResult.Learned;
        }

        public LearnResult Learn(SkillsContent content, string code)
        {
            LearnResult result = CanLearn(content, code, out int cost, out double fromGeneral);
            if (result != LearnResult.Learned) return result;

            string category = content.Perks[code].Category;
            if (!Perks.TryGetValue(code, out LearnedPerk learned)) Perks[code] = learned = new LearnedPerk { Category = category };
            Xp[category] = XpIn(category) - (cost - fromGeneral);
            General -= fromGeneral;
            learned.Rank++;
            learned.PaidXp += cost - fromGeneral;
            learned.PaidGeneral += fromGeneral;
            Dirty = true;
            return result;
        }

        /// <summary>Forgets every perk of a category and returns what they cost.</summary>
        public int Unlearn(string category, double refundShare)
        {
            var codes = Perks.Where(perk => perk.Value.Category == category).Select(perk => perk.Key).ToList();
            foreach (string code in codes)
            {
                Perks.Remove(code, out LearnedPerk learned);
                Earn(category, learned.PaidXp * refundShare, learned.PaidGeneral * refundShare);
            }
            return codes.Count;
        }

        /// <summary>What all learned perks add to each stat. Perks of mods that aren't installed do nothing but are kept.</summary>
        public Dictionary<string, float> StatBonuses(SkillsContent content)
        {
            var bonuses = new Dictionary<string, float>();
            foreach (var (code, learned) in Perks)
            {
                PerkDef perk = content.Perks.Get(code);
                if (perk == null) continue;
                int rank = Math.Min(learned.Rank, perk.Ranks);
                foreach (var (stat, value) in perk.Stats) bonuses[stat] = bonuses.Get(stat) + value * rank;
            }
            return bonuses;
        }
    }
}

using System;
using System.Collections.Generic;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Research
{
    /// <summary>One thing a player knows: a property of a subject, as a value and/or a range it lies in.</summary>
    [ProtoContract]
    public class Fact
    {
        [ProtoMember(1)] public string Subject;
        [ProtoMember(2)] public string Property;
        [ProtoMember(3)] public string Value;
        /// <summary>The true value is at least this.</summary>
        [ProtoMember(4)] public double? Low;
        /// <summary>The true value is at most this.</summary>
        [ProtoMember(5)] public double? High;
        /// <summary>Calendar day it was first learned.</summary>
        [ProtoMember(6)] public double Day;

        public Fact() { }

        public Fact(string subject, string property, string value = null, double? low = null, double? high = null)
        {
            Subject = subject;
            Property = property;
            Value = value;
            Low = low;
            High = high;
        }

        public string Key => KeyOf(Subject, Property);
        public static string KeyOf(string subject, string property) => subject + "|" + property;
        public Fact Clone() => (Fact)MemberwiseClone();
    }

    /// <summary>The outcome of one attempt at a slow process, such as a charcoal pit.</summary>
    [ProtoContract]
    public class ExperimentEntry
    {
        [ProtoMember(1)] public string Process;
        /// <summary>Lang key; Args fill its placeholders.</summary>
        [ProtoMember(2)] public string Outcome;
        [ProtoMember(3)] public string[] Args;
        [ProtoMember(4)] public double Day;

        public bool SameAs(ExperimentEntry other) =>
            Day == other.Day && Process == other.Process && Outcome == other.Outcome && (Args ?? Array.Empty<string>()).AsSpan().SequenceEqual(other.Args ?? Array.Empty<string>());
    }

    /// <summary>Everything one player knows.</summary>
    [ProtoContract]
    public class KnowledgeBook
    {
        public const int MaxExperiments = 200;

        [ProtoMember(1)] public List<Fact> StoredFacts = new();
        [ProtoMember(2)] public List<ExperimentEntry> Experiments = new();

        public readonly Dictionary<string, Fact> Facts = new();
        public bool Dirty;

        [ProtoBeforeSerialization]
        void BeforeSave() => StoredFacts = new List<Fact>(Facts.Values);

        [ProtoAfterDeserialization]
        void AfterLoad()
        {
            StoredFacts ??= new();
            Experiments ??= new();
            foreach (Fact fact in StoredFacts) Facts[fact.Key] = fact;
            StoredFacts.Clear();
        }

        public Fact Get(string subject, string property) => Facts.Get(Fact.KeyOf(subject, property));
        public bool Knows(string subject, string property) => Facts.ContainsKey(Fact.KeyOf(subject, property));

        /// <summary>Adds what is new in the given fact. Returns the updated fact, or null if nothing was learned.</summary>
        public Fact Learn(Fact incoming)
        {
            if (!Facts.TryGetValue(incoming.Key, out Fact known))
            {
                Facts[incoming.Key] = known = incoming.Clone();
                Dirty = true;
                return known;
            }

            bool changed = false;
            if (incoming.Value != null && incoming.Value != known.Value)
            {
                known.Value = incoming.Value;
                changed = true;
            }
            if (incoming.Low is double low && (known.Low == null || low > known.Low))
            {
                known.Low = low;
                changed = true;
                // Only possible if the real value was changed by a mod or update: believe the new reading
                if (known.High <= low) known.High = null;
            }
            if (incoming.High is double high && (known.High == null || high < known.High))
            {
                known.High = high;
                changed = true;
                if (known.Low >= high) known.Low = null;
            }

            if (!changed) return null;
            Dirty = true;
            return known;
        }

        public void Record(ExperimentEntry entry)
        {
            Experiments.Add(entry);
            if (Experiments.Count > MaxExperiments) Experiments.RemoveAt(0);
            Dirty = true;
        }

        /// <summary>Whether any known fact fits a "subject|property" pattern; * matches anything.</summary>
        public bool Matches(string pattern)
        {
            if (Facts.ContainsKey(pattern)) return true;
            if (!pattern.Contains('*')) return false;
            foreach (string key in Facts.Keys)
            {
                if (WildcardUtil.Match(pattern, key)) return true;
            }
            return false;
        }
    }

    public static class Subjects
    {
        public static string Of(CollectibleObject collectible) => (collectible is Block ? "block:" : "item:") + collectible.Code;
        public static string Of(ItemStack stack) => Of(stack.Collectible);
        public static string Process(string code) => "process:" + code;
        public static string KnapShape(string key) => "shape:knapping:" + key;

        public static CollectibleObject Resolve(IWorldAccessor world, string subject)
        {
            if (subject.StartsWith("block:", StringComparison.Ordinal))
            {
                Block block = world.GetBlock(new AssetLocation(subject.Substring(6)));
                return block == null || block.Id == 0 ? null : block;
            }
            if (subject.StartsWith("item:", StringComparison.Ordinal)) return world.GetItem(new AssetLocation(subject.Substring(5)));
            return null;
        }
    }
}

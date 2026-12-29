using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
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

        /// <summary>Everything up to this day counts as seen. What came later is marked as new until its page is opened.</summary>
        [ProtoMember(3)] public double? LastLooked;
        /// <summary>The journal's pages that were opened since then, with the day of the newest finding at that time.</summary>
        [ProtoMember(4)] public Dictionary<string, double> Opened = new();
        /// <summary>The day of the newest finding when the journal was last open. The symbol on the screen shows what came later.</summary>
        [ProtoMember(5)] public double? LastVisit;
        /// <summary>The pages the player marked to find them again.</summary>
        [ProtoMember(6)] public List<string> Bookmarks = new();
        const int MaxOpened = 20000, MaxCodeLength = 300, MaxBookmarks = 2000;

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
            // Books from before there was a mark: everything in them has been seen
            LastLooked ??= NewestDay;
            LastVisit ??= NewestDay;
            Opened ??= new();
            Bookmarks ??= new();
        }

        public double NewestDay => Math.Max(Facts.Values.Select(fact => fact.Day).DefaultIfEmpty(-1).Max(), Experiments.Select(entry => entry.Day).DefaultIfEmpty(-1).Max());
        public bool IsNew(double day) => day > (LastLooked ?? -1);

        /// <summary>The facts that were in the book by a certain day.</summary>
        public KnowledgeBook AsOf(double day)
        {
            var before = new KnowledgeBook();
            foreach (Fact fact in Facts.Values.Where(fact => fact.Day <= day)) before.Facts[fact.Key] = fact;
            return before;
        }

        /// <summary>Takes in that the player opened the journal, opened a page, or is done with all that is new.</summary>
        public void Look(LookedPacket look)
        {
            if (look.Page == null) LastVisit = Math.Max(LastVisit ?? -1, look.Day);
            if (look.All)
            {
                LastLooked = Math.Max(LastLooked ?? -1, look.Day);
                Opened.Clear();
            }
            else if (look.Page != null && look.Page.Length <= MaxCodeLength && (Opened.Count < MaxOpened || Opened.ContainsKey(look.Page))) Opened[look.Page] = look.Day;
            Dirty = true;
        }

        /// <summary>Sets a bookmark or takes it off.</summary>
        public void Mark(BookmarkPacket mark)
        {
            if (string.IsNullOrEmpty(mark.Page) || mark.Page.Length > MaxCodeLength) return;
            Bookmarks.Remove(mark.Page);
            if (mark.On && Bookmarks.Count < MaxBookmarks) Bookmarks.Add(mark.Page);
            Dirty = true;
        }

        public List<Fact> About(ItemStack stack)
        {
            string subject = Subjects.Of(stack);
            return Facts.Values.Where(fact => fact.Subject == subject).ToList();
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

        /// <summary>A kind of creature, by its full code.</summary>
        public static string Creature(string code) => "creature:" + code;
        public static string CreatureOf(string subject) => subject.StartsWith("creature:", StringComparison.Ordinal) ? subject.Substring("creature:".Length) : null;
        /// <summary>What is noted about a creature: seen up close, or killed.</summary>
        public const string Met = "met", Hunted = "hunted";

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

        /// <summary>The game has no name for some blocks, such as the trunks of trees. What they give when broken stands in for them.</summary>
        public static CollectibleObject Named(CollectibleObject thing)
        {
            if (thing is not Block block || HasName(block)) return thing;
            var drops = (block.Drops ?? Array.Empty<BlockDropItemStack>()).Select(drop => drop?.ResolvedItemstack?.Collectible).Where(drop => drop?.Code != null && HasName(drop)).ToList();
            return drops.Find(drop => drop is Block && drop.FirstCodePart() == block.FirstCodePart()) ?? (drops.Count == 1 ? drops[0] : thing);
        }

        /// <summary>What a player sees at a place. A pile of planks is the planks in it.</summary>
        public static CollectibleObject At(IWorldAccessor world, BlockPos pos)
        {
            Block block = world.BlockAccessor.GetBlock(pos);
            if (block.Id == 0 || HasName(Named(block))) return block;
            return block.OnPickBlock(world, pos)?.Collectible is { Code: not null } picked && HasName(picked) ? picked : block;
        }

        /// <summary>The game shows the plain code of what it can't name.</summary>
        public static bool HasName(CollectibleObject thing) => !new ItemStack(thing).GetName().StartsWith(thing.Code.Domain + ":", StringComparison.Ordinal);
    }
}

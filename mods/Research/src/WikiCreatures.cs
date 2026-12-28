using System;
using System.Collections.Generic;
using System.Linq;
using ProtoBuf;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace Research
{
    /// <summary>Server to client on join: what only the server knows about creatures and the making of the land.</summary>
    [ProtoContract]
    public class CreaturePacket
    {
        [ProtoMember(1)] public List<WikiCreature> Creatures = new();
        [ProtoMember(2)] public List<WikiPlace> Places = new();
    }

    [ProtoContract]
    public class WikiCreatureDrop
    {
        [ProtoMember(1)] public string Code;
        [ProtoMember(2)] public bool Block;
        [ProtoMember(3)] public float Amount;
    }

    /// <summary>One kind of creature, such as a male wolf.</summary>
    [ProtoContract]
    public class WikiCreature
    {
        [ProtoMember(1)] public string Code;
        [ProtoMember(2)] public float Health;
        /// <summary>Of its hardest attack, 0 if it has none.</summary>
        [ProtoMember(3)] public float Damage;
        [ProtoMember(4)] public int Tier;
        [ProtoMember(5)] public List<WikiCreatureDrop> Drops = new();
        /// <summary>False if it only comes from elsewhere, such as a birth or a storm; then the fields below say nothing.</summary>
        [ProtoMember(6)] public bool Appears;
        [ProtoMember(7)] public float MinTemp;
        [ProtoMember(8)] public float MaxTemp;
        [ProtoMember(9)] public float MinForest;
        [ProtoMember(10)] public float MinRain;
        /// <summary>0 is the bottom of the world, 1 sea level.</summary>
        [ProtoMember(11)] public float MinY;
        [ProtoMember(12)] public float MaxY;
        [ProtoMember(13)] public bool Hostile;
        [ProtoMember(14)] public int MinLight;
        [ProtoMember(15)] public int MaxLight;
        /// <summary>Whether sunlight doesn't count for the light it needs.</summary>
        [ProtoMember(16)] public bool LampsOnly;
        [ProtoMember(17)] public float SmallestGroup;
        [ProtoMember(18)] public float LargestGroup;
        /// <summary>The block that a dead one left lying turns into, such as a carcass with bones, or null.</summary>
        [ProtoMember(19)] public string Remains;
        [ProtoMember(20)] public float HoursToRemains;

        // ---- Server ----

        public static List<WikiCreature> Collect(ICoreServerAPI sapi)
        {
            var found = new List<WikiCreature>();
            foreach (EntityProperties type in sapi.World.EntityTypes)
            {
                try
                {
                    if (Read(type) is { } creature) found.Add(creature);
                }
                catch (Exception e)
                {
                    sapi.Logger.Warning("[research] No wiki page for creature {0}: {1}", type.Code, e.Message);
                }
            }
            return found;
        }

        static WikiCreature Read(EntityProperties type)
        {
            JsonObject[] behaviors = type.Server?.BehaviorsAsJsonObj;
            JsonObject Behavior(string code) => behaviors?.FirstOrDefault(behavior => behavior["code"].AsString() == code);
            JsonObject health = Behavior("health"), mind = Behavior("taskai");
            // People to talk to and dummies are no creatures
            if (health == null || mind == null || Behavior("conversable") != null) return null;

            var creature = new WikiCreature { Code = type.Code.ToString(), Health = health["maxhealth"].AsFloat(health["currenthealth"].AsFloat(20)) };
            foreach (JsonObject task in mind["aitasks"].AsArray() ?? Array.Empty<JsonObject>())
            {
                float damage = task["damage"].AsFloat();
                if (!task["enabled"].AsBool(true) || damage <= creature.Damage) continue;
                creature.Damage = damage;
                creature.Tier = task["damageTier"].AsInt();
            }
            foreach (JsonObject drop in Behavior("harvestable")?["drops"].AsArray() ?? Array.Empty<JsonObject>())
            {
                NatFloat amount = drop["quantity"].AsObject(NatFloat.One);
                if (amount.avg > 0 && drop["code"].AsString() is { } code)
                {
                    creature.Drops.Add(new WikiCreatureDrop { Code = AssetLocation.Create(code, type.Code.Domain).ToString(), Block = drop["type"].AsString("item") == "block", Amount = amount.avg });
                }
            }

            if (Behavior("deaddecay") is JsonObject decay && decay["decayedBlock"].AsString() is { } remains)
            {
                creature.Remains = AssetLocation.Create(remains, type.Code.Domain).ToString();
                creature.HoursToRemains = decay["hoursToDecay"].AsFloat(96);
            }

            BaseSpawnConditions place = type.Server.SpawnConditions?.Worldgen?.TriesPerChunk?.avg > 0 ? type.Server.SpawnConditions.Worldgen : type.Server.SpawnConditions?.Runtime;
            if (place != null)
            {
                creature.Appears = type.Server.SpawnConditions.Runtime is not { MaxQuantity: 0 } || place is WorldGenSpawnConditions;
                creature.MinTemp = place.MinTemp;
                creature.MaxTemp = place.MaxTemp;
                creature.MinForest = place.MinForest;
                creature.MinRain = place.MinRain;
                creature.MinY = place.MinY;
                creature.MaxY = place.MaxY;
                creature.MinLight = place.MinLightLevel;
                creature.MaxLight = place.MaxLightLevel;
                creature.LampsOnly = place.LightLevelType == EnumLightLevelType.OnlyBlockLight;
                creature.SmallestGroup = Math.Max(1, place.HerdSize.avg - place.HerdSize.var);
                creature.LargestGroup = Math.Max(1, place.HerdSize.avg + place.HerdSize.var);
                creature.Hostile = (type.Server.SpawnConditions.Runtime?.Group ?? place.Group) == "hostile";
            }
            return creature;
        }

        // ---- Client ----

        /// <summary>What it leaves, as far as that has a page.</summary>
        public List<ItemStack> DropsOf(ICoreClientAPI capi) => drops ??= Drops.Select(drop => Stack(capi, drop)).Concat(LeftOvers(capi).Select(drop => drop.ResolvedItemstack)).Where(stack => stack != null).ToList();
        List<ItemStack> drops;

        /// <summary>What the carcass gives when broken.</summary>
        IEnumerable<BlockDropItemStack> LeftOvers(ICoreClientAPI capi) => Remains == null ? Enumerable.Empty<BlockDropItemStack>() :
            capi.World.GetBlock(new AssetLocation(Remains))?.Drops?.Where(drop => drop?.ResolvedItemstack != null && drop.Quantity.avg > 0) ?? Enumerable.Empty<BlockDropItemStack>();

        /// <summary>Creatures share a page if the game groups them ("deer") or else if their codes begin alike.</summary>
        public static string GroupOf(EntityProperties type) => type.Attributes?["handbook"]["groupcode"].AsString() ?? type.Code.Domain + "-" + type.Code.FirstCodePart();

        public static string GroupName(string group) =>
            Lang.GetIfExists(group) ?? Lang.GetIfExists("research:" + group) ?? Plain(group.Substring(group.IndexOf('-') + 1));

        static string Plain(string code) => char.ToUpperInvariant(code[0]) + code.Substring(1).Replace('-', ' ');

        /// <summary>Everything with an item to place it by, which is how the handbook shows a creature.</summary>
        public static IEnumerable<IGrouping<string, EntityProperties>> Groups(ICoreClientAPI capi) => capi.World.EntityTypes
            .Where(type => type?.Code != null && ItemOf(capi, type) != null && type.Class is not ("EntityTrader" or "EntityTradingHumanoid" or "EntityVillager" or "EntityDressedHumanoid"))
            .GroupBy(GroupOf).OrderBy(group => GroupName(group.Key), StringComparer.CurrentCulture);

        public static ItemStack ItemOf(ICoreClientAPI capi, EntityProperties type) =>
            capi.World.GetItem(new AssetLocation(type.Code.Domain, "creature-" + type.Code.Path)) is { IsMissing: false } item ? new ItemStack(item) : null;

        public static string NameOf(EntityProperties type) => Lang.GetMatching(type.Code.Domain + ":item-creature-" + type.Code.Path);

        /// <summary>What makes two creatures the same to a reader.</summary>
        string Facts => string.Join("|", Damage, Tier, string.Join(";", Drops.Select(drop => drop.Code + drop.Amount)), Remains);

        static string Text(string key, params object[] args) => Lang.Get("research:creature-" + key, args);

        static string Number(double value) => Math.Round(value, 2).ToString(GlobalConstants.DefaultCultureInfo);

        public static string Describe(ICoreClientAPI capi, List<EntityProperties> types, List<WikiCreature> all, Uncovered seen = null)
        {
            var codes = types.ToDictionary(type => type.Code.ToString());
            var known = all.Where(creature => codes.ContainsKey(creature.Code)).ToList();
            if (known.Count == 0) return Text("unknown");

            return string.Join("\n\n", known.GroupBy(creature => creature.Facts).Select(same =>
            {
                WikiCreature one = same.First();
                var lines = new List<string> { "# " + string.Join(", ", same.Select(creature => NameOf(codes[creature.Code])).Distinct()) };
                float weakest = same.Min(creature => creature.Health), strongest = same.Max(creature => creature.Health);
                lines.Add("- " + Text("health", weakest == strongest ? Number(weakest) : Text("range", Number(weakest), Number(strongest))) + (one.Damage > 0 ? " " + Text("damage", Number(one.Damage), one.Tier) : ""));
                var homes = same.Where(creature => creature.Appears).ToList();
                if (homes.Count > 0)
                {
                    var where = Where(homes);
                    if (where.Count > 0) lines.Add("- " + Text("lives", string.Join(", ", where)));
                }
                var drops = one.Drops.Select(drop => (drop, stack: Stack(capi, drop))).Where(drop => drop.stack != null).ToList();
                if (drops.Count > 0 && seen != null && !same.Any(creature => seen.HasHunted(creature.Code))) lines.Add("- " + Uncovered.Grey(Lang.Get("research:part-hunt")));
                else if (drops.Count > 0) lines.Add("- " + Text("gives", string.Join(", ", drops.Select(drop => (drop.drop.Amount < 1 ? Math.Round(drop.drop.Amount * 100, 1).ToString(GlobalConstants.DefaultCultureInfo) + "% " : Number(drop.drop.Amount) + " × ") + WikiTopics.Link(capi, drop.stack)))));
                var bones = one.LeftOvers(capi).ToList();
                if (bones.Count > 0 && (seen == null || same.Any(creature => seen.HasHunted(creature.Code)))) lines.Add("- " + Text("remains", Number(one.HoursToRemains / capi.World.Calendar.HoursPerDay), string.Join(", ", bones.Select(drop => Number(drop.Quantity.avg) + " × " + WikiTopics.Link(capi, drop.ResolvedItemstack)))));
                return string.Join("\n", lines);
            }));
        }

        /// <summary>Where and in what company creatures that go by one name appear, in a few words each.</summary>
        public static List<string> Where(List<WikiCreature> homes)
        {
            var where = new List<string>();
            if (homes.Count == 0) return where;
            float coldest = homes.Min(home => home.MinTemp), warmest = homes.Max(home => home.MaxTemp);
            // The defaults mean anywhere
            if (coldest > -30 && warmest < 40) where.Add(Text("between", Number(coldest), Number(warmest)));
            else if (coldest > -30) where.Add(Text("above", Number(coldest)));
            else if (warmest < 40) where.Add(Text("below", Number(warmest)));
            if (homes.Min(home => home.MinForest) >= 0.3f) where.Add(Text("forest"));
            if (homes.Max(home => home.MaxY) < 0.95f) where.Add(Text("deep", Number(homes.Min(home => home.MinY) * 100), Number(homes.Max(home => home.MaxY) * 100)));
            int light = homes.Max(home => home.MaxLight);
            if (light is > 0 and < 32) where.Add(Text(homes.All(home => home.LampsOnly) ? "lamplight" : "light", light));
            int least = homes.Min(home => home.MinLight);
            if (least > 0) where.Add(Text("bright", least));
            double few = Math.Round(homes.Min(home => home.SmallestGroup)), many = Math.Round(homes.Max(home => home.LargestGroup));
            if (many > 1) where.Add(Text("group", few == many ? Number(many) : Text("range", Number(few), Number(many))));
            return where;
        }

        static ItemStack Stack(ICoreClientAPI capi, WikiCreatureDrop drop)
        {
            var code = new AssetLocation(drop.Code);
            CollectibleObject thing = drop.Block ? capi.World.GetBlock(code) : capi.World.GetItem(code);
            // Stand-ins that turn into something random have no page and no name
            return thing == null || thing is ItemStackRandomizer ? null : new ItemStack(thing);
        }
    }

    /// <summary>All kinds of one creature, with pictures.</summary>
    public class WikiCreaturePage : WikiTopicPage
    {
        public new const string Prefix = WikiTopicPage.Prefix + "creature-";
        readonly List<EntityProperties> types;
        readonly System.Func<List<WikiCreature>> creatures;

        public WikiCreaturePage(string group, List<EntityProperties> types, System.Func<List<WikiCreature>> creatures)
            : base("creature-" + group, WikiCreature.GroupName(group), string.Join(" ", types.Select(WikiCreature.NameOf).Distinct()), null, "wikicreature")
        {
            this.types = types;
            OpensWhen = seen => Codes.Any(seen.Met);
            this.creatures = creatures;
        }

        public IEnumerable<string> Codes => types.Select(type => type.Code.ToString());

        public override RichTextComponentBase[] Parts(ICoreClientAPI capi, ActionConsumable<string> openPage, Uncovered seen = null)
        {
            var types = seen == null ? this.types : this.types.Where(type => seen.Met(type.Code.ToString())).ToList();
            var parts = VtmlUtil.Richtextify(capi, "<strong>" + Title + "</strong>\n", CairoFont.WhiteSmallishText()).ToList();
            var pictures = types.Select(type => WikiCreature.ItemOf(capi, type)).Where(stack => stack != null).ToList();
            parts.Add(new ClearFloatTextComponent(capi, 7));
            parts.Add(new WikiListTile(capi, pictures, stack => openPage(Wiki.PageOf(capi, stack))));
            parts.Add(new ClearFloatTextComponent(capi, 7));
            string text = WikiCreature.Describe(capi, types, creatures(), seen) + "\n\n" + (types.Count == this.types.Count ? "" : Uncovered.Grey(Lang.Get("research:part-creatures", this.types.Count - types.Count, "Shift + H")) + "\n\n") + Lang.Get("research:creature-note");
            parts.AddRange(VtmlUtil.Richtextify(capi, WikiTopics.Format(text), CairoFont.WhiteSmallText().WithLineHeightMultiplier(1.2)));
            // Everything that comes from it, in one place
            var codes = types.Select(type => type.Code.ToString()).ToHashSet();
            var families = Families?.Invoke();
            if (families?.Wholes == null) return parts.ToArray();
            var its = creatures().Where(creature => codes.Contains(creature.Code) && seen?.HasHunted(creature.Code) != false).SelectMany(creature => creature.DropsOf(capi)).Select(families.Of).Where(family => family != null);
            parts.AddRange(WikiWholes.Section(capi, "research:part-animal", its.Concat(families.Wholes.PartsOf(PageCode)).Distinct().ToList(), seen, openPage));
            return parts.ToArray();
        }
    }
}

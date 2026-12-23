using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Client;
using Vintagestory.API.Common;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace ModularGear
{
    /// <summary>
    /// Turns the vanilla tools into modular ones. The items keep their codes, so old saves, loot, traders and other mods'
    /// recipes work unchanged, and a world survives removing the mod.
    /// </summary>
    public class ModularGearSystem : ModSystem
    {
        private const string PartAttribute = "modulargear";
        public const string BrokenArrowAttribute = "modulargearBrokenHead";
        private const string ConfigFile = "modulargear.json";

        private ICoreAPI api;
        private readonly Dictionary<string, PartStats> partCache = new Dictionary<string, PartStats>();
        public GearTuning Tuning { get; private set; } = new GearTuning();
        public PartMeshCache Meshes { get; private set; }
        /// <summary>Server only: how many of each were set up, for the log and the test command.</summary>
        public int ToolCount, HeadCount, PartCount, ArrowCount, RecipeCount, FailedRecipes;

        /// <summary>After the items (0.2) and the vanilla recipes (1), so that both are there to build on.</summary>
        public override double ExecuteOrder() => 1.05;

        public override void StartPre(ICoreAPI api)
        {
            this.api = api;
        }

        public override void Start(ICoreAPI api)
        {
            api.RegisterCollectibleBehaviorClass("ModularTool", typeof(CollectibleBehaviorModularTool));
            api.RegisterCollectibleBehaviorClass("ModularHead", typeof(CollectibleBehaviorModularHead));
            api.RegisterCollectibleBehaviorClass("ModularPart", typeof(CollectibleBehaviorModularPart));
            GearPatches.Apply();
        }

        public override void StartClientSide(ICoreClientAPI api)
        {
            Meshes = new PartMeshCache(api);
            // The first moment the server's items are there; nothing is drawn or used before
            api.Event.BlockTexturesLoaded += AttachBehaviors;
        }

        public override void StartServerSide(ICoreServerAPI api)
        {
            GearTestCommand.Register(api, this);
        }

        public override void Dispose()
        {
            Meshes?.Dispose();
            GearPatches.Remove();
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api.Side == EnumAppSide.Server) AttachBehaviors();
        }

        private void AttachBehaviors()
        {
            foreach (Item item in api.World.Items) item?.GetBehavior<CollectibleBehaviorModularTool>()?.Attach(api, this);
        }

        // --- Parts ---

        public PartStats GetPart(ItemStack stack) => stack?.Class == EnumItemClass.Item ? GetPart(stack.Collectible.Code.ToString()) : null;

        /// <summary>Null if the item isn't a part, or no longer exists.</summary>
        public PartStats GetPart(string code)
        {
            lock (partCache)
            {
                if (!partCache.TryGetValue(code, out PartStats stats))
                {
                    JsonObject json = api.World.GetItem(new AssetLocation(code))?.Attributes?[PartAttribute];
                    partCache[code] = stats = json?.Exists == true ? json.AsObject<PartStats>() : null;
                }
                return stats;
            }
        }

        // --- Setup ---

        public override void AssetsLoaded(ICoreAPI api)
        {
            if (api is not ICoreServerAPI sapi) return;

            LoadTuning();
            SetUpParts(sapi);
            SetUpTools(sapi);
            partCache.Clear();

            Mod.Logger.Notification("{0} tools made modular, with {1} heads and {2} parts; {3} recipes added, {4} failed",
                ToolCount, HeadCount, PartCount, RecipeCount, FailedRecipes);
        }

        private void LoadTuning()
        {
            try
            {
                Tuning = api.LoadModConfig<GearTuning>(ConfigFile) ?? new GearTuning();
                api.StoreModConfig(Tuning, ConfigFile);
            }
            catch (Exception e)
            {
                // Don't overwrite a file someone is in the middle of editing
                Mod.Logger.Error("Could not read ModConfig/{0}, using the defaults: {1}", ConfigFile, e.Message);
                Tuning = new GearTuning();
            }
        }

        private void SetUpParts(ICoreServerAPI sapi)
        {
            List<PartEntry> entries = sapi.Assets.GetMany<PartEntry[]>(Mod.Logger, "config/modulargear/parts").Values.SelectMany(e => e).ToList();

            foreach (Item item in sapi.World.Items)
            {
                if (item?.Code == null) continue;

                PartEntry entry = entries.FirstOrDefault(e => WildcardUtil.Match(new AssetLocation(e.Match), item.Code));
                if (entry != null) GearItems.EditAttributes(item)[PartAttribute] = GearItems.ToJson(entry.Stats);

                PartStats stats = item.Attributes?[PartAttribute]?.AsObject<PartStats>();
                if (stats == null || stats.Kinds.Length == 0) continue;

                AddTags(sapi, item, stats);
                GearItems.AddBehavior(item, new CollectibleBehaviorModularPart(item), null);
                PartCount++;
            }
        }

        private void AddTags(ICoreServerAPI sapi, Item item, PartStats stats)
        {
            var tags = sapi.CollectibleTagRegistry.SlowEnumerateTagNames(item.Tags).ToList();
            tags.AddRange(stats.Kinds.Select(GearRecipes.TagOf));
            // A plain stick makes the vanilla tool, so only better handles count as hafts
            if (stats.Is(PartKind.Handle) && stats.Life > Tuning.DefaultHandleLife) tags.Add(GearRecipes.HaftTag);

            if (sapi.CollectibleTagRegistry.TryRegisterAndCreateTagSetAndLogIssues(out var set, tags) == TagRegistryError.None) item.Tags = set;
        }

        private void SetUpTools(ICoreServerAPI sapi)
        {
            GearRecipes recipes = new GearRecipes(sapi);
            List<GearProfileFile> files = sapi.Assets.GetMany<GearProfileFile>(Mod.Logger, "config/modulargear/tools").Values.ToList();
            var hafting = files.SelectMany(f => f.Hafting).GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Last().Value);
            List<GearProfile> profiles = files.SelectMany(f => f.Profiles).ToList();
            var scrap = new Dictionary<string, string>();

            // By code, not by id: recipe order must not depend on when a world first saw an item
            foreach (Item item in sapi.World.Items.Where(i => i?.Code != null).OrderBy(i => i.Code.ToString(), StringComparer.Ordinal))
            {
                GearProfile profile = profiles.FirstOrDefault(p => Matches(p.Match, item) && !Matches(p.Skip, item));
                if (profile == null || item.Durability <= 1) continue;

                ToolSetup setup = Resolve(sapi, item, profile, hafting);
                GearItems.AddBehavior(item, new CollectibleBehaviorModularTool(item), JObject.FromObject(setup));
                // A broken tool counts as no tool, but still belongs on a tool rack
                GearItems.EditAttributes(item)["rackable"] = true;
                ToolCount++;

                if (setup.HeadItem != null)
                {
                    Item head = sapi.World.GetItem(new AssetLocation(setup.HeadItem));
                    if (!head.HasBehavior<CollectibleBehaviorModularHead>())
                    {
                        GearItems.AddBehavior(head, new CollectibleBehaviorModularHead(head), null);
                        HeadCount++;
                    }
                    scrap[setup.HeadItem] = setup.Material;
                }
                else if (setup.Parts.Length == 0) scrap[item.Code.ToString()] = setup.Material;

                recipes.AddFor(item, setup, profile);
            }

            SetUpArrows(sapi, files);
            AddMending(sapi, recipes);

            foreach (var (code, material) in scrap) recipes.AddScrap(code, material);
            RecipeCount = recipes.Loaded;
            FailedRecipes = recipes.Failed;
        }

        private void AddMending(ICoreServerAPI sapi, GearRecipes recipes)
        {
            var mending = sapi.Assets.GetMany<ArmorFile>(Mod.Logger, "config/modulargear/armor").Values.SelectMany(f => f.Mending).ToList();
            foreach (Item item in sapi.World.Items.Where(i => i is ItemArmorPiece).OrderBy(i => i.Code.ToString(), StringComparer.Ordinal))
            {
                string made = item.Variant["construction"] + "-" + item.Variant["material"];
                string with = mending.FirstOrDefault(m => WildcardUtil.Match(m.Key, made)).Value?.Replace("{material}", item.Variant["material"]);
                if (with != null) recipes.AddMending(item, with);
            }
        }

        /// <summary>Notes on every arrow which head can be picked up when it breaks.</summary>
        private void SetUpArrows(ICoreServerAPI sapi, List<GearProfileFile> files)
        {
            foreach (Item item in sapi.World.Items)
            {
                if (item?.Code == null) continue;
                string head = files.SelectMany(f => f.Arrows).FirstOrDefault(a => WildcardUtil.Match(new AssetLocation(a.Key), item.Code)).Value;
                head = head?.Replace("{material}", item.LastCodePart());
                if (head == null || sapi.World.GetItem(new AssetLocation(head)) == null) continue;

                GearItems.EditAttributes(item)[BrokenArrowAttribute] = head;
                ArrowCount++;
            }
        }

        private ToolSetup Resolve(ICoreServerAPI sapi, Item item, GearProfile profile, Dictionary<string, EnumHafting> hafting)
        {
            string material = item.LastCodePart();
            if (profile.MaterialPrefix != null && material.StartsWith(profile.MaterialPrefix)) material = material.Substring(profile.MaterialPrefix.Length);

            hafting.TryGetValue(material, out EnumHafting how);
            string head = profile.Head?.Replace("{material}", material);

            ToolSetup setup = new ToolSetup
            {
                Material = material,
                Hafting = how,
                HeadItem = head != null && sapi.World.GetItem(new AssetLocation(head)) != null ? head : null,
                Parts = profile.Parts.Where(p => p != PartKind.Binding || how != EnumHafting.Eyed).ToArray(),
                Sharpenable = profile.Sharpenable,
                WorksWhenWorn = profile.WorksWhenWorn,
                DullAttack = profile.DullAttack,
                Textures = profile.Textures,
                Tuning = Tuning
            };

            foreach (var (pattern, parts) in profile.DefaultParts)
            {
                if (WildcardUtil.Match(new AssetLocation(pattern), item.Code)) setup.DefaultParts = parts;
            }
            return setup;
        }

        private static bool Matches(string[] patterns, Item item)
        {
            return patterns.Any(p => WildcardUtil.Match(new AssetLocation(p), item.Code));
        }
    }

    /// <summary>Changes to loaded items, made on the server before it sends them to clients.</summary>
    internal static class GearItems
    {
        private static readonly Newtonsoft.Json.JsonSerializer serializer = Newtonsoft.Json.JsonSerializer.Create(new Newtonsoft.Json.JsonSerializerSettings
        {
            Converters = { new AssetLocationAsText() }
        });

        public static JObject ToJson(object data) => JObject.FromObject(data, serializer);

        /// <summary>The attributes of one item, safe to change: variants can share the same object.</summary>
        public static JObject EditAttributes(Item item)
        {
            JObject own = item.Attributes?.Token is JObject shared ? (JObject)shared.DeepClone() : new JObject();
            item.Attributes = new JsonObject(own);
            return own;
        }

        /// <summary>The properties are stored as text because that is what the server sends to clients.</summary>
        public static void AddBehavior(Item item, CollectibleBehavior behavior, JObject properties)
        {
            behavior.Initialize(new JsonObject(properties ?? new JObject()));
            item.CollectibleBehaviors = item.CollectibleBehaviors.Append(behavior).ToArray();
        }
    }

    /// <summary>Writes an AssetLocation as "domain:path", the form the game reads back.</summary>
    internal class AssetLocationAsText : Newtonsoft.Json.JsonConverter<AssetLocation>
    {
        public override bool CanRead => false;

        public override AssetLocation ReadJson(Newtonsoft.Json.JsonReader reader, Type type, AssetLocation existing, bool hasExisting, Newtonsoft.Json.JsonSerializer serializer)
        {
            throw new NotSupportedException();
        }

        public override void WriteJson(Newtonsoft.Json.JsonWriter writer, AssetLocation value, Newtonsoft.Json.JsonSerializer serializer)
        {
            writer.WriteValue(value.ToString());
        }
    }
}

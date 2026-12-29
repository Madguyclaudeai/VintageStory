using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.API.Server;
using Vintagestory.API.Util;

namespace StoneAge
{
    public class StoneAgeMod : ModSystem
    {
        static readonly string[] Stones = { "chert", "granite", "andesite", "basalt", "obsidian", "peridotite", "flint" };
        static readonly string[] ToolPrefixes = { "axe-", "axe-bone-", "knife-generic-", "knife-generic-bone", "shovel-", "hoe-", "spear-generic-" };

        static readonly string[] OwnTools = { "knife-shell", "shovel-shell", "pick-antler" };

        public RackRecipes RackRecipes { get; private set; }

        public override void Start(ICoreAPI api)
        {
            api.RegisterBlockClass("StoneAge.BlockShelter", typeof(BlockShelter));
            api.RegisterBlockClass("StoneAge.BlockShelterPart", typeof(BlockShelterPart));
            api.RegisterBlockClass("StoneAge.BlockDryingRack", typeof(BlockDryingRack));
            api.RegisterBlockEntityClass("StoneAge.DryingRack", typeof(BlockEntityDryingRack));
            api.RegisterCollectibleBehaviorClass("StoneAge.Hafted", typeof(BehaviorHafted));
            api.RegisterEntityBehaviorClass("stoneage.sinew", typeof(EntityBehaviorSinew));
            RackRecipes = new RackRecipes(api);
        }

        public override void StartServerSide(ICoreServerAPI api) => StoneAgeTest.Register(api);

        public override void AssetsFinalize(ICoreAPI api)
        {
            // Both of these reach the client with the item and entity types
            if (api.Side != EnumAppSide.Server) return;
            AddHafting(api);
            AddSinew(api);
            RackRecipes.Load();
        }

        static void AddHafting(ICoreAPI api)
        {
            int count = 0;
            var tools = ToolPrefixes.SelectMany(prefix => Stones, (prefix, stone) => new AssetLocation("game", prefix + stone))
                .Concat(OwnTools.Select(code => new AssetLocation("stoneage", code)));
            foreach (AssetLocation code in tools)
            {
                Item item = api.World.GetItem(code);
                if (item == null || item.HasBehavior<BehaviorHafted>()) continue;
                var behavior = new BehaviorHafted(item);
                behavior.Initialize(new JsonObject(new JObject()));
                item.CollectibleBehaviors = item.CollectibleBehaviors.Append(behavior);
                count++;
            }
            api.Logger.VerboseDebug("[stoneage] {0} stone, shell and antler tools can be bound with cord and tar", count);
        }

        /// <summary>Every animal that gives a hide also gives sinew, other mods' animals included.</summary>
        static void AddSinew(ICoreAPI api)
        {
            int count = 0;
            foreach (EntityProperties type in api.World.EntityTypes)
            {
                JsonObject[] behaviors = type.Server?.BehaviorsAsJsonObj;
                if (behaviors == null || behaviors.Any(b => b["code"].AsString() == "stoneage.sinew")) continue;
                int amount = 0;
                foreach (JsonObject behavior in behaviors)
                {
                    if (behavior["code"].AsString() != "harvestable" || behavior["drops"].Token is not JArray drops) continue;
                    foreach (JToken drop in drops)
                    {
                        string code = (drop as JObject)?.GetValue("code", StringComparison.OrdinalIgnoreCase)?.ToString();
                        amount = Math.Max(amount, SinewFor(code));
                    }
                }
                if (amount == 0) continue;
                type.Server.BehaviorsAsJsonObj = behaviors.Append(new JsonObject(new JObject { ["code"] = "stoneage.sinew", ["quantity"] = amount }));
                count++;
            }
            api.Logger.VerboseDebug("[stoneage] {0} kinds of animal give sinew", count);
        }

        static int SinewFor(string dropCode)
        {
            if (dropCode == null || !dropCode.Contains("hide-")) return 0;
            if (dropCode.Contains("bear") || dropCode.Contains("huge")) return 4;
            if (dropCode.Contains("large")) return 3;
            return dropCode.Contains("medium") ? 2 : 1;
        }
    }
}

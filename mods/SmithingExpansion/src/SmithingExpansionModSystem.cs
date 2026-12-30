using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace SmithingExpansion
{
    public class SmithingExpansionModSystem : ModSystem
    {
        private const string ConfigKey = "smithingexpansion";

        private ICoreAPI api;
        private Harmony harmony;
        private SmithingConfig config;
        private FormingRecipes forming;
        private SmeltingRecipes smelting;

        /// <summary>The server's settings. A client reads them from the world config, which the server sends it.</summary>
        public SmithingConfig Config => config ??= JsonConvert.DeserializeObject<SmithingConfig>(api.World.Config.GetString(ConfigKey, "{}"), ConfigJson);

        /// <summary>Lists in the file replace the defaults; Json.NET would otherwise add to them.</summary>
        private static readonly JsonSerializerSettings ConfigJson = new JsonSerializerSettings { ObjectCreationHandling = ObjectCreationHandling.Replace };

        /// <summary>Read on first use, because a client only knows its blocks and items once the server has sent them.</summary>
        public FormingRecipes Forming => forming ??= new FormingRecipes(api, Mod.Logger);

        public SmeltingRecipes Smelting => smelting ??= new SmeltingRecipes(api, Mod.Logger);

        public static SmithingConfig ConfigFor(ICoreAPI api) => api.ModLoader.GetModSystem<SmithingExpansionModSystem>().Config;

        /// <summary>After the vanilla recipe loaders (1), whose recipes decide which items carry quality.</summary>
        public override double ExecuteOrder() => 1.1;

        public override void Start(ICoreAPI api)
        {
            this.api = api;
            api.RegisterBlockClass("SmithingExpansion.FormingMachine", typeof(BlockFormingMachine));
            api.RegisterBlockEntityClass("SmithingExpansion.FormingMachine", typeof(BlockEntityFormingMachine));
            api.RegisterBlockEntityBehaviorClass("SmithingExpansion.MPForming", typeof(BEBehaviorMPForming));
            api.RegisterBlockEntityBehaviorClass("SmithingExpansion.PoweredBellows", typeof(BEBehaviorPoweredBellows));
            api.RegisterBlockClass("SmithingExpansion.Furnace", typeof(BlockFurnace));
            api.RegisterBlockEntityClass("SmithingExpansion.Furnace", typeof(BlockEntityFurnace));
            api.RegisterItemClass("SmithingExpansion.ShatteredHead", typeof(ItemShatteredHead));
            api.RegisterCollectibleBehaviorClass("SmithingExpansion.Quality", typeof(CollectibleBehaviorSmithingQuality));

            // In single player this runs once per side in the same process, and patching twice would run everything twice.
            if (!Harmony.HasAnyPatches(Mod.Info.ModID))
            {
                harmony = new Harmony(Mod.Info.ModID);
                harmony.PatchAll(typeof(SmithingExpansionModSystem).Assembly);
            }
        }

        public override void AssetsLoaded(ICoreAPI api)
        {
            if (api is ICoreServerAPI sapi) LoadConfig(sapi);
        }

        private void LoadConfig(ICoreServerAPI sapi)
        {
            try
            {
                config = sapi.LoadModConfig<SmithingConfig>(SmithingConfig.FileName);
            }
            catch (JsonException e)
            {
                Mod.Logger.Error("Can't read ModConfig/{0}, using the defaults: {1}", SmithingConfig.FileName, e.Message);
                config = new SmithingConfig();
            }
            if (config == null)
            {
                config = new SmithingConfig();
                sapi.StoreModConfig(config, SmithingConfig.FileName);
            }
            sapi.World.Config.SetString(ConfigKey, JsonConvert.SerializeObject(config));
        }

        public override void AssetsFinalize(ICoreAPI api)
        {
            if (api is not ICoreServerAPI sapi) return;
            // Read them now, so mistakes in recipe files show up in the start-up log.
            _ = Forming;
            _ = Smelting;
            if (Config.Quality) AttachQuality(sapi);
        }

        /// <summary>
        /// Quality goes on every smithed item that is crafted into something with durability, and on those things.
        /// Worked out from the recipes, so other mods' tools are covered too. The server sends behaviors to clients.
        /// </summary>
        private void AttachQuality(ICoreServerAPI sapi)
        {
            var smithed = sapi.GetSmithingRecipes()
                .Select(r => r.Output?.ResolvedItemstack?.Collectible)
                .Where(c => c != null)
                .ToHashSet();
            var targets = new HashSet<CollectibleObject>(smithed.Where(c => c.Durability > 1));

            foreach (GridRecipe recipe in sapi.World.GridRecipes)
            {
                CollectibleObject made = recipe.Output?.ResolvedItemStack?.Collectible;
                if (made == null || made.Tool == null && made.Durability <= 1 || recipe.ResolvedIngredients == null) continue;
                foreach (var ingredient in recipe.ResolvedIngredients)
                {
                    CollectibleObject part = ingredient?.ResolvedItemStack?.Collectible;
                    if (part == null || !smithed.Contains(part) || IsStock(part)) continue;
                    targets.Add(part);
                    targets.Add(made);
                }
            }

            foreach (CollectibleObject target in targets)
            {
                var behavior = new CollectibleBehaviorSmithingQuality(target);
                behavior.OnLoaded(sapi);
                target.CollectibleBehaviors = target.CollectibleBehaviors.Append(behavior);
            }
            Mod.Logger.Notification("{0} smithed parts and tools can carry quality", targets.Count);
        }

        /// <summary>Plates, chain and the like are bulk goods. Quality on them would only split stacks.</summary>
        private static bool IsStock(CollectibleObject part)
        {
            return part.FirstCodePart() is "ingot" or "metalplate" or "rod" or "metalchain" or "metalscale" or "metallamellae" or "metalnailsandstrips";
        }

        public override void StartServerSide(ICoreServerAPI sapi)
        {
            new SmithingTestCommand(sapi, this).Register();
        }

        public override void Dispose()
        {
            harmony?.UnpatchAll(Mod.Info.ModID);
        }
    }
}

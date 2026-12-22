using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace FoodAndCooking
{
    /// <summary>One entry of a config/hangingrack/*.json file.</summary>
    public class RackFoodDef
    {
        public bool Enabled = true;
        /// <summary>"dry" or "smoke".</summary>
        public string Mode;
        /// <summary>Item code. One * is allowed; {x} in the output is replaced by what it matched.</summary>
        public string Input;
        public string Output;
        public float Hours = 48;
    }

    public class RackFood
    {
        public CollectibleObject Output;
        public float Hours;
    }

    /// <summary>
    /// What hanging racks dry and smoke, from config/hangingrack/ in every mod's domain. The Stone age mod's
    /// drying rack reads the same files. If two mods list the same food, this mod's entry wins.
    /// </summary>
    public class RackFoods
    {
        private readonly Dictionary<AssetLocation, RackFood> dry = new Dictionary<AssetLocation, RackFood>();
        private readonly Dictionary<AssetLocation, RackFood> smoke = new Dictionary<AssetLocation, RackFood>();

        public RackFoods(ICoreAPI api, ILogger logger)
        {
            var files = api.Assets.GetMany<JToken>(logger, "config/hangingrack/")
                .OrderBy(f => f.Key.Domain == "foodandcooking" ? 0 : 1).ThenBy(f => f.Key.ToString());
            foreach (var file in files)
            {
                foreach (RackFoodDef def in (file.Value as JArray ?? new JArray(file.Value)).ToObject<RackFoodDef[]>())
                {
                    if (def.Enabled && Add(api.World, def, file.Key.Domain) == 0)
                    {
                        logger.Warning("{0}: nothing to {1} for {2} -> {3}", file.Key, def.Mode, def.Input, def.Output);
                    }
                }
            }
            logger.Notification("Hanging rack: {0} foods to dry, {1} to smoke", dry.Count, smoke.Count);
        }

        private int Add(IWorldAccessor world, RackFoodDef def, string domain)
        {
            Dictionary<AssetLocation, RackFood> foods = def.Mode == "smoke" ? smoke : def.Mode == "dry" ? dry : null;
            if (foods == null) return 0;

            AssetLocation input = AssetLocation.Create(def.Input, domain);
            int matched = 0;
            foreach (CollectibleObject collectible in world.SearchItems(input).Cast<CollectibleObject>().Concat(world.SearchBlocks(input)))
            {
                string wildcard = WildcardUtil.GetWildcardValue(input, collectible.Code) ?? "";
                AssetLocation code = AssetLocation.Create(def.Output.Replace("{x}", wildcard), domain);
                CollectibleObject output = (CollectibleObject)world.GetItem(code) ?? world.GetBlock(code);
                if (output == null || output.Id == 0) continue;

                matched++;
                foods.TryAdd(collectible.Code, new RackFood { Output = output, Hours = def.Hours });
            }
            return matched;
        }

        public RackFood Dry(ItemStack stack) => Find(dry, stack);
        public RackFood Smoke(ItemStack stack) => Find(smoke, stack);
        public bool Accepts(ItemStack stack) => Dry(stack) != null || Smoke(stack) != null;

        private static RackFood Find(Dictionary<AssetLocation, RackFood> foods, ItemStack stack)
        {
            return stack?.Collectible?.Code != null && foods.TryGetValue(stack.Collectible.Code, out RackFood food) ? food : null;
        }
    }
}

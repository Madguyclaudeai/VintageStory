using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace Sawmill
{
    /// <summary>One entry of a config/sawcuts/*.json file.</summary>
    public class SawCutDef
    {
        public bool Enabled = true;
        /// <summary>Block or item code. One * is allowed; what it matches fills any {placeholder} in the output code.</summary>
        public string Input;
        public string Output;
        /// <summary>Values of the * to leave out.</summary>
        public string[] SkipVariants = System.Array.Empty<string>();
        public int Quantity = 1;
        /// <summary>Sawing time for one input at network speed 1.</summary>
        public float Seconds = 6;
    }

    public class SawCut
    {
        public ItemStack Output;
        public float Seconds;
    }

    /// <summary>
    /// Everything the sawmill can cut, read from config/sawcuts/ in every mod's domain. Other mods add
    /// cuts by shipping their own file there; the first matching entry wins. A log that no file mentions is
    /// cut the way its own hand saw recipe says, so wood from other mods works without a file.
    /// </summary>
    public class SawCuts
    {
        private static readonly Regex Placeholder = new Regex(@"\{\w+\}");

        private readonly Dictionary<AssetLocation, SawCut> byInput = new Dictionary<AssetLocation, SawCut>();

        /// <summary>Things a cut file switches off or skips. Their hand saw recipe is left alone too.</summary>
        private readonly HashSet<AssetLocation> refused = new HashSet<AssetLocation>();
        private readonly Dictionary<AssetLocation, SawCut> fromHand = new Dictionary<AssetLocation, SawCut>();
        private readonly ICoreAPI api;

        public int Count => byInput.Count;
        public IEnumerable<KeyValuePair<AssetLocation, SawCut>> All => byInput;

        public SawCuts(ICoreAPI api, ILogger logger)
        {
            this.api = api;
            foreach (var file in api.Assets.GetMany<JToken>(logger, "config/sawcuts/").OrderBy(f => f.Key.ToString()))
            {
                var defs = file.Value is JArray array ? array.ToObject<SawCutDef[]>() : new[] { file.Value.ToObject<SawCutDef>() };
                foreach (SawCutDef def in defs)
                {
                    if (!def.Enabled)
                    {
                        Refuse(api.World, AssetLocation.Create(def.Input, file.Key.Domain));
                        continue;
                    }
                    int added = Add(api.World, AssetLocation.Create(def.Input, file.Key.Domain), def, file.Key.Domain);
                    if (added == 0) logger.Warning("{0}: no usable cut for {1} -> {2}", file.Key, def.Input, def.Output);
                }
            }
            logger.Notification("{0} sawmill cuts loaded", byInput.Count);
        }

        private void Refuse(IWorldAccessor world, AssetLocation input)
        {
            foreach (Block block in world.SearchBlocks(input)) refused.Add(block.Code);
        }

        private int Add(IWorldAccessor world, AssetLocation input, SawCutDef def, string domain)
        {
            var matches = world.SearchBlocks(input).Cast<CollectibleObject>().Concat(world.SearchItems(input));
            int added = 0;
            foreach (CollectibleObject collectible in matches)
            {
                if (byInput.ContainsKey(collectible.Code)) continue;

                string wildcard = WildcardUtil.GetWildcardValue(input, collectible.Code) ?? "";
                if (def.SkipVariants.Contains(wildcard))
                {
                    refused.Add(collectible.Code);
                    continue;
                }
                var outputCode = AssetLocation.Create(Placeholder.Replace(def.Output, wildcard), domain);
                CollectibleObject output = (CollectibleObject)world.GetItem(outputCode) ?? world.GetBlock(outputCode);
                if (output == null || output.Id == 0) continue; // e.g. a wood that has logs but no planks

                byInput[collectible.Code] = new SawCut { Output = new ItemStack(output, def.Quantity), Seconds = def.Seconds };
                added++;
            }
            return added;
        }

        public SawCut Find(ItemStack stack)
        {
            if (stack?.Collectible?.Code == null) return null;
            AssetLocation code = stack.Collectible.Code;
            if (byInput.TryGetValue(code, out SawCut cut)) return cut;
            if (!HandSaw.IsLog(code) || refused.Contains(code)) return null;
            if (!fromHand.TryGetValue(code, out cut)) fromHand[code] = cut = HandSaw.CutFor(api, stack.Collectible);
            return cut;
        }
    }
}

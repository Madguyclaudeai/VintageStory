using System.Collections.Generic;
using Newtonsoft.Json;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace HarshSeasons
{
    /// <summary>What walls are worth, from config/insulation.json.</summary>
    public class Insulation
    {
        private const string File = "harshseasons:config/insulation.json";

        public class Value
        {
            [JsonProperty] public string Code;
            [JsonProperty] public float Resistance = 1;
            [JsonProperty] public float Mass = 1;
        }

        private class Table
        {
            [JsonProperty] public List<Value> Blocks = new List<Value>();
            [JsonProperty] public Dictionary<EnumBlockMaterial, Value> Materials = new Dictionary<EnumBlockMaterial, Value>();
            [JsonProperty] public Value Other = new Value();
        }

        private readonly Table table;
        private readonly Dictionary<int, Value> byBlockId = new Dictionary<int, Value>();

        public Insulation(ICoreAPI api)
        {
            table = api.Assets.TryGet(new AssetLocation(File))?.ToObject<Table>() ?? new Table();
        }

        public Value Of(Block block)
        {
            if (byBlockId.TryGetValue(block.Id, out Value value)) return value;

            foreach (Value entry in table.Blocks)
            {
                if (WildcardUtil.Match(new AssetLocation(entry.Code), block.Code)) return byBlockId[block.Id] = entry;
            }
            return byBlockId[block.Id] = table.Materials.TryGetValue(block.BlockMaterial, out value) ? value : table.Other;
        }
    }
}

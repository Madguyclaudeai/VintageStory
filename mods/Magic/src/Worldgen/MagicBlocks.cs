using System.Collections.Generic;
using System.Linq;
using Magic.Ley;
using Vintagestory.API.Common;

namespace Magic.Worldgen
{
    /// <summary>The colours magic takes on, chosen by the climate.</summary>
    public static class Palettes
    {
        public static readonly string[] Codes = { "ice", "teal", "violet", "amber", "aqua" };

        public static string For(float temperature, float rain, bool water)
        {
            if (temperature < 1) return "ice";
            if (water) return "aqua";
            if (temperature > 17 && rain < 0.35f) return "amber";
            if (temperature > 20 && rain > 0.6f) return "violet";
            return "teal";
        }
    }

    /// <summary>Every block the generator places, looked up once.</summary>
    public class MagicBlocks
    {
        public const int PlantKinds = 3;
        static readonly string[] plantCodes = { "frond", "cap", "bell" };

        /// <summary>By block id: ground that crystal may replace; soil that plants may stand on; ley crystal.</summary>
        public readonly bool[] IsNatural, IsSoil, IsCrystal;
        public readonly int Trunk;

        readonly ICoreAPI api;
        readonly int[,] crystal = new int[Aspects.Count, 2];
        readonly Block[,] cluster = new Block[Aspects.Count, 3];
        readonly Dictionary<string, Block[]> plants = new Dictionary<string, Block[]>();
        readonly Dictionary<string, int[]> leaves = new Dictionary<string, int[]>();
        readonly Dictionary<string, int> soil = new Dictionary<string, int>();
        readonly int[] hearts;
        readonly Dictionary<(string, string), int[]> grounds = new Dictionary<(string, string), int[]>();
        readonly Dictionary<(string, string), int> stones = new Dictionary<(string, string), int>();
        readonly Dictionary<string, int> fluids = new Dictionary<string, int>();

        public MagicBlocks(ICoreAPI api, NexusThemes themes, ILogger logger)
        {
            this.api = api;
            for (int a = 0; a < Aspects.Count; a++)
            {
                crystal[a, 0] = Get("magic:leycrystal-dim-" + Aspects.Codes[a], logger).Id;
                crystal[a, 1] = Get("magic:leycrystal-bright-" + Aspects.Codes[a], logger).Id;
                for (int v = 0; v < 3; v++) cluster[a, v] = Get("magic:leycluster-small" + (v + 1) + "-" + Aspects.Codes[a], logger);
            }
            foreach (var p in Palettes.Codes)
            {
                plants[p] = plantCodes.Select(k => Get("magic:glowplant-" + k + "-" + p, logger)).ToArray();
                leaves[p] = new[] { Get("magic:glowleaves-dim-" + p, logger).Id, Get("magic:glowleaves-bright-" + p, logger).Id };
                soil[p] = Get("magic:leyground-" + p, logger).Id;
            }
            Trunk = Get("magic:pearlwood", logger).Id;
            hearts = new[] { "minor", "major", "great", "overloaded" }.Select(t => Get("magic:nexusheart-" + t, logger).Id).ToArray();

            foreach (var theme in themes.All)
            {
                fluids[theme.Code] = theme.Fluid == null ? 0 : Get(theme.Fluid, logger).Id;
                foreach (var p in Palettes.Codes)
                {
                    grounds[(theme.Code, p)] = theme.Ground.Select(g => g == "@ground" ? soil[p] : Get(g, logger).Id).ToArray();
                    stones[(theme.Code, p)] = theme.Stone == "@crystal" ? 0 : Get(theme.Stone.Replace("{palette}", p), logger).Id;
                }
            }

            int count = api.World.Blocks.Count;
            IsNatural = new bool[count]; IsSoil = new bool[count]; IsCrystal = new bool[count];
            foreach (var b in api.World.Blocks)
            {
                if (b?.Code == null || b.Id == 0) continue;
                IsCrystal[b.Id] = b.Code.Domain == "magic" && b.Code.Path.StartsWith("leycrystal-");
                bool ground = b.BlockMaterial == EnumBlockMaterial.Stone || b.BlockMaterial == EnumBlockMaterial.Soil || b.BlockMaterial == EnumBlockMaterial.Gravel
                    || b.BlockMaterial == EnumBlockMaterial.Sand || b.BlockMaterial == EnumBlockMaterial.Ore || b.BlockMaterial == EnumBlockMaterial.Ice;
                IsNatural[b.Id] = ground && !IsCrystal[b.Id] && !hearts.Contains(b.Id) && b.EntityClass == null && b.SideSolid.All && b.Code.Path != "mantle";
                IsSoil[b.Id] = IsNatural[b.Id] && b.BlockMaterial == EnumBlockMaterial.Soil;
            }
        }

        Block Get(string code, ILogger logger)
        {
            var block = api.World.GetBlock(new AssetLocation(code));
            if (block != null) return block;
            logger.Error("Missing block {0}, using basalt", code);
            return api.World.GetBlock(new AssetLocation("game:rock-basalt"));
        }

        public int Crystal(int aspect, bool bright) => crystal[aspect, bright ? 1 : 0];
        public Block Cluster(int aspect, int variant) => cluster[aspect, variant];
        public Block Plant(string palette, int kind) => plants[palette][kind];
        public int Leaves(string palette, bool bright) => leaves[palette][bright ? 1 : 0];
        public int Soil(string palette) => soil[palette];
        public int Heart(NexusTier tier) => hearts[(int)tier];
        public int[] Ground(NexusTheme theme, string palette) => grounds[(theme.Code, palette)];
        /// <summary>0 when the landmark is made of crystal.</summary>
        public int Stone(NexusTheme theme, string palette) => stones.TryGetValue((theme.Code, palette), out int id) ? id : 0;
        public int Fluid(NexusTheme theme) => fluids.TryGetValue(theme.Code, out int id) ? id : 0;
    }
}

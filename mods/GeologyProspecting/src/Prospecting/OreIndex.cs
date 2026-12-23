using System;
using System.Collections.Generic;
using GeologyProspecting.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Vintagestory.ServerMods;

namespace GeologyProspecting.Prospecting
{
    /// <summary>Which blocks are ore, and what a normal amount of each ore is.</summary>
    public class OreIndex
    {
        /// <summary>Per block id: index into <see cref="Codes"/> plus 1, or 0 for no ore.</summary>
        public readonly short[] OreOf;
        /// <summary>Per block id: 0 (poor) to 3 (bountiful).</summary>
        public readonly byte[] GradeOf;
        /// <summary>The game's prospecting codes: nativecopper, gold, lapis, ...</summary>
        public readonly List<string> Codes = new List<string>();
        readonly List<double> typical = new List<double>();

        static readonly Dictionary<string, string> CodeByType = new Dictionary<string, string>
        {
            ["quartz_nativegold"] = "gold", ["quartz_nativesilver"] = "silver", ["galena_nativesilver"] = "silver",
            ["lapislazuli"] = "lapis", ["olivine_peridot"] = "peridot"
        };

        /// <summary>Prospecting code for the ore named in a block code.</summary>
        public static string CodeFor(string type) => type != null && CodeByType.TryGetValue(type, out string code) ? code : type;

        public OreIndex(ICoreServerAPI sapi)
        {
            var sizes = new Dictionary<string, double>();
            foreach (var v in sapi.ModLoader.GetModSystem<GenDeposits>()?.Deposits ?? Array.Empty<DepositVariant>())
                if (v.GeneratorInst is DiscDepositGenerator g && g.Radius != null && g.Thickness != null) sizes[v.Code] = OreSpec.BodyVolumeFor(OreSpec.AverageDisc(g, 1));

            var blocks = sapi.World.Blocks;
            OreOf = new short[blocks.Count];
            GradeOf = new byte[blocks.Count];
            foreach (var b in blocks)
            {
                if (b?.Code == null || b.Id == 0) continue;
                string code = null;
                if (b.Code.Path == "rock-halite") code = "halite";
                else if (b.BlockMaterial == EnumBlockMaterial.Ore && b.Variant.TryGetValue("type", out string type) && type != "flint") code = CodeFor(type);
                if (code == null) continue;
                int i = Codes.IndexOf(code);
                if (i < 0)
                {
                    i = Codes.Count;
                    Codes.Add(code);
                    typical.Add(sizes.TryGetValue(code, out double s) ? s : 150);
                }
                OreOf[b.Id] = (short)(i + 1);
                switch (b.Variant["grade"] ?? b.Variant["potential"])
                {
                    case "medium": GradeOf[b.Id] = 1; break;
                    case "rich": case "high": GradeOf[b.Id] = 2; break;
                    case "bountiful": GradeOf[b.Id] = 3; break;
                }
            }
        }

        /// <summary>Blocks in one ordinary deposit of this ore.</summary>
        public double TypicalDeposit(int ore) => typical[ore];
    }
}

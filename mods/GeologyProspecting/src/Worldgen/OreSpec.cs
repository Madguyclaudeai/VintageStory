using System;
using System.Collections.Generic;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.ServerMods;

namespace GeologyProspecting.Worldgen
{
    /// <summary>
    /// One of the game's deposit types that this mod places instead of the game: which blocks turn into which ore, how
    /// deep it lies and how much of it there should be all come from the game's own (or another mod's) deposit file.
    /// </summary>
    public class OreSpec
    {
        static readonly FieldInfo PlaceField = typeof(DiscDepositGenerator).GetField("placeBlockByInBlockId", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo SurfaceField = typeof(DiscDepositGenerator).GetField("surfaceBlockByInBlockId", BindingFlags.NonPublic | BindingFlags.Instance);

        public readonly DepositVariant Variant;
        public readonly OreSettings Settings;
        /// <summary>Order in the game's list; keeps two deposits with the same code apart.</summary>
        public readonly int Index;
        public string Code => Variant.Code;

        /// <summary>Ore blocks by host rock block id, poorest first.</summary>
        public readonly Dictionary<int, Block[]> Place = new Dictionary<int, Block[]>();
        public readonly Dictionary<int, Block> Surface = new Dictionary<int, Block>();
        public readonly int Grades;
        public readonly bool DepthBonus;
        public readonly float SurfaceChance, SurfaceShare;
        public readonly bool WithCallback;

        /// <summary>Middle depth: a share of the ground height above it, or a fixed height.</summary>
        public readonly bool FollowsSurface;
        readonly NatFloat yPos;

        /// <summary>Ore blocks per chunk the game would try to place where its ore map is at its highest.</summary>
        public readonly double BlocksPerChunk;
        /// <summary>Average number of blocks in one of our deposits.</summary>
        public readonly double BodyVolume;

        public readonly Child[] Children;

        public class Child
        {
            public DepositVariant Variant;
            public Dictionary<int, Block[]> Place = new Dictionary<int, Block[]>();
            public Dictionary<int, Block> Surface = new Dictionary<int, Block>();
            public NatFloat Tries, Radius;
            public int Grades;
            public float SurfaceChance;
            public float Calibration = 1f;
        }

        public OreSpec(DepositVariant variant, OreSettings settings, int index, GeologyConfig config, int mapSizeY)
        {
            Variant = variant;
            Settings = settings;
            Index = index;
            var gen = (DiscDepositGenerator)variant.GeneratorInst;
            Copy(gen, Place, Surface);
            foreach (var blocks in Place.Values) Grades = Math.Max(Grades, blocks.Length);
            DepthBonus = gen.GradeDistribution == EnumGradeDistribution.RandomPlusDepthBonus;
            SurfaceChance = gen.SurfaceBlockChance;
            SurfaceShare = gen.GenSurfaceBlockChance;
            WithCallback = variant.WithBlockCallback;

            switch (gen)
            {
                case FollowSurfaceDiscGenerator g: FollowsSurface = true; yPos = g.YPosRel; break;
                case FollowSealevelDiscGenerator g: yPos = g.YPosRel; break;   // the game has already scaled these two
                case AnywhereDiscGenerator g: yPos = g.YPosRel; break;
            }

            double disc = AverageDisc(gen, index);
            float heightScale = variant.ScaleWithWorldheight ? mapSizeY / 256f : 1;
            BlocksPerChunk = variant.TriesPerChunk * disc * heightScale;
            BodyVolume = BodyVolumeFor(disc) * config.DepositSize;

            var children = new List<Child>();
            foreach (var c in variant.ChildDeposits ?? Array.Empty<DepositVariant>())
            {
                if (!(c.GeneratorInst is ChildDepositGenerator cg)) continue;
                var child = new Child
                {
                    Variant = c, Tries = cg.RandomTries, Radius = cg.Radius, SurfaceChance = cg.SurfaceBlockChance,
                    Calibration = settings.ChildCalibration.TryGetValue(c.Code, out float cal) ? cal : 1f
                };
                Copy(cg, child.Place, child.Surface);
                foreach (var blocks in child.Place.Values) child.Grades = Math.Max(child.Grades, blocks.Length);
                children.Add(child);
            }
            Children = children.ToArray();
        }

        /// <summary>Average number of blocks in one of the game's discs, measured on its own random numbers: radius cut to whole blocks, thinner toward the edge.</summary>
        public static double AverageDisc(DiscDepositGenerator gen, int seed)
        {
            var rand = new LCGRandom(4711 + seed);
            double area = 0;
            const int samples = 4000;
            for (int i = 0; i < samples; i++)
            {
                int r = Math.Min(64, (int)gen.Radius.nextFloat(1, rand));
                float thickness = gen.Thickness.nextFloat(1, rand);
                if (r > 0) area += Math.PI * r * r * 0.9 * 0.61 * Math.Max(0, thickness);
            }
            return Math.Max(1, area / samples);
        }

        /// <summary>Fewer, larger deposits: a disc of 100 blocks becomes a body of about 550, one of 1200 about 4000.</summary>
        public static double BodyVolumeFor(double disc) => 14 * Math.Pow(disc, 0.8);

        static void Copy(DiscDepositGenerator gen, Dictionary<int, Block[]> place, Dictionary<int, Block> surface)
        {
            foreach (var kv in (Dictionary<int, ResolvedDepositBlock>)PlaceField.GetValue(gen))
                if (kv.Value.Blocks.Length > 0) place[kv.Key] = kv.Value.Blocks;
            foreach (var kv in (Dictionary<int, ResolvedDepositBlock>)SurfaceField.GetValue(gen))
                if (kv.Value.Blocks.Length > 0) surface[kv.Key] = kv.Value.Blocks[0];
        }

        /// <summary>Can this mod place the deposit? Everything that puts a real ore block into rock with one of the game's level discs.</summary>
        public static bool Handles(DepositVariant v, IDictionary<string, OreSettings> settings)
        {
            if (PlaceField == null || SurfaceField == null) return false;
            if (v.Climate != null || !(v.GeneratorInst is DiscDepositGenerator gen) || gen.PlaceBlock == null || gen.Radius == null || gen.Thickness == null) return false;
            if (!(gen is FollowSurfaceDiscGenerator || gen is FollowSealevelDiscGenerator || gen is AnywhereDiscGenerator)) return false;
            if (!gen.PlaceBlock.Code.Path.StartsWith("ore-", StringComparison.Ordinal)) return false;
            // Without an ore map only the listed ones: the rest are the small finds near the surface that start a new world.
            return v.WithOreMap || settings.ContainsKey(v.Code);
        }

        /// <summary>Middle height of a deposit, before it is stretched to the ground height.</summary>
        public double RandomY(ref Hash rand, int seaLevel)
        {
            var r = new LCGRandom(rand.Long());
            r.InitPositionSeed(rand.Int(1 << 20), rand.Int(1 << 20));
            double y = yPos.nextFloat(1, r);
            return FollowsSurface ? y * seaLevel : y;
        }
    }
}

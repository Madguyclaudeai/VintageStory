using System;
using System.Collections.Generic;
using System.Linq;
using Magic.Ley;
using Newtonsoft.Json;
using Vintagestory.API.Common;

namespace Magic.Worldgen
{
    public enum TerrainShape { Flat, Cone, Mound, Basin, Crater }
    public enum LandmarkKind { Spikes, Shards, Spire, Stones, Tree, Ring, Monolith, Floating, Geode, Overgrowth }

    /// <summary>What a collision of two aspects looks like. Loaded from config/nexusthemes.json.</summary>
    [JsonObject(MemberSerialization.OptIn)]
    public class NexusTheme
    {
        [JsonProperty] public string Code;
        [JsonProperty] public string[] Aspects;
        [JsonProperty] public TerrainShape Terrain;
        [JsonProperty] public int Height;
        [JsonProperty] public string Fluid;
        [JsonProperty] public LandmarkKind Landmark;
        [JsonProperty] public string Stone = "game:rock-basalt";
        [JsonProperty] public string[] Ground = { "@ground" };

        /// <summary>Height of the ground compared to the nexus's own level, with t from 0 in the middle to 1 at the rim.</summary>
        public double Profile(double t, double size)
        {
            double h = Height * (0.6 + 0.4 * size);
            switch (Terrain)
            {
                case TerrainShape.Cone:
                    const double rim = 0.3;
                    if (t < rim) return h - 6 * Math.Min(1, (rim - t) / 0.12);
                    return h * Math.Pow(Math.Max(0, 1 - (t - rim) / (0.95 - rim)), 1.4);
                case TerrainShape.Mound:
                    return t >= 0.95 ? 0 : h * Math.Pow(1 - t * t / 0.9025, 2);
                case TerrainShape.Basin:
                    return t >= 0.62 ? 0 : -h * (1 - Math.Pow(t / 0.62, 3)) - 1;
                case TerrainShape.Crater:
                    return t >= 0.6 ? 2.5 * Math.Max(0, 1 - Math.Abs(t - 0.68) / 0.12) : -h * (1 - Math.Pow(t / 0.6, 3));
                default:
                    return 0;
            }
        }

        /// <summary>Where a liquid's surface lies and how far it reaches.</summary>
        public bool FluidAt(double t, double size, out int level)
        {
            level = Terrain == TerrainShape.Cone ? (int)Math.Round(Height * (0.6 + 0.4 * size)) - 3 : -1;
            return Fluid != null && t < (Terrain == TerrainShape.Cone ? 0.3 : 0.62);
        }
    }

    public class NexusThemes
    {
        readonly Dictionary<int, NexusTheme> byPair = new Dictionary<int, NexusTheme>();

        /// <summary>Every aspect at once: broken crystal all over the place.</summary>
        public readonly NexusTheme Overloaded = new NexusTheme { Code = "overloaded", Terrain = TerrainShape.Crater, Height = 7, Landmark = LandmarkKind.Overgrowth, Stone = "@crystal" };
        readonly NexusTheme fallback = new NexusTheme { Code = "unnamed", Landmark = LandmarkKind.Stones };

        public IEnumerable<NexusTheme> All => byPair.Values.Append(Overloaded).Append(fallback);

        public NexusThemes(ICoreAPI api, ILogger logger)
        {
            foreach (var asset in api.Assets.GetMany<NexusTheme[]>(logger, "config/nexusthemes.json"))
                foreach (var theme in asset.Value)
                {
                    int a = theme.Aspects?.Length == 2 ? Ley.Aspects.IndexOf(theme.Aspects[0]) : -1, b = a < 0 ? -1 : Ley.Aspects.IndexOf(theme.Aspects[1]);
                    if (b < 0 || a == b) { logger.Warning("Nexus theme '{0}' in {1} needs two different known aspects, ignoring it", theme.Code, asset.Key); continue; }
                    byPair[Pair(a, b)] = theme;
                }
            for (int a = 0; a < Ley.Aspects.Count; a++)
                for (int b = a + 1; b < Ley.Aspects.Count; b++)
                    if (!byPair.ContainsKey(Pair(a, b))) logger.Warning("No nexus theme for {0} and {1}", Ley.Aspects.Codes[a], Ley.Aspects.Codes[b]);
        }

        static int Pair(int a, int b) => Math.Min(a, b) * 256 + Math.Max(a, b);

        public NexusTheme For(Nexus n)
        {
            if (n.Tier == NexusTier.Overloaded) return Overloaded;
            return byPair.TryGetValue(Pair(n.Aspects[0], n.Aspects[1]), out var theme) ? theme : fallback;
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OverhaulCore;
using OverhaulCore.Planet;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using WorldLayout.Plan;

namespace WorldLayout
{
    /// <summary>
    /// <c>/planet tour</c>: makes the land at telling places (coast, deep sea, mountains, polar coast, ice wall), compares it
    /// with the plan and draws it. The test that needs no player.
    /// </summary>
    public class PlanetTour : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        WorldLayoutSystem layout;

        public override double ExecuteOrder() => 1;
        public override bool ShouldLoad(EnumAppSide forSide) => forSide == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            layout = api.ModLoader.GetModSystem<WorldLayoutSystem>();
            if (!layout.Active) return;
            api.ChatCommands.GetOrCreate("planet")
                .BeginSubCommand("tour")
                    .WithDescription("Generate land at one place of each kind, or at a position (x -1 and a number skips that many places), compare it with the plan and draw it to PlanetMaps in the game's data folder")
                    .RequiresPrivilege(Privilege.controlserver)
                    .WithArgs(api.ChatCommands.Parsers.OptionalInt("chunks", 4), api.ChatCommands.Parsers.OptionalInt("x", -1), api.ChatCommands.Parsers.OptionalInt("z", -1))
                    .HandleWith(args =>
                    {
                        if (layout.Plan == null) return TextCommandResult.Error("The planet isn't ready yet.");
                        int half = Math.Clamp((int)args[0], 1, 12);
                        var stops = new Queue<(string, int, int)>((int)args[1] >= 0 ? new[] { ("here", (int)args[1], (int)args[2]) } : Stops().Skip(Math.Max(0, (int)args[2])));
                        Next(stops, half);
                        return TextCommandResult.Success(string.Format("Visiting {0} places; see the server log.", stops.Count + 1));
                    })
                .EndSubCommand();
        }

        /// <summary>The clearest example of each kind of place in a random sample of the planet.</summary>
        List<(string, int, int)> Stops()
        {
            var plan = layout.Plan;
            var random = new PlanRandom(plan.Seed, 900);
            var kinds = new (string name, System.Func<PlanetSpot, int, float> score)[]
            {
                ("coast", (p, z) => p.IsLand && !Polar(p) ? -Math.Abs(p.Shore - 40) - 200 * p.Mountain : -9999),
                ("deep sea", (p, z) => p.Ocean),
                ("plains", (p, z) => p.IsLand && !Polar(p) ? Math.Min(p.Shore, 3000) - 9000 * p.Mountain : -99999),
                ("mountains", (p, z) => p.IsLand && !Polar(p) ? p.Mountain : -9),
                ("rainforest", (p, z) => p.IsLand ? p.Rain * 100 + p.Temperature - 60 * p.Mountain : -999),
                ("desert", (p, z) => p.IsLand && !Polar(p) ? p.Temperature - 100 * p.Rain - 60 * p.Mountain : -999),
                ("rift", (p, z) => p.IsLand && !Polar(p) ? p.Rift : -9),
                ("polar coast", (p, z) => p.IsLand && Polar(p) ? -Math.Abs(p.Shore - 30) : -99999),
                ("polar interior", (p, z) => p.IsLand && Polar(p) ? p.Shore - 5000 * p.Mountain : -99999)
            };
            var best = new (float score, int x, int z)[kinds.Length];
            for (int i = 0; i < kinds.Length; i++) best[i].score = float.MinValue;
            for (int n = 0; n < 60000; n++)
            {
                int x = random.Int(plan.SizeX), z = random.Int(plan.SizeZ);
                var p = plan.At(x, z);
                for (int i = 0; i < kinds.Length; i++)
                {
                    float s = kinds[i].score(p, z);
                    if (s > best[i].score) best[i] = (s, x, z);
                }
            }
            var stops = kinds.Select((k, i) => (k.name, best[i].x, best[i].z)).ToList();
            stops.Add(("wall over the polar land", plan.SizeX / 2, 100));
            stops.Add(("wall in the sea", 200, 100));
            stops.Add(("pack ice", 6000, 1100));
            stops.Add(("floes", 6000, 2100));
            stops.Add(("southern wall", 200, plan.SizeZ - 100));
            return stops;
        }

        bool Polar(in PlanetSpot p) => p.Landmass > 0 && layout.Plan.Landmasses[p.Landmass - 1].Type == LandType.Polar;

        void Next(Queue<(string, int, int)> stops, int half)
        {
            if (stops.Count == 0) { Mod.Logger.Notification("Planet tour finished. Polar ice: {0}", Ice()); return; }
            var (name, x, z) = stops.Dequeue();
            var plan = layout.Plan;
            int maxX = plan.SizeX / Cs - 1, maxZ = plan.SizeZ / Cs - 1;
            int x0 = Math.Clamp(x / Cs - half, 0, maxX), z0 = Math.Clamp(z / Cs - half, 0, maxZ), x1 = Math.Clamp(x / Cs + half, 0, maxX), z1 = Math.Clamp(z / Cs + half, 0, maxZ);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            sapi.WorldManager.LoadChunkColumnPriority(x0, z0, x1, z1, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    try { Check(name, x0 * Cs, z0 * Cs, (x1 + 1) * Cs - 1, (z1 + 1) * Cs - 1, watch.ElapsedMilliseconds); }
                    catch (Exception e) { Mod.Logger.Error("Planet tour, {0}: {1}", name, e); }
                    Next(stops, half);
                }
            });
        }

        string Ice()
        {
            var ice = sapi.ModLoader.GetModSystem<Worldgen.PolarIce>();
            return string.Format("{0} chunk columns, {1:0.0} ms each, {2} errors.", ice.StatChunks, ice.StatMs / (double)Math.Max(1, ice.StatChunks), ice.StatErrors);
        }

        void Check(string name, int x0, int z0, int x1, int z1, long ms)
        {
            var plan = layout.Plan;
            var ba = sapi.World.BlockAccessor;
            int sea = sapi.World.SeaLevel, w = x1 - x0 + 1, h = z1 - z0 + 1;
            var rgb = new byte[w * h * 3];
            var pos = new BlockPos(0);
            int land = 0, landDry = 0, water = 0, waterWet = 0, salt = 0, low = 999, high = 0;
            long sum = 0;
            var tops = new Dictionary<string, int>();
            var heights = new int[w * h];
            for (int z = z0; z <= z1; z++)
                for (int x = x0; x <= x1; x++)
                {
                    pos.Set(x, 0, z);
                    int y = ba.GetTerrainMapheightAt(pos), rain = ba.GetRainMapHeightAt(pos);
                    var p = plan.At(x, z);
                    pos.Y = rain;
                    var top = ba.GetBlock(pos, BlockLayersAccess.Solid);
                    var fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                    bool wet = fluid.Id != 0 && rain > y;
                    if (p.IsLand) { land++; if (!wet) landDry++; } else { water++; if (wet) waterWet++; if (fluid.Code.Path.StartsWith("saltwater")) salt++; }
                    low = Math.Min(low, y); high = Math.Max(high, y); sum += y;
                    string code = (wet ? fluid : top).Code.Path;
                    int dash = code.IndexOf('-');
                    code = dash > 0 ? code.Substring(0, dash) : code;
                    tops[code] = tops.TryGetValue(code, out int c) ? c + 1 : 1;
                    int i = (z - z0) * w + x - x0;
                    heights[i] = wet ? rain : y;
                    int color = wet ? Shade(0x3D7FB8, 1 - Math.Min(0.75f, (rain - y) / 80f)) : (top.BlockMaterial == EnumBlockMaterial.Air ? ba.GetBlock(pos.DownCopy()) : top).BlockMaterial switch
                    {
                        EnumBlockMaterial.Ice => 0xBFE4F2, EnumBlockMaterial.Snow => 0xF6F9FC, EnumBlockMaterial.Sand => 0xE2D3A0, EnumBlockMaterial.Gravel => 0xA8A095, EnumBlockMaterial.Stone => 0x8A8078,
                        EnumBlockMaterial.Soil => 0x7DA356, EnumBlockMaterial.Plant => 0x6E9A4C, EnumBlockMaterial.Leaves => 0x3E6E34, EnumBlockMaterial.Wood => 0x6A5236, _ => 0x999999
                    };
                    float light = x > x0 && !wet ? Math.Clamp(1 + (heights[i] - heights[i - 1]) * 0.08f, 0.6f, 1.3f) : 1;
                    if (!wet) light *= 0.8f + Math.Clamp((y - sea) / 300f, 0, 0.3f);
                    color = Shade(color, light);
                    rgb[i * 3] = (byte)(color >> 16); rgb[i * 3 + 1] = (byte)(color >> 8); rgb[i * 3 + 2] = (byte)color;
                }
            string file = Path.Combine(sapi.GetOrCreateDataPath("PlanetMaps"), string.Format("tour-{0}-{1}-{2}.png", name.Replace(' ', '-'), x0, z0));
            File.WriteAllBytes(file, PngWriter.Encode(w, h, rgb));
            string Share(int part, int whole) => whole == 0 ? "none planned" : string.Format("{0:P0}", part / (double)whole);
            Mod.Logger.Notification("Planet tour, {0} ({1}, {2} to {3}, {4}; {5} ms): planned land dry {6}, planned sea wet {7} (salt {8}); ground {9} to {10}, average {11}, sea level {12}. Top: {13}",
                name, x0, z0, x1, z1, ms, Share(landDry, land), Share(waterWet, water), Share(salt, water), low, high, sum / (w * h), sea,
                string.Join(", ", tops.OrderByDescending(t => t.Value).Take(6).Select(t => string.Format("{0} {1:P0}", t.Key, t.Value / (double)(w * h)))));
        }

        static int Shade(int color, float f)
            => (int)Math.Min(255, ((color >> 16) & 255) * f) << 16 | (int)Math.Min(255, ((color >> 8) & 255) * f) << 8 | (int)Math.Min(255, (color & 255) * f);
    }
}

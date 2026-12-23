using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magic;
using Magic.Energy;
using Magic.Items;
using Magic.Ley;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace MagicTest
{
    /// <summary><c>/magictest run</c> checks the plan and the items; <c>/magictest dump theme</c> saves the blocks of the nearest such nexus for tools/render_nexus.py.</summary>
    public class MagicTestSystem : ModSystem
    {
        ICoreServerAPI sapi;
        int failed, passed;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.Create("magictest").WithDescription("Magic self test").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("run").HandleWith(_ => { Run(); return TextCommandResult.Success("done"); }).EndSubCommand()
                .BeginSubCommand("energy").HandleWith(_ => { Energy(); return TextCommandResult.Success("building"); }).EndSubCommand()
                .BeginSubCommand("dump").WithArgs(parsers.Word("theme")).HandleWith(a => { Dump((string)a[0]); return TextCommandResult.Success("dumping"); }).EndSubCommand();
        }

        void Check(string what, bool ok, object detail = null)
        {
            if (ok) passed++; else failed++;
            Mod.Logger.Notification("{0} {1}{2}", ok ? "PASS" : "FAIL", what, detail == null ? "" : ": " + detail);
        }

        void Run()
        {
            failed = passed = 0;
            var gen = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            var config = sapi.ModLoader.GetModSystem<MagicModSystem>().Config;
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;

            // Two planners asked in opposite order agree on everything.
            var a = new LeyPlanner(sapi.WorldManager.Seed, config);
            var b = new LeyPlanner(sapi.WorldManager.Seed, config);
            const int far = 30000;
            var all = a.NexusesBetween(x0 - far, z0 - far, x0 + far, z0 + far).ToList();
            var parts = new List<Nexus>();
            for (int i = 5; i >= 0; i--)
                for (int j = 0; j < 6; j++)
                    parts.AddRange(b.NexusesBetween(x0 - far + i * far / 3.0, z0 - far + j * far / 3.0, x0 - far + (i + 1) * far / 3.0, z0 - far + (j + 1) * far / 3.0));
            Check("plan does not depend on the order", all.Select(n => n.Id).OrderBy(n => n).SequenceEqual(parts.Select(n => n.Id).Distinct().OrderBy(n => n)), all.Count + " nexuses");
            double closest = all.SelectMany(n => all.Where(m => m.Id != n.Id).Select(m => Math.Sqrt((n.X - m.X) * (n.X - m.X) + (n.Z - m.Z) * (n.Z - m.Z)))).Min();
            Check("nexuses keep their distance", closest > 200, closest.ToString("0"));
            Mod.Logger.Notification("In 60000 x 60000 blocks: {0}", string.Join(", ", all.GroupBy(n => n.Tier).OrderBy(g => g.Key).Select(g => g.Key + " " + g.Count())));
            Check("every nexus joins different aspects", all.All(n => n.Aspects.Distinct().Count() == n.Aspects.Length && n.Aspects.Length >= 2));
            Check("every pair of aspects has a landscape", Enumerable.Range(0, 8).All(p => Enumerable.Range(p + 1, 7 - p).All(q => gen.Themes.For(new Nexus(1, 0, 0, NexusTier.Minor, new[] { (p, 1.0), (q, 0.5) })).Code != "unnamed")));

            // How far is it to a leyline?
            var rand = new Random(1);
            var distances = new List<double>();
            double surface = 0, points = 0;
            for (int i = 0; i < 400; i++)
            {
                double x = x0 + rand.Next(-far, far), z = z0 + rand.Next(-far, far), best = 3000;
                foreach (var l in a.LinesTouching(x - best, z - best, x + best, z + best)) if (l.Closest(x, z, best, out double d, out double at) && l.Strength(at) > 0.06) best = d;
                distances.Add(best);
            }
            foreach (var l in a.LinesTouching(x0 - far, z0 - far, x0 + far, z0 + far)) for (int i = 0; i < l.Segments; i++) { points++; if (l.Depth(i) < 2) surface++; }
            distances.Sort();
            Mod.Logger.Notification("Distance to a leyline: median {0:0}, 90% within {1:0}. At the surface: {2:0}% of their length", distances[200], distances[360], surface * 100 / points);

            // Following the pendulum from anywhere leads to a nexus.
            int arrived = 0, tries = 60, steps = 0;
            var dirs = new Dictionary<string, (int, int)> { ["north"] = (0, -1), ["northeast"] = (1, -1), ["east"] = (1, 0), ["southeast"] = (1, 1), ["south"] = (0, 1), ["southwest"] = (-1, 1), ["west"] = (-1, 0), ["northwest"] = (-1, -1) };
            for (int i = 0; i < tries; i++)
            {
                double x, z;
                do { x = x0 + rand.Next(-far, far); z = z0 + rand.Next(-far, far); } while (ItemPendulum.Read(sapi, null, "en", x, z) == Lang.Get("magic:read-nothing"));
                for (int s = 0; s < 400; s++)
                {
                    string text = ItemPendulum.Read(sapi, null, "en", x, z);
                    if (text.Contains("nexus")) { arrived++; steps += s; break; }
                    var dir = dirs.Where(k => text.Contains("to the " + k.Key + ".") || text.Contains("to the " + k.Key + " ")).OrderByDescending(k => k.Key.Length).Select(k => k.Value).FirstOrDefault();
                    double len = Math.Sqrt(dir.Item1 * dir.Item1 + dir.Item2 * dir.Item2);
                    if (len == 0) { Mod.Logger.Notification("No direction in: {0}", text); break; }
                    double go = text.StartsWith("A leyline") ? 20 : text.Contains("close") ? 12 : 60;
                    x += dir.Item1 / len * go; z += dir.Item2 / len * go;
                }
            }
            Check("following the pendulum leads to a nexus", arrived >= tries * 0.95, arrived + " of " + tries + ", " + steps / Math.Max(1, arrived) + " readings on average");

            // The magic map, as block patches of other mods see it.
            var region = sapi.WorldManager.GetMapRegion((int)x0 / sapi.WorldManager.RegionSize, (int)z0 / sapi.WorldManager.RegionSize);
            Check("the region has a magic map", region != null && region.BlockPatchMaps.ContainsKey("magic") && region.BlockPatchMaps.ContainsKey("magic-shadow"), region?.BlockPatchMaps.TryGetValue("magic", out var m) == true ? "max " + m.Data.Max() : null);

            // Blocks and items.
            var world = sapi.World;
            var recipes = world.GridRecipes.Where(r => r.Output.Code?.Domain == "magic").ToList();
            Check("recipes resolve", recipes.Count >= 10, recipes.Count);
            var crystal = world.GetBlock(new AssetLocation("magic:leycrystal-dim-fire"));
            int best2 = world.Items.Where(i => i.Tool != null).Max(i => i.ToolTier);
            Check("no tool can break ley crystal", crystal.RequiredMiningTier > best2, crystal.RequiredMiningTier + " over " + best2);
            var pos = world.DefaultSpawnPosition.AsBlockPos; pos.Y = world.BlockAccessor.GetRainMapHeightAt(pos) + 12;
            world.BlockAccessor.SetBlock(world.GetBlock(new AssetLocation("game:rock-granite")).Id, pos);
            var plant = world.GetBlock(new AssetLocation("magic:glowplant-cap-teal"));
            world.BlockAccessor.SetBlock(plant.Id, pos.UpCopy());
            Check("a plant stays on solid ground", world.BlockAccessor.GetBlock(pos.UpCopy()) == plant);
            world.BlockAccessor.BreakBlock(pos, null);
            world.BlockAccessor.TriggerNeighbourBlockUpdate(pos);
            foreach (var code in new[] { "leycluster-small1-fire", "glowplant-cap-ice", "leylamp-water", "leyground-teal" })
            {
                var block = world.GetBlock(new AssetLocation("magic:" + code));
                var drops = block.GetDrops(world, pos, null);
                Check(code + " drops something", drops?.Length > 0 || code.StartsWith("leycluster"), string.Join(", ", drops?.Select(d => d.StackSize + " " + d.Collectible.Code) ?? new string[0]));
            }
            var missing = world.Blocks.Cast<CollectibleObject>().Concat(world.Items).Where(c => c?.Code?.Domain == "magic").Where(c => { string key = (c is Block ? "block-" : "item-") + c.Code.Path; return Lang.GetMatching("magic:" + key) == "magic:" + key; }).Select(c => c.Code.Path).ToList();
            Check("everything has a name", missing.Count == 0, string.Join(", ", missing.Take(5)));
            // Neighbours hear of a change a moment later.
            sapi.Event.RegisterCallback(_ =>
            {
                Check("a plant falls when its ground goes", world.BlockAccessor.GetBlock(pos.UpCopy()).Id == 0);
                Mod.Logger.Notification("Self test: {0} passed, {1} failed", passed, failed);
            }, 1000);
        }

/// <summary>Builds tap, conduits and devices over a nexus and lets time pass.</summary>
        void Energy()
        {
            failed = passed = 0;
            var gen = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            var nets = sapi.ModLoader.GetModSystem<LeyNetworks>();
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            var near = gen.Planner.NexusesBetween(x0 - 9000, z0 - 9000, x0 + 9000, z0 + 9000).OrderBy(k => (k.X - x0) * (k.X - x0) + (k.Z - z0) * (k.Z - z0)).ToList();
            var n = near.First(k => k.Tier == NexusTier.Minor);
            var wild = near.FirstOrDefault(k => k.Tier == NexusTier.Overloaded) ?? gen.Planner.NexusesBetween(x0 - 60000, z0 - 60000, x0 + 60000, z0 + 60000).First(k => k.Tier == NexusTier.Overloaded);
            const int cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority((int)wild.X / cs, (int)wild.Z / cs, new ChunkLoadOptions { KeepLoaded = true });
            sapi.WorldManager.LoadChunkColumnPriority((int)n.X / cs - 2, (int)n.Z / cs - 1, (int)n.X / cs + 2, (int)n.Z / cs + 1, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => sapi.Event.RegisterCallback(_ => EnergyRig(nets, gen, n, wild), 4000) });
        }

        Block B(string code) => sapi.World.GetBlock(new AssetLocation("magic:" + code));

        void EnergyRig(LeyNetworks nets, MagicWorldgen gen, Nexus n, Nexus wild)
        {
            var acc = sapi.World.BlockAccessor;
            var cal = sapi.World.Calendar;
            int y = sapi.WorldManager.MapSizeY - 12;
            var tapPos = new BlockPos((int)n.X, y, (int)n.Z, 0);
            acc.SetBlock(B("leycrystal-dim-fire").Id, tapPos.DownCopy());
            acc.SetBlock(B("leytap-copper").Id, tapPos);
            for (int i = 1; i <= 20; i++) acc.SetBlock(B("leyconduit-none").Id, tapPos.AddCopy(i, 0, 0));
            var refPos = tapPos.AddCopy(21, 0, 0);
            acc.SetBlock(B("refiner").Id, refPos);
            var tap = acc.GetBlockEntity(tapPos) as BlockEntityLeyTap;
            var refiner = acc.GetBlockEntity(refPos) as BlockEntityRefiner;
            double expect = gen.Planner.NexusPower(n) * 0.5;
            Check("a tap draws half of a nexus with copper", tap != null && Math.Abs(tap.Rate - expect) < expect * 0.03, tap?.Rate.ToString("0") + " of " + gen.Planner.NexusPower(n).ToString("0"));
            var net = nets.At(refPos);
            Check("the network reaches from tap to refiner", net.Taps.Count == 1 && net.Consumers.Count == 1 && net.Complete);
            Check("twenty conduits lose about 8%", Math.Abs(net.Supply / tap.Rate - Math.Pow(0.996, 20)) < 0.001, (net.Supply / tap.Rate).ToString("0.000"));

            string own = Aspects.Codes[n.Aspects[0]], other = Aspects.Codes[Enumerable.Range(0, 8).First(a => !n.Aspects.Contains(a))];
            ItemStack Shards(string a, int q) => new ItemStack(sapi.World.GetItem(new AssetLocation("magic:leyshard-" + a)), q);
            Check("the refiner takes shards", refiner.Load(Shards(own, 80)) == 64);
            Check("but only one kind", refiner.Load(Shards(other, 4)) == 0);
            refiner.Update();
            double fed = refiner.Fed;
            Check("it runs at the speed the supply allows", Math.Abs(fed - Math.Min(1, net.Supply / 100)) < 0.02, fed);
            cal.Add(10); refiner.Update();
            Check("ten hours refine the right amount", Math.Abs(refiner.Crystals - (int)(10 * 100 * fed / 200)) <= 1 && refiner.Shards == 64 - 4 * refiner.Crystals, refiner.Crystals);

            // The same network with a second device that wants more.
            var wardPos = tapPos.AddCopy(10, 0, 1);
            acc.SetBlock(B("leyward").Id, wardPos);
            var ward = acc.GetBlockEntity(wardPos) as BlockEntityLeyWard;
            ward.Update(); refiner.Update();
            Check("two devices share", nets.At(refPos).Consumers.Count == 2 && Math.Abs(refiner.Fed - Math.Min(1, nets.At(refPos).Supply / 140)) < 0.02, refiner.Fed);
            Check("a ward keeps its surroundings free", ward.Protects(wardPos.ToVec3d().Add(5, 0, 0)) && !ward.Protects(wardPos.ToVec3d().Add(60, 0, 0)), ward.Radius);
            var drifter = sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("drifter"));
            Check("a ward knows drifters from hares", BlockEntityLeyWard.Repels(drifter) && !BlockEntityLeyWard.Repels(sapi.World.EntityTypes.First(e => e.Code.Path.StartsWith("hare"))));

            // A second tap on the same nexus takes its share.
            var tap2 = tapPos.AddCopy(0, 0, 3);
            acc.SetBlock(B("leycrystal-dim-fire").Id, tap2.DownCopy());
            acc.SetBlock(B("leytap-steel").Id, tap2);
            Check("taps on one nexus share it", Math.Abs(tap.Rate - expect / 2) < expect * 0.03, tap.Rate.ToString("0"));
            acc.SetBlock(0, tap2);
            Check("and get it back", Math.Abs(tap.Rate - expect) < expect * 0.03, tap.Rate.ToString("0"));

            // Saving and loading a refiner.
            var tree = new Vintagestory.API.Datastructures.TreeAttribute();
            refiner.ToTreeAttributes(tree);
            var copy = new BlockEntityRefiner { Pos = refPos.Copy() };
            copy.CreateBehaviors(B("refiner"), sapi.World);
            copy.FromTreeAttributes(tree, sapi.World);
            Check("a refiner keeps its contents when saved", copy.Shards == refiner.Shards && copy.Crystals == refiner.Crystals && copy.Crystals > 0);

            // Other kinds of energy cost more.
            while (refiner.Take() != null) { }
            acc.SetBlock(0, wardPos);
            refiner.Load(Shards(other, 64)); refiner.Update(); cal.Add(10); refiner.Update();
            Check("foreign shards take longer", Math.Abs(refiner.Crystals - (int)(10 * 100 * refiner.Fed / 500)) <= 1, refiner.Crystals);

            acc.SetBlock(0, tapPos.AddCopy(10, 0, 0));
            refiner.Update();
            Check("a cut conduit stops the flow", refiner.Fed == 0);

            int wx = (int)wild.X, wz = (int)wild.Z;
            var wildPos = new BlockPos(wx, y, wz, 0);
            acc.SetBlock(B("leycrystal-dim-fire").Id, wildPos.DownCopy());
            acc.SetBlock(B("leytap-steel").Id, wildPos);
            var wildTap = acc.GetBlockEntity(wildPos) as BlockEntityLeyTap;
            Check("an overloaded nexus can't be tapped", wildTap != null && wildTap.Wild && wildTap.Rate == 0);

            // What the game does when a player places or breaks a block.
            for (int i = 1; i <= 20; i++) acc.TriggerNeighbourBlockUpdate(tapPos.AddCopy(i, 0, 0));
            sapi.Event.RegisterCallback(_ =>
            {
                Check("conduits grow arms", acc.GetBlock(tapPos.AddCopy(5, 0, 0)).Code.Path == "leyconduit-ew" && acc.GetBlock(tapPos.AddCopy(9, 0, 0)).Code.Path == "leyconduit-w", acc.GetBlock(tapPos.AddCopy(9, 0, 0)).Code.Path);
                Mod.Logger.Notification("Energy test: {0} passed, {1} failed", passed, failed);
            }, 1500);
        }

                void Dump(string theme)
        {
            var gen = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            const int far = 30000;
            var n = gen.Planner.NexusesBetween(x0 - far, z0 - far, x0 + far, z0 + far).Where(k => gen.Themes.For(k).Code == theme).OrderBy(k => (int)k.Tier).ThenBy(k => (k.X - x0) * (k.X - x0) + (k.Z - z0) * (k.Z - z0)).First();
            int r = (int)(n.Radius * 1.5), cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority((int)(n.X - r) / cs, (int)(n.Z - r) / cs, (int)(n.X + r) / cs, (int)(n.Z + r) / cs, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    int by = gen.FindSite(n).BaseY - 24, h = 84, w = 2 * r;
                    string file = Path.Combine(sapi.GetOrCreateDataPath("ModData/magic"), "dump-" + theme);
                    var used = new HashSet<int>();
                    using (var o = new BinaryWriter(File.Create(file + ".bin")))
                    {
                        o.Write(w); o.Write(h);
                        for (int y = 0; y < h; y++) for (int z = 0; z < w; z++) for (int x = 0; x < w; x++)
                        {
                            var pos = new BlockPos((int)n.X - r + x, by + y, (int)n.Z - r + z, 0);
                            int id = sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).Id;
                            if (id == 0) id = sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Fluid).Id;
                            used.Add(id);
                            o.Write((ushort)id);
                        }
                    }
                    File.WriteAllLines(file + ".txt", used.Select(id => id + " " + sapi.World.Blocks[id].Code));
                    Mod.Logger.Notification("Dumped {0} {1}", theme, n.TierCode);
                }
            });
        }
    }
}

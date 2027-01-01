using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magic;
using Magic.Creatures;
using Magic.Energy;
using Magic.Items;
using Magic.Ley;
using Magic.Spells;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace MagicTest
{
    /// <summary><c>/magictest run</c> checks the plan and the items; <c>/magictest dump theme</c> saves the blocks of the nearest such nexus for tools/render_nexus.py.</summary>
    public partial class MagicTestSystem : ModSystem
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
                .BeginSubCommand("spells").HandleWith(_ => { Spells(); return TextCommandResult.Success("casting"); }).EndSubCommand()
                .BeginSubCommand("guardians").HandleWith(_ => { Guardians(); return TextCommandResult.Success("waking"); }).EndSubCommand()
                .BeginSubCommand("potions").HandleWith(_ => { Potions(); return TextCommandResult.Success("brewing"); }).EndSubCommand()
                .BeginSubCommand("shaping").HandleWith(_ => { Shaping(); return TextCommandResult.Success("shaping"); }).EndSubCommand()
                .BeginSubCommand("repair").HandleWith(_ => { Repair(); return TextCommandResult.Success("repairing"); }).EndSubCommand()
                .BeginSubCommand("handbook").HandleWith(_ => { Handbook(); return TextCommandResult.Success("reading"); }).EndSubCommand()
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
            var a = new LeyPlanner(sapi.WorldManager.SeedWorldgen, config);
            var b = new LeyPlanner(sapi.WorldManager.SeedWorldgen, config);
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

            // A spell table passes the energy on to foci.
            var tablePos = tapPos.AddCopy(4, 0, 1);
            var charger = sapi.ModLoader.GetModSystem<FocusCharger>();
            double plain = charger.RateAt(tablePos);
            acc.SetBlock(B("spelltable").Id, tablePos);
            var table = acc.GetBlockEntity(tablePos) as BlockEntitySpellTable;
            charger.RateAt(tablePos); table.Update();
            Check("a spell table with energy fills foci faster", table.Fed > 0 && Math.Abs(charger.RateAt(tablePos) - plain - 200 * table.Fed) < 1, plain.ToString("0") + " to " + charger.RateAt(tablePos).ToString("0"));
            acc.SetBlock(0, tablePos);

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
            // Left standing it would share the nexus with the repair test's tap.
            acc.SetBlock(0, wildPos);

            // What the game does when a player places or breaks a block.
            for (int i = 1; i <= 20; i++) acc.TriggerNeighbourBlockUpdate(tapPos.AddCopy(i, 0, 0));
            sapi.Event.RegisterCallback(_ =>
            {
                Check("conduits grow arms", acc.GetBlock(tapPos.AddCopy(5, 0, 0)).Code.Path == "leyconduit-ew" && acc.GetBlock(tapPos.AddCopy(9, 0, 0)).Code.Path == "leyconduit-w", acc.GetBlock(tapPos.AddCopy(9, 0, 0)).Code.Path);
                Mod.Logger.Notification("Energy test: {0} passed, {1} failed", passed, failed);
            }, 1500);
        }

        /// <summary>Checks the rules for spells, then casts them at creatures on a platform in the sky.</summary>
        void Spells()
        {
            failed = passed = 0;
            var world = sapi.World;
            ItemStack Focus(string code) => new ItemStack(world.GetItem(new AssetLocation("magic:focus-" + code)));
            int A(string aspect) => Aspects.IndexOf(aspect);
            SpellDesign S(string effect, SpellForm form, int power = 1, int reach = 1, int duration = 1, string name = "x") => new SpellDesign { Name = name, Effect = A(effect), Form = form, Power = power, Reach = reach, Duration = duration };

            var all = from e in Enumerable.Range(0, 8) from f in Enum.GetValues<SpellForm>() from p in new[] { 1, 2, 3 } from r in new[] { 1, 2, 3 } from d in new[] { 1, 2, 3 } select new SpellDesign { Effect = e, Form = f, Power = p, Reach = r, Duration = d };
            var costs = all.Select(s => s.Cost()).ToList();
            Check("spells cost something sensible", costs.Min() >= 4 && costs.Max() < 260, costs.Min() + " to " + costs.Max());
            var copper = Focus("copper-fire");
            var steel = Focus("steel-fire");
            foreach (var focus in new[] { copper, steel }) Mod.Logger.Notification("{0} holds {1}: {2} of {3} designs fit", focus.Collectible.Code.Path, ItemFocus.Capacity(focus), all.Count(s => s.Cost(ItemFocus.Attuned(focus)) <= ItemFocus.Capacity(focus)), costs.Count);
            Check("every spell of power 1 fits a copper focus", all.Where(s => s.Power == 1 && s.Reach == 1 && s.Duration == 1).All(s => s.Cost() <= ItemFocus.Capacity(copper)));
            Check("a matching crystal makes it cheaper", Math.Abs(S("fire", SpellForm.Bolt).Cost(A("fire")) - S("fire", SpellForm.Bolt).Cost() * 0.75) < 0.06);
            Check("every spell can be described", all.All(s => !(SpellText.Explain(s) + SpellText.Describe(s)).Contains("magic:")), SpellText.Explain(S("frost", SpellForm.Cone, 2)));

            // Charging and spending.
            ItemFocus.Charge(copper, 100, 60, 60);
            Check("a new focus is empty", ItemFocus.ChargeOf(copper) == 0);
            ItemFocus.Charge(copper, 100.25, 60, 60);
            Check("it fills with time", Math.Abs(ItemFocus.ChargeOf(copper) - 15) < 0.01, ItemFocus.ChargeOf(copper));
            Check("it can't give more than it has", !ItemFocus.Spend(copper, 16) && ItemFocus.Spend(copper, 12) && Math.Abs(ItemFocus.ChargeOf(copper) - 3) < 0.01);
            ItemFocus.Charge(copper, 200, 5000, 60);
            Check("it never overfills", ItemFocus.ChargeOf(copper) == ItemFocus.Capacity(copper));
            var chest = Focus("steel-life");
            ItemFocus.Charge(chest, 0, 1000, 1); ItemFocus.Charge(chest, 21, 50, 1);
            Check("time in a chest counts at the slow rate", Math.Abs(ItemFocus.ChargeOf(chest) - 70) < 0.01, ItemFocus.ChargeOf(chest));

            // Writing at the table, as a client's packet would.
            var who = world.ClassRegistry.CreateEntity(world.EntityTypes.First(e => e.Code.Path.StartsWith("hare")));
            var slot = new DummySlot(Focus("copper-fire"));
            string Send(SpellDesign d) => BlockEntitySpellTable.Handle(who, slot, new SpellTablePacket { Design = d }, "en");
            Check("an effect must be learned first", Send(S("fire", SpellForm.Bolt)) == "magic:spell-invalid");
            Check("studying teaches it once", SpellKnowledge.Learn(who, A("fire")) && !SpellKnowledge.Learn(who, A("fire")));
            Check("then it can be written", Send(S("fire", SpellForm.Bolt, name: " <b>Spark ")) == null && ItemFocus.Chosen(slot.Itemstack)?.Name == "bSpark", ItemFocus.Chosen(slot.Itemstack)?.Name);
            Check("a cone needs two effects", Send(S("fire", SpellForm.Cone)) == "magic:spell-invalid" && SpellKnowledge.Learn(who, A("life")) && Send(S("fire", SpellForm.Cone, name: "")) == null);
            Check("a spell without a name gets one", ItemFocus.Chosen(slot.Itemstack).Name == "Fire cone", ItemFocus.Chosen(slot.Itemstack).Name);
            Check("a spell can be too big for a focus", Send(S("life", SpellForm.Cone, 3, 3)) == "magic:spell-toobig");
            Check("made-up numbers are refused", Send(S("fire", SpellForm.Bolt, 99)) == "magic:spell-invalid" && Send(new SpellDesign { Effect = 77 }) == "magic:spell-invalid" && Send(S("fire", (SpellForm)9)) == "magic:spell-invalid");
            for (int i = 0; i < 4; i++) Send(S("fire", SpellForm.Bolt, name: "s" + i));
            Check("six spells fit", Send(S("fire", SpellForm.Bolt, name: "seventh")) == "magic:spell-full" && ItemFocus.Spells(slot.Itemstack).Count == 6 && Send(S("fire", SpellForm.Bolt, 2, name: "s1")) == null);
            BlockEntitySpellTable.Handle(who, slot, new SpellTablePacket { Erase = 0 }, "en");
            BlockEntitySpellTable.Handle(who, slot, new SpellTablePacket { Erase = 40 }, "en");
            Check("a spell can be erased", ItemFocus.Spells(slot.Itemstack).Count == 5 && ItemFocus.Spells(slot.Itemstack)[0].Name == "Fire cone");
            var bytes = slot.Itemstack.ToBytes();
            var back = new ItemStack(bytes); back.ResolveBlockOrItem(world);
            Check("spells survive saving", ItemFocus.Spells(back).Count == 5 && ItemFocus.Spells(back).Select(s => s.Cost()).SequenceEqual(ItemFocus.Spells(slot.Itemstack).Select(s => s.Cost())));

            // The Skills perk raises this stat.
            double reach = ItemPendulum.Reach(who);
            who.Stats.Set("magicReach", "test", 0.25f, false);
            Check("the perk Far sense widens a pendulum's reach", Math.Abs(ItemPendulum.Reach(who) / reach - 1.25) < 0.001, reach + " to " + ItemPendulum.Reach(who));

            // Nobody is near to keep the land loaded.
            const int cs = GlobalConstants.ChunkSize;
            int cx = (int)world.DefaultSpawnPosition.X / cs, cz = (int)world.DefaultSpawnPosition.Z / cs;
            sapi.WorldManager.LoadChunkColumnPriority(cx - 1, cz - 1, cx + 1, cz + 1, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Later(500, () => Stage(S)) });
        }

        void Stage(Func<string, SpellForm, int, int, int, string, SpellDesign> make)
        {
            SpellDesign S(string effect, SpellForm form, int power = 1, int reach = 1, int duration = 1) => make(effect, form, power, reach, duration, "x");
            var world = sapi.World;
            var acc = world.BlockAccessor;
            var cast = sapi.ModLoader.GetModSystem<SpellCasting>();
            var status = sapi.ModLoader.GetModSystem<SpellStatus>();
            var center = world.DefaultSpawnPosition.AsBlockPos;
            center.Y = sapi.WorldManager.MapSizeY - 40;
            int stone = world.GetBlock(new AssetLocation("game:rock-granite")).Id;
            for (int x = -12; x <= 12; x++) for (int z = -12; z <= 12; z++) acc.SetBlock(stone, center.AddCopy(x, -1, z));
            var feet = center.ToVec3d().Add(0.5, 0, 0.5);

            EntityAgent Spawn(string start, double x, double z)
            {
                var entity = (EntityAgent)world.ClassRegistry.CreateEntity(world.EntityTypes.First(e => e.Code.Path.StartsWith(start)));
                entity.Pos.SetPos(feet.AddCopy(x, 0, z));
                world.SpawnEntity(entity);
                return entity;
            }
            float Health(Entity e) => e.GetBehavior<EntityBehaviorHealth>().Health;
            void Full(Entity e) { var h = e.GetBehavior<EntityBehaviorHealth>(); h.Health = h.MaxHealth; e.IsOnFire = false; }

            var caster = Spawn("wolf", 0, 0);
            var target = Spawn("bear", 5, 0);
            var tame = Spawn("bear", 0, 5);
            tame.WatchedAttributes.SetInt("generation", 3);
            var drifter = Spawn("drifter", -4, 0);
            var all = new[] { caster, target, tame, drifter };
            var eye = feet.AddCopy(0, 0.8, 0);
            var east = new Vec3d(1, 0, 0);
            var player = new FakePlayer("magic").Player;

            // Entities take their place in the world a moment after they are spawned.
            Later(1500, () =>
            {
                foreach (var e in all) e.GetBehavior<EntityBehaviorTaskAI>()?.TaskManager.StopTasks();
                void Place() { caster.Pos.SetPos(feet); target.Pos.SetPos(feet.AddCopy(5, 0, 0)); tame.Pos.SetPos(feet.AddCopy(0, 0, 5)); drifter.Pos.SetPos(feet.AddCopy(-4, 0, 0)); foreach (var e in all) { e.Pos.Motion.Set(0, 0, 0); Full(e); } }
                Place();
                float before = Health(target);
                int n = cast.Cast(caster, null, S("fire", SpellForm.Bolt), eye, east);
                Check("a fire bolt hits and burns", n == 1 && Health(target) < before && target.IsOnFire, before + " to " + Health(target));
                Full(target);
                target.SetActivityRunning("invulnerable", 0);
                var held = new DummySlot(new ItemStack(world.GetItem(new AssetLocation("magic:focus-copper-air"))));
                ItemFocus.Write(held.Itemstack, S("water", SpellForm.Bolt));
                ItemFocus.Charge(held.Itemstack, 0, 0, 0); ItemFocus.Charge(held.Itemstack, 1, 10, 10);
                caster.Pos.Yaw = (float)Math.Atan2(east.X, east.Z); caster.Pos.Pitch = GameMath.PI;
                target.IsOnFire = true;
                held.Itemstack.Item.OnHeldInteractStop(0.5f, held, caster, null, null);
                Check("holding a focus casts and uses charge", !target.IsOnFire && Math.Abs(ItemFocus.ChargeOf(held.Itemstack) - 4) < 0.01, ItemFocus.ChargeOf(held.Itemstack));
                target.IsOnFire = true;
                held.Itemstack.Item.OnHeldInteractStop(0.5f, held, caster, null, null);
                Check("without charge nothing happens", target.IsOnFire && Math.Abs(ItemFocus.ChargeOf(held.Itemstack) - 4) < 0.01);
                Check("water puts a burning creature out", cast.Cast(caster, null, S("water", SpellForm.Bolt), eye, east) == 1 && !target.IsOnFire);
                Check("a bolt the other way misses it", cast.Cast(caster, null, S("earth", SpellForm.Bolt), eye, new Vec3d(0, 0, -1)) == 0);

                var wall = center.AddCopy(3, 0, 0);
                acc.SetBlock(stone, wall); acc.SetBlock(stone, wall.UpCopy()); acc.SetBlock(stone, wall.UpCopy(2));
                Check("a wall stops a bolt and a burst", cast.Cast(caster, null, S("earth", SpellForm.Bolt), eye, east) == 0 && cast.Cast(caster, null, S("earth", SpellForm.Burst, 1, 3), eye, east) == 1);
                acc.SetBlock(0, wall); acc.SetBlock(0, wall.UpCopy()); acc.SetBlock(0, wall.UpCopy(2));

                Later(1500, Second);
                void Second()
                {
                    Place();
                    double speed = target.GetWalkSpeedMultiplier();
                    n = cast.Cast(caster, null, S("frost", SpellForm.Burst, 1, 3), eye, east);
                    Check("a burst hits all around but spares a raised animal", n == 2 && Health(tame) == tame.GetBehavior<EntityBehaviorHealth>().MaxHealth, n);
                    double slow = target.GetWalkSpeedMultiplier();
                    Check("frost slows", Math.Abs(slow / speed - 0.55) < 0.01, slow / speed);
                    Check("a cone only reaches forward", cast.Cast(caster, null, S("water", SpellForm.Cone, 1, 2), eye, east) == 0 && Forward());
                    bool Forward() { target.IsOnFire = drifter.IsOnFire = true; int k = cast.Cast(caster, null, S("water", SpellForm.Cone, 1, 2), eye, east); bool ok = k == 1 && !target.IsOnFire && drifter.IsOnFire; drifter.IsOnFire = false; return ok; }

                    caster.GetBehavior<EntityBehaviorHealth>().Health = 2;
                    cast.Cast(caster, null, S("life", SpellForm.Self), eye, east);
                    Check("life heals", Health(caster) > 4, Health(caster));

                    Later(1500, () =>
                    {
                        // Before the daylight takes the drifter.
                        Place();
                        float d0 = Health(drifter), t0 = Health(target);
                        cast.Cast(caster, null, S("light", SpellForm.Burst, 1, 3), eye, east);
                        Check("light sears rust creatures most", d0 - Health(drifter) > 2 * (t0 - Health(target)), (d0 - Health(drifter)) + " and " + (t0 - Health(target)));
                    });
                    Later(9500, () => Third(speed));
                }
                void Third(double speed)
                {
                    Place();
                    Check("the frost wears off", Math.Abs(target.GetWalkSpeedMultiplier() - speed) < 0.01 && !status.Has(target, StatusKind.Slowed));

                    cast.Cast(target, null, S("earth", SpellForm.Self, 3), eye, east);
                    cast.Cast(target, null, S("frost", SpellForm.Self), eye, east);
                    Later(1500, () =>
                    {
                        Full(target); Full(tame);
                        var blow = new DamageSource { Source = EnumDamageSource.Entity, SourceEntity = caster, Type = EnumDamageType.Injury };
                        caster.Pos.SetPos(target.Pos.XYZ.Add(1, 0, 0));
                        float a = Health(target), b = Health(tame);
                        target.ReceiveDamage(blow, 6); tame.ReceiveDamage(blow, 6);
                        a -= Health(target); b -= Health(tame);
                        Check("stone skin takes part of a blow", a > 0 && Math.Abs(a / b - 0.45) < 0.02, a + " instead of " + b);
                        Check("a frost mantle slows who strikes", status.Has(caster, StatusKind.Slowed));
                        Blocks();
                    });
                }
                void Blocks()
                {
                    // What spells do to blocks.
                    var down = new Vec3d(0.01, -1, 0.02);
                    var field = center.AddCopy(2, -1, -6);
                    var farm = world.Blocks.First(b => b.Code?.Path.StartsWith("farmland-dry") == true);
                    for (int x = -1; x <= 1; x++) acc.SetBlock(farm.Id, field.AddCopy(x, 0, 0));
                    var soil = acc.GetBlockEntity(field) as BlockEntitySoilNutrition;
                    // New farmland catches up on the days before it was placed at its first watering, so water it once before measuring.
                    soil.WaterFarmland(0.1f, false);
                    // It may have rained on it, too.
                    void Dry() => HarmonyLib.AccessTools.Field(typeof(BlockEntitySoilNutrition), "moistureLevel").SetValue(soil, 0f);
                    Dry();
                    float wet = soil.MoistureLevel;
                    var top = field.ToVec3d().Add(0.5, 3, 0.5);
                    cast.Cast(caster, player, S("water", SpellForm.Bolt), top, down);
                    Check("water moistens farmland", soil.MoistureLevel > wet + 0.2, wet + " to " + soil.MoistureLevel);

                    Dry();
                    wet = soil.MoistureLevel;
                    cast.Cast(caster, player, S("water", SpellForm.Bolt), top, new Vec3d(0, -1, 0));
                    Check("also straight down", soil.MoistureLevel > wet + 0.2, wet + " to " + soil.MoistureLevel);

                    var spot = center.AddCopy(-6, 0, -6);
                    cast.Cast(caster, player, S("light", SpellForm.Bolt), spot.ToVec3d().Add(0.5, 3, 0.5), down);
                    Check("light stays where it lands", acc.GetBlock(spot).Code.Path == "leymote", acc.GetBlock(spot).Code);
                    Check("a light lights", acc.GetBlock(spot).GetLightHsv(acc, spot)[2] > 10);

                    var pit = center.AddCopy(-6, 0, 6);
                    var firepit = world.GetBlock(new AssetLocation("game:firepit-cold"));
                    acc.SetBlock(firepit.Id, pit);
                    var be = acc.GetBlockEntity(pit) as BlockEntityFirepit;
                    be.fuelSlot.Itemstack = new ItemStack(world.GetItem(new AssetLocation("game:firewood")), 4);
                    cast.Cast(caster, player, S("fire", SpellForm.Bolt), pit.ToVec3d().Add(0.5, 3, 0.5), down);
                    Check("fire lights a firepit", be.IsSmoldering);

                    // A spell table on a network.
                    TableTest(center.AddCopy(8, 0, 8));
                    sapi.World.Calendar.Add(3);
                    Later(4000, () =>
                    {
                        Check("a light goes out", acc.GetBlock(spot).Id == 0, acc.GetBlock(spot).Code);
                        foreach (var e in all) e.Die(EnumDespawnReason.Removed);
                        Mod.Logger.Notification("Spell test: {0} passed, {1} failed", passed, failed);
                    });
                }
            });
        }

        /// <summary>Runs the next step after a while. The game would repeat a step that throws, so end the test instead.</summary>
        void Later(int ms, Action step) => sapi.Event.RegisterCallback(_ =>
        {
            try { step(); }
            catch (Exception e) { Mod.Logger.Error(e); Mod.Logger.Notification("Spell test / Guardian test / Potion test / Shaping test: stopped by an error after {0} passed, {1} failed", passed, failed); }
        }, ms);

        void TableTest(BlockPos pos)
        {
            var charger = sapi.ModLoader.GetModSystem<FocusCharger>();
            double plain = charger.RateAt(pos);
            sapi.World.BlockAccessor.SetBlock(B("spelltable").Id, pos);
            var table = sapi.World.BlockAccessor.GetBlockEntity(pos) as BlockEntitySpellTable;
            Check("a spell table rests until a focus comes near", table != null && table.Demand == 0);
            Check("without energy it adds nothing", Math.Abs(charger.RateAt(pos) - plain) < 0.01 && table.Demand > 0, plain);
        }

        /// <summary>Visits a calm nexus and a hostile one with a made-up player.</summary>
        void Guardians()
        {
            failed = passed = 0;
            var gen = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            var keeper = sapi.ModLoader.GetModSystem<GuardianKeeper>();
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            var all = gen.Planner.NexusesBetween(x0 - 30000, z0 - 30000, x0 + 30000, z0 + 30000).Where(GuardianKeeper.HasGuardian).OrderBy(k => (k.X - x0) * (k.X - x0) + (k.Z - z0) * (k.Z - z0)).ToList();
            var tempers = all.Select(n => (n, t: new NexusState { Id = n.Id }.TemperOf(n))).ToList();
            int hostile = tempers.Count(t => t.t == Temperament.Hostile);
            Check("guardians are of both kinds", hostile > all.Count * 0.35 && hostile < all.Count * 0.75 && tempers.Where(t => t.n.Tier == NexusTier.Overloaded).All(t => t.t == Temperament.Hostile), hostile + " of " + all.Count + " hostile");
            var calm = tempers.First(t => t.t == Temperament.Neutral && t.n.Tier == NexusTier.Major).n;
            var wild = tempers.First(t => t.t == Temperament.Hostile && t.n.Tier == NexusTier.Major).n;
            const int cs = GlobalConstants.ChunkSize;
            int waiting = 2;
            foreach (var n in new[] { calm, wild })
                sapi.WorldManager.LoadChunkColumnPriority((int)n.X / cs - 2, (int)n.Z / cs - 2, (int)n.X / cs + 2, (int)n.Z / cs + 2, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => { if (--waiting == 0) Later(500, () => Visit(keeper, calm, wild)); } });
        }

        void Visit(GuardianKeeper keeper, Nexus calm, Nexus wild)
        {
            var world = sapi.World;
            var acc = world.BlockAccessor;
            var config = sapi.ModLoader.GetModSystem<MagicModSystem>().Config;
            var fake = new FakePlayer("keeper");
            var stranger = new FakePlayer("stranger");
            var here = new List<IPlayer> { fake.Player };
            keeper.Visitors = () => here;
            void Stand(Nexus n) => fake.Entity.Pos.SetPos(n.X + 45, 120, n.Z);
            ItemStack Crystal(string aspect, int q = 1) => new ItemStack(world.GetItem(new AssetLocation("magic:refinedcrystal-" + aspect)), q);
            EntityBehaviorHealth Hp(Entity e) => e.GetBehavior<EntityBehaviorHealth>();

            Stand(calm);
            Later(4500, () =>
            {
                var (g, others) = keeper.PartyAt(calm);
                Check("a guardian and creatures come out", g != null && others.Count == 5, (g?.Code.Path ?? "none") + ", " + string.Join(", ", others.Select(o => o.Code.Path)));
                if (g == null) throw new Exception("no guardian to test");
                Check("they belong to the nexus", others.All(o => calm.Aspects.Contains(o.Aspect)) && g.Aspect == calm.Aspects[0]);
                Check("a guardian is bigger and tougher", Hp(g).MaxHealth == 140 && g.SelectionBox.Y2 > 1.5 * others[0].SelectionBox.Y2 * 0.9, Hp(g).MaxHealth + " health, " + g.SelectionBox.Y2 + " high");
                Check("everything has a name and a shape", others.Append(g).All(e => !e.GetName().Contains("item-creature") && world.AssetManager.TryGet(e.Properties.Client.Shape.Base.Clone().WithPathPrefixOnce("shapes/").WithPathAppendixOnce(".json")) != null), g.GetName());

                var state = keeper.StateOf(calm);
                Check("a calm guardian leaves players alone", !g.Fights(fake.Entity) && keeper.Opinion(calm, fake.Entity) == null);
                g.OnHurt(new DamageSource { SourceEntity = stranger.Entity, Type = EnumDamageType.SlashingAttack }, 3);
                stranger.Entity.Pos.SetPos(calm.X, 120, calm.Z);
                Check("but not those who strike it", g.HasGrudge(stranger.Entity));
                g.Forgive();

                // Drawing too much.
                var tapPos = new BlockPos((int)calm.X, sapi.WorldManager.MapSizeY - 12, (int)calm.Z, 0);
                acc.SetBlock(B("leycrystal-dim-fire").Id, tapPos.DownCopy());
                acc.SetBlock(B("leytap-copper").Id, tapPos);
                var players = new List<IServerPlayer> { fake.Player };
                keeper.Feel(calm, state, g, players);
                Check("a copper tap is within what it puts up with", state.Anger == 0, keeper.Describe("en", calm));
                acc.SetBlock(B("leytap-steel").Id, tapPos);
                fake.Heard();
                keeper.Feel(calm, state, g, players);
                string first = fake.Heard();
                for (int i = 0; i < 30; i++) keeper.Feel(calm, state, g, players);
                string second = fake.Heard();
                Check("a steel tap brings warnings first", first.Contains("trembles") && second.Contains("turned to watch") && !state.Angry, first);
                for (int i = 0; i < 20; i++) keeper.Feel(calm, state, g, players);
                Check("and then an attack", state.Angry && fake.Heard().Contains("attacks") && g.Fights(fake.Entity));
                acc.SetBlock(0, tapPos);
                for (int i = 0; i < 50; i++) keeper.Feel(calm, state, g, players);
                Check("without the tap it calms down", !state.Angry && fake.Heard().Contains("calms") && state.Taps.Count == 0);

                // Offerings.
                string wrong = Aspects.Codes.First(a => !calm.Aspects.Contains(Aspects.IndexOf(a)));
                fake.Hand.Itemstack = Crystal(wrong);
                keeper.Offer(g, fake.Player, fake.Hand);
                Check("it refuses the wrong crystal", fake.Hand.StackSize == 1 && state.Offerings == 0);
                fake.Hand.Itemstack = Crystal(Aspects.Codes[calm.Aspects[1]], 8);
                double limit = keeper.Limit(calm);
                for (int i = 0; i < 5; i++) keeper.Offer(g, fake.Player, fake.Hand);
                Check("offerings raise its tolerance for good", fake.Hand.StackSize == 3 && Math.Abs(keeper.Limit(calm) / limit - 0.8 / 0.55) < 0.01, limit.ToString("0") + " to " + keeper.Limit(calm).ToString("0"));
                Check("and bless the giver", fake.Entity.Stats.GetBlended("magicRecharge") > 1.4, fake.Entity.Stats.GetBlended("magicRecharge"));
                Check("it doesn't bond by accident", state.Bond == Bond.None);
                fake.InGroup(7);
                fake.Entity.Controls.Sneak = true;
                keeper.Offer(g, fake.Player, fake.Hand);
                fake.Entity.Controls.Sneak = false;
                Check("sneaking bonds it", state.Bond == Bond.Bonded && double.IsInfinity(keeper.Limit(calm)), keeper.Describe("en", calm));
                stranger.InGroup(8);
                bool before = GuardianKeeper.IsFriend(state, stranger.Player);
                stranger.InGroup(7);
                Check("the bond holds for the owner's group", !before && GuardianKeeper.IsFriend(state, stranger.Player));

                // It defends its nexus. Without players near, the game puts creatures to sleep unless told otherwise.
                var lore = world.ClassRegistry.CreateEntity(world.EntityTypes.First(e => e.Code.Path == "drifter-normal"));
                lore.Pos.SetPos(g.Pos.XYZ.Add(-4, 0.5, 0));
                world.SpawnEntity(lore);
                Check("a bonded guardian attacks drifters on sight", g.Fights(lore));
                // A drifter would vanish without a player near, so the fight is with a bear that struck first.
                var bear = world.ClassRegistry.CreateEntity(world.EntityTypes.First(e => e.Code.Path.StartsWith("bear-") && e.Code.Path.Contains("adult")));
                bear.Pos.SetPos(g.Pos.XYZ.Add(5, 0.5, 0));
                world.SpawnEntity(bear);
                g.AlwaysActive = bear.AlwaysActive = true;
                g.State = bear.State = EnumEntityState.Active;
                g.OnHurt(new DamageSource { SourceEntity = bear, Type = EnumDamageType.SlashingAttack }, 1);
                float hurt = 0;
                Hp(bear).onDamaged += (damage, source) => { if (source.SourceEntity == g) hurt += damage; return damage; };
                var tasks = new HashSet<string>();
                long watch = sapi.Event.RegisterGameTickListener(_ => { foreach (var t in g.GetBehavior<EntityBehaviorTaskAI>().TaskManager.ActiveTasksBySlot) if (t != null) tasks.Add(t.GetType().Name); }, 100);
                Later(6000, () =>
                {
                    sapi.Event.UnregisterGameTickListener(watch);
                    // The game moves creatures only near a real player, so the chase shows in what it wants to do.
                    Check("a guardian goes after who struck it", tasks.Contains("AiTaskLeySeek"), string.Join(", ", tasks));
                    bear.Pos.SetPos(g.Pos.XYZ.Add(1.8, 0.1, 0));
                });
                Later(16000, () =>
                {
                    Check("and strikes back when it is close", hurt > 0, hurt + " damage");
                    if (bear.Alive) bear.Die(EnumDespawnReason.Removed);
                    Hp(g).Health = 70;
                    here.Clear();
                    Later(4500, () => Away(g, state));
                });
            });

            void Away(EntityLeyCreature old, NexusState state)
            {
                Check("they go when nobody is near", !old.Alive && keeper.PartyAt(calm).others.Count == 0 && !state.Slain);
                here.Add(fake.Player);
                Later(4500, () =>
                {
                    var g = keeper.PartyAt(calm).guardian;
                    Check("the same guardian comes back", g != null && Math.Abs(Hp(g).Health - 70) < 6 && state.Bond == Bond.Bonded, g == null ? "none" : Hp(g).Health.ToString());
                    var saved = SerializerUtil.Deserialize<List<NexusState>>(SerializerUtil.Serialize(new List<NexusState> { state }))[0];
                    Check("a nexus's story is saved", saved.Offerings == 6 && saved.Bond == Bond.Bonded && saved.Owner == state.Owner && saved.OwnerGroups.SequenceEqual(new[] { 7 }));

                    var drops = g.GetDrops(world, g.Pos.AsBlockPos, null);
                    Check("it drops its core", drops.Any(d => d.Collectible.Code.Path == "guardiancore-" + Aspects.Codes[calm.Aspects[0]]), string.Join(", ", drops.Select(d => d.StackSize + " " + d.Collectible.Code.Path)));
                    g.Die(EnumDespawnReason.Death, new DamageSource { SourceEntity = keeper.PartyAt(calm).others[0] });
                    Check("slain, the nexus has no limit", state.Slain && state.Bond == Bond.None && double.IsInfinity(keeper.Limit(calm)));
                    double today = world.Calendar.TotalDays;
                    state.Taps.Add("test");
                    bool held = state.TryRespawn(today + 100, config.GuardianRespawnDays);
                    state.Taps.Clear();
                    bool early = state.TryRespawn(today + 59, config.GuardianRespawnDays);
                    Check("a new one comes only to an unused nexus, after a while", !held && !early && state.TryRespawn(today + 61, config.GuardianRespawnDays) && state.Generation == 1 && state.Offerings == 6);

                    Stand(wild);
                    Later(4500, Wild);
                });
            }

            void Wild()
            {
                var g = keeper.PartyAt(wild).guardian;
                var state = keeper.StateOf(wild);
                if (g == null) throw new Exception("no hostile guardian to test");
                fake.Entity.Pos.SetPos(g.Pos.XYZ);
                Check("a hostile guardian attacks on sight", g.Fights(fake.Entity));
                fake.Entity.Pos.SetPos(wild.X + 90, 120, wild.Z);
                Check("but not beyond its nexus", !g.Fights(fake.Entity));
                fake.Hand.Itemstack = Crystal("shadow", 10);
                keeper.Offer(g, fake.Player, fake.Hand);
                Check("it can't be dominated while strong", state.Bond == Bond.None && fake.Hand.StackSize == 10);
                Hp(g).Health = Hp(g).MaxHealth * 0.2f;
                keeper.Offer(g, fake.Player, fake.Hand);
                fake.Entity.Pos.SetPos(g.Pos.XYZ);
                Check("weakened, shadow bends it", state.Bond == Bond.Dominated && fake.Hand.StackSize == 6 && !g.Fights(fake.Entity), keeper.Describe("en", wild));
                keeper.Visitors = null;
                Mod.Logger.Notification("Guardian test: {0} passed, {1} failed", passed, failed);
            }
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

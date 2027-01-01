using System;
using System.Collections.Generic;
using System.Linq;
using Magic;
using Magic.Creatures;
using Magic.Energy;
using Magic.Ley;
using Magic.Shaping;
using Magic.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace MagicTest
{
    /// <summary><c>/magictest shaping</c> bends a real line in real land and crosses two into a nexus; <c>/magictest repair</c> repairs an overloaded one.</summary>
    public partial class MagicTestSystem
    {
        LeyShaping shaping;
        MagicWorldgen land;

        void Shaping()
        {
            failed = passed = 0;
            shaping = sapi.ModLoader.GetModSystem<LeyShaping>();
            land = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            var planner = land.Planner;

            // A strong stretch of a line, near the surface, with no nexus close by.
            var found = new List<(LeyLine line, int at, double far)>();
            foreach (var l in planner.LinesTouching(x0 - 4000, z0 - 4000, x0 + 4000, z0 + 4000))
                for (int i = 20; i < l.Segments - 20; i++)
                {
                    double far = Math.Sqrt((l.X[i] - x0) * (l.X[i] - x0) + (l.Z[i] - z0) * (l.Z[i] - z0));
                    if (Math.Abs(i - l.Anchor) < 20 || l.Strength(i) < 0.4 || l.Strength(i) > 0.8 || l.Depth(i) > 12) continue;
                    if (planner.NexusesBetween(l.X[i] - 400, l.Z[i] - 400, l.X[i] + 400, l.Z[i] + 400).Any()) continue;
                    found.Add((l, i, far));
                    i += 12;
                }
            found = found.OrderBy(f => f.far).ToList();
            Try(0);

            void Try(int number)
            {
                if (number >= Math.Min(5, found.Count)) { Check("there is a line to bend", false, found.Count); Done(); return; }
                var (line, at, _) = found[number];
                // Straight across the line.
                double hx = line.X[at + 1] - line.X[at - 1], hz = line.Z[at + 1] - line.Z[at - 1], len = Math.Sqrt(hx * hx + hz * hz);
                double sx = line.X[at], sz = line.Z[at], tx = sx - hz / len * 50, tz = sz + hx / len * 50;
                if (planner.LinesTouching(tx - 60, tz - 60, tx + 60, tz + 60).Any(l => l != line && l.Closest(tx, tz, 60, out _, out _))) { found.RemoveAt(number); Try(number); return; }
                const int cs = GlobalConstants.ChunkSize;
                sapi.WorldManager.LoadChunkColumnPriority((int)Math.Min(sx, tx) / cs - 1, (int)Math.Min(sz, tz) / cs - 1, (int)Math.Max(sx, tx) / cs + 1, (int)Math.Max(sz, tz) / cs + 1,
                    new ChunkLoadOptions
                    {
                        KeepLoaded = true,
                        OnLoaded = () => Later(2500, () =>
                        {
                            // Veins keep out of story places and stop at deep water.
                            if (CountNear(sx, sz, b => b.Code.Path.StartsWith("leycrystal-")) < 6) Try(number + 1); else Bending(line, at, sx, sz, tx, tz);
                        })
                    });
            }
        }

        int CountNear(double x, double z, System.Func<Block, bool> what)
        {
            int n = 0;
            var acc = sapi.World.BlockAccessor;
            for (int dx = -1; dx <= 1; dx++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    var pos = new BlockPos((int)x + dx, 0, (int)z + dz, 0);
                    for (pos.Y = acc.GetTerrainMapheightAt(pos) + 3; pos.Y > 3; pos.Y--) if (what(acc.GetBlock(pos))) n++;
                }
            return n;
        }

        void Bending(LeyLine line, double at, double sx, double sz, double tx, double tz)
        {
            var acc = sapi.World.BlockAccessor;
            var planner = land.Planner;
            string aspect = Aspects.Codes[line.Aspect];
            bool Live(Block b) => b.Code.Path.StartsWith("leycrystal-") && b.Code.Path.EndsWith("-" + aspect);
            bool Spent(Block b) => b.Code.Path == "spentcrystal";
            Check("the vein is there to begin with", CountNear(sx, sz, Live) > 5 && CountNear(tx, tz, Live) == 0, CountNear(sx, sz, Live));

            BlockEntityLeyTap Tap(double x, double z)
            {
                var pos = new BlockPos((int)x, sapi.WorldManager.MapSizeY - 20, (int)z, 0);
                acc.SetBlock(B("leycrystal-dim-" + aspect).Id, pos.DownCopy());
                acc.SetBlock(B("leytap-steel").Id, pos);
                return acc.GetBlockEntity(pos) as BlockEntityLeyTap;
            }
            BlockEntityLeyTap here = Tap(sx, sz), there = Tap(tx, tz);
            double full = here.Rate;
            Check("a tap works on the line and not beside it", full > 20 && there.Rate < 1, full.ToString("0") + " and " + there.Rate.ToString("0"));

            var fake = new FakePlayer("shaper").In(sapi.World);
            var bag = new InventoryGeneric(4, "magictest-1", sapi);
            fake.Bags.Add(bag);
            bag.Open(fake.Player);
            void Fill(string a, int n) { bag[0].Itemstack = n == 0 ? null : new ItemStack(I("magic:refinedcrystal-" + a), n); }
            var tool = new DummySlot(new ItemStack(I("magic:leyshaper")));
            string Work(double x, double z, bool sneak = false) => ItemLeyShaper.Work(sapi, fake.Player, tool, x, z, null, sneak);

            Check("no line, no hold", Work(tx, tz).StartsWith("There is no leyline"));
            Check("the shaper takes hold of a line", Work(sx, sz).StartsWith("You hold the line of " + aspect));
            Check("sneaking lets go", Work(sx, sz, true).StartsWith("You let go") && Work(sx, sz).StartsWith("You hold"));
            Check("not too far", Work(sx + 90, sz + 90).Contains("96 blocks at most"));
            Fill(aspect, 7);
            Check("it takes eight crystals for 50 blocks", Work(tx, tz) == "That takes 8 refined crystals of " + aspect + "." && bag[0].StackSize == 7, bag[0].StackSize);

            // Somebody else's land.
            var claim = LandClaim.CreateClaim("someone", 0);
            claim.OwnedByPlayerUid = "test-someone";
            claim.Areas.Add(new Cuboidi((int)tx - 6, 1, (int)tz - 6, (int)tx + 6, sapi.WorldManager.MapSizeY - 1, (int)tz + 6));
            sapi.World.Claims.Add(claim);
            fake.Level = 0;
            Fill(aspect, 20);
            string refused = Work(tx, tz);
            Check("a line can't be pulled through somebody's land", refused.Contains("belongs to someone else"), refused);
            sapi.World.Claims.Remove(claim);
            fake.Level = 99999;

            var others = planner.NexusesBetween(sx - 6000, sz - 6000, sx + 6000, sz + 6000).Where(n => Math.Abs(n.X - sx) + Math.Abs(n.Z - sz) > 300).ToList();
            string bent = Work(tx, tz);
            Check("the line bends", bent.StartsWith("The ground hums") || bent.StartsWith("The lines collide"), bent);
            Check("and it costs eight", bag[0].StackSize == 12, bag[0].StackSize);
            Check("the taps feel it at once", here.Rate < full * 0.5 && there.Rate > full * 0.8, here.Rate.ToString("0") + " and " + there.Rate.ToString("0"));
            var now = planner.Find(line.Id, tx, tz);
            now.Closest(tx, tz, 20, out double off, out double place);
            Check("it runs through the new place", off < 0.5 && Math.Abs(place - at) < 0.5, off);
            Check("its nexus end stays put", now.X[now.Anchor] == line.X[line.Anchor] && Enumerable.Range(0, now.X.Length).Where(i => Math.Abs(i - at) > 9).All(i => now.X[i] == line.X[i] && now.Z[i] == line.Z[i]));
            double gap = Enumerable.Range(0, now.Segments).Max(i => Math.Sqrt(Math.Pow(now.X[i + 1] - now.X[i], 2) + Math.Pow(now.Z[i + 1] - now.Z[i], 2)));
            Check("it has no jumps", gap < 40, gap);

            // The same after a restart: the changes done again on a fresh plan.
            var fresh = new LeyPlanner(sapi.WorldManager.SeedWorldgen, sapi.ModLoader.GetModSystem<MagicModSystem>().Config);
            shaping.Replay(fresh);
            var again = fresh.Find(line.Id, tx, tz);
            Check("a restart gives the same line", again != null && again.X.SequenceEqual(now.X) && again.Z.SequenceEqual(now.Z));

            Check("other nexuses stay what they are", others.All(o => planner.NexusesBetween(o.X - 1, o.Z - 1, o.X + 1, o.Z + 1).Any(n => n.Id == o.Id)), others.Count);
            Check("a strong line close to its nexus holds fast", shaping.Bend(null, now, now.Anchor + 3, now.X[now.Anchor + 3] + 20, now.Z[now.Anchor + 3], out _, out _, false) == "magic:shape-fixed");

            Later(6000, () =>
            {
                Check("the vein has moved", CountNear(tx, tz, Live) > 5, CountNear(tx, tz, Live));
                Check("the old bed is spent", CountNear(sx, sz, Live) == 0 && CountNear(sx, sz, Spent) > 5, CountNear(sx, sz, Live) + " live, " + CountNear(sx, sz, Spent) + " spent");
                // Followed all along the bend, in loaded land.
                int seen = 0, whole = 0;
                for (double a = at - 3; a <= at + 3; a += 0.5)
                {
                    now.PointAt(a, out double x, out double z);
                    if (acc.GetMapChunk((int)x / 32, (int)z / 32) == null) continue;
                    seen++;
                    if (CountNear(x, z, Live) > 3) whole++;
                }
                Check("the new vein is whole", seen > 3 && whole >= seen * 0.8, whole + " of " + seen);

                double before = there.Rate;
                tool.Itemstack.Attributes.SetInt("mode", 1);
                string stronger = Work(tx, tz);
                Check("a line can be made stronger", stronger.Contains("grows brighter") && there.Rate > before + 8 && bag[0].StackSize == 8, before.ToString("0") + " to " + there.Rate.ToString("0"));
                Crossing();
            });
        }

        /// <summary>Two lines that nearly meet are pulled across each other, in land that is already there.</summary>
        void Crossing()
        {
            var planner = land.Planner;
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            var lines = planner.LinesTouching(x0 - 9000, z0 - 9000, x0 + 9000, z0 + 9000);
            var spots = new List<(LeyLine line, int at, double x, double z, double toX, double toZ)>();
            foreach (var a in lines)
                for (int i = 14; i < a.Segments - 14; i += 3)
                {
                    if (Math.Abs(i - a.Anchor) < 16 || a.Strength(i) < 0.3 || planner.NexusesBetween(a.X[i] - 420, a.Z[i] - 420, a.X[i] + 420, a.Z[i] + 420).Any()) continue;
                    var other = lines.FirstOrDefault(l => l.Aspect != a.Aspect && l.Closest(a.X[i], a.Z[i], 60, out _, out double p) && l.Strength(p) > 0.3);
                    if (other == null) continue;
                    other.Closest(a.X[i], a.Z[i], 60, out double d, out double at);
                    other.PointAt(at, out double ox, out double oz);
                    double k = (d + 25) / Math.Max(1, d);
                    spots.Add((a, i, ox, oz, a.X[i] + (ox - a.X[i]) * k, a.Z[i] + (oz - a.Z[i]) * k));
                    i += 30;
                }
            spots = spots.OrderBy(s => (s.x - x0) * (s.x - x0) + (s.z - z0) * (s.z - z0)).ToList();
            Try(0);

            void Try(int number)
            {
                if (number >= Math.Min(6, spots.Count)) { Check("there are lines to cross on dry soil", false, spots.Count + " places"); Done(); return; }
                var s = spots[number];
                const int cs = GlobalConstants.ChunkSize;
                sapi.WorldManager.LoadChunkColumnPriority((int)s.x / cs - 3, (int)s.z / cs - 3, (int)s.x / cs + 3, (int)s.z / cs + 3, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Later(1500, () =>
                {
                    // Under water or on bare rock nothing can take root.
                    if (Rooting(s.x, s.z) < 600) { Try(number + 1); return; }
                    string problem = shaping.Bend(null, planner.Find(s.line.Id, s.line.X[s.at], s.line.Z[s.at]), s.at, s.toX, s.toZ, out var made, out bool crowded, false);
                    // The lines cross twice, and the nexus may form at the far crossing, where no land is loaded.
                    if (made != null && Math.Max(Math.Abs(made.X - s.x), Math.Abs(made.Z - s.z)) > 60)
                    {
                        Mod.Logger.Notification("A nexus formed {0:0} blocks away, trying the next place", Math.Sqrt(Math.Pow(made.X - s.x, 2) + Math.Pow(made.Z - s.z, 2)));
                        Try(number + 1);
                        return;
                    }
                    Check("lines pulled across each other make a nexus", made != null, problem ?? (made == null ? "none, crowded " + crowded : string.Join(" and ", made.Aspects.Select(q => Aspects.Codes[q]))));
                    if (made == null) { Done(); return; }
                    Later(5000, () => Growing(made));
                }) });
            }
        }

        BlockPos Ground(double x, double z)
        {
            var pos = new BlockPos((int)Math.Floor(x), 0, (int)Math.Floor(z), 0);
            pos.Y = sapi.World.BlockAccessor.GetTerrainMapheightAt(pos);
            return pos;
        }

        /// <summary>Soil under the open sky within 16 blocks.</summary>
        int Rooting(double x, double z)
        {
            int n = 0;
            for (int dx = -16; dx <= 16; dx++)
                for (int dz = -16; dz <= 16; dz++)
                {
                    var pos = Ground(x + dx, z + dz);
                    if (sapi.World.BlockAccessor.GetBlock(pos).BlockMaterial == EnumBlockMaterial.Soil && sapi.World.BlockAccessor.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid).Id == 0) n++;
                }
            return n;
        }

        void Growing(Nexus made)
        {
            var reading = land.Planner.Read(made.X, made.Z);
            Check("it gives a nexus's energy", reading.FromNexus && reading.Nexus.Id == made.Id && reading.PowerPerHour > 100, reading.PowerPerHour);
            int Of(string start)
            {
                int n = 0;
                for (int dx = -26; dx <= 26; dx++)
                    for (int dz = -26; dz <= 26; dz++)
                    {
                        var pos = Ground(made.X + dx, made.Z + dz);
                        for (int up = 0; up <= 1; up++) if (sapi.World.BlockAccessor.GetBlock(pos.UpCopy(up)).Code.Path.StartsWith(start)) n++;
                    }
                return n;
            }
            shaping.Spread();
            int hearts = Of("nexusheart-minor"), young = Of("leyground-");
            sapi.World.Calendar.Add(24 * 7);
            shaping.Spread();
            int week = Of("leyground-");
            sapi.World.Calendar.Add(24 * 20);
            shaping.Spread();
            int old = Of("leyground-");
            Check("a heart appears in old land", hearts == 1, hearts);
            Check("its landscape spreads day by day", young < 60 && week > young + 40 && old > week + 200, young + ", " + week + ", " + old + " soil, " + Of("glowplant-") + " plants, " + Of("leycluster-") + " crystals");
            Done();
        }

        void Repair()
        {
            failed = passed = 0;
            land = sapi.ModLoader.GetModSystem<MagicWorldgen>();
            var planner = land.Planner;
            double x0 = sapi.World.DefaultSpawnPosition.X, z0 = sapi.World.DefaultSpawnPosition.Z;
            var n = planner.NexusesBetween(x0 - 30000, z0 - 30000, x0 + 30000, z0 + 30000).Where(k => k.Tier == NexusTier.Overloaded).OrderBy(k => (k.X - x0) * (k.X - x0) + (k.Z - z0) * (k.Z - z0)).First();
            const int cs = GlobalConstants.ChunkSize;
            sapi.WorldManager.LoadChunkColumnPriority((int)n.X / cs - 2, (int)n.Z / cs - 2, (int)n.X / cs + 2, (int)n.Z / cs + 2, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = () => Later(3000, () => Repairing(n)) });
        }

        void Repairing(Nexus n)
        {
            var acc = sapi.World.BlockAccessor;
            var config = sapi.ModLoader.GetModSystem<MagicModSystem>().Config;
            var state = sapi.ModLoader.GetModSystem<GuardianKeeper>().StateOf(n);
            var fake = new FakePlayer("mender").In(sapi.World);
            BlockPos heart = null;
            var crystals = new List<BlockPos>();
            for (int x = -60; x <= 60; x++)
                for (int z = -60; z <= 60; z++)
                {
                    var pos = new BlockPos((int)n.X + x, 0, (int)n.Z + z, 0);
                    if (acc.GetMapChunkAtBlockPos(pos) == null) continue;
                    int g = land.FindSite(n)?.BaseY ?? 110;
                    for (int y = g - 24; y < g + 24; y++)
                    {
                        pos.Y = y;
                        var block = acc.GetBlock(pos);
                        if (block.Code.Path == "nexusheart-overloaded") heart = pos.Copy();
                        else if (block.Code.Path.StartsWith("leycrystal-") && y > g) crystals.Add(pos.Copy());
                    }
                }
            Check("the overgrown nexus is there", heart != null && crystals.Count > config.OvergrowthToClear, crystals.Count + " crystals, heart " + (heart?.ToString() ?? "missing") + ", blocked " + land.FindSite(n)?.Blocked);
            if (heart == null) { Done(); return; }

            var tapPos = new BlockPos((int)n.X, sapi.WorldManager.MapSizeY - 20, (int)n.Z, 0);
            acc.SetBlock(B("leycrystal-dim-fire").Id, tapPos.DownCopy());
            acc.SetBlock(B("leytap-steel").Id, tapPos);
            var tap = acc.GetBlockEntity(tapPos) as BlockEntityLeyTap;
            Check("it is too wild to tap", tap.Wild && tap.Rate == 0);

            string Give(string aspect, int amount)
            {
                fake.Hand.Itemstack = aspect == null ? null : new ItemStack(I("magic:refinedcrystal-" + aspect), amount);
                fake.Heard();
                sapi.World.BlockAccessor.GetBlock(heart).OnBlockInteractStart(sapi.World, fake.Player, new BlockSelection { Position = heart });
                return fake.Heard();
            }
            Check("the heart tells what it needs", Give(null, 0).Contains("cut away: 0%") && Give(null, 0).Contains("4 shadow"), Give(null, 0));
            Check("its guardian comes first", Give("fire", 4).Contains("guardian") && fake.Hand.StackSize == 4);
            state.Slain = true;
            Check("then the overgrowth", Give("fire", 4).Contains("overgrowth") && fake.Hand.StackSize == 4);

            var tool = new DummySlot(new ItemStack(I("magic:leyshaper")));
            tool.Itemstack.Attributes.SetInt("mode", 2);
            var stone = tapPos.AddCopy(5, 0, 0);
            Check("only overgrown crystal gives way", ItemLeyShaper.Work(sapi, fake.Player, tool, n.X, n.Z, new BlockPos((int)n.X + 600, 100, (int)n.Z, 0), false).Contains("doesn't give way"));
            int cuts = 0;
            foreach (var pos in crystals)
            {
                if (state.Cleared >= config.OvergrowthToClear) break;
                if (acc.GetBlock(pos).Id != 0 && ItemLeyShaper.Work(sapi, fake.Player, tool, n.X, n.Z, pos, false) == null) cuts++;
            }
            Check("cutting clears it", state.Cleared >= config.OvergrowthToClear && fake.Heard().Contains("overgrowth is broken"), cuts + " cuts");
            Check("the heart keeps its foot", acc.GetBlock(heart).Code.Path == "nexusheart-overloaded" && acc.GetBlock(heart.DownCopy()).Code.Path.StartsWith("leycrystal-"));

            Check("the heart takes what it needs", Give("fire", 10).Contains("1 of 8") && fake.Hand.StackSize == 6, fake.Hand.StackSize);
            Check("and no more of one kind", Give("fire", 3).Contains("enough") && fake.Hand.StackSize == 3);
            string end = null;
            foreach (string aspect in Aspects.Codes.Skip(1)) end = Give(aspect, 4);
            double power = land.Planner.NexusPower(n);
            Check("all eight mend it", state.Restored && acc.GetBlock(heart).Code.Path == "nexusheart-restored" && end.Contains("whole again"), end);
            Check("now it gives its energy", !tap.Wild && tap.Rate > power * 0.9 && power > 1000, $"{tap.Rate:0} of {power:0}");
            Check("and says so", Give(null, 0).StartsWith("A restored nexus"));
            Done();
        }

        void Done() => Mod.Logger.Notification("Shaping test: {0} passed, {1} failed", passed, failed);
    }
}

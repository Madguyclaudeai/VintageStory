using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using GeologyProspecting.Prospecting;
using GeologyProspecting.Tools;
using GeologyProspecting.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace GeologyProspectingTest
{
    /// <summary>
    /// <c>/geologytest run</c> on a server console: uses every tool as made-up players on real, generated land and checks what
    /// they are told against the blocks that are there. <c>/geologytest reload</c> after a restart checks what was saved.
    /// Results go to the log as lines starting with TEST, and end with TESTS DONE.
    /// </summary>
    public class GeologyTest : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize, Radius = 7;
        ICoreServerAPI sapi, fakeApi;
        IServerWorldAccessor fakeWorld;
        ProspectingSystem system;
        readonly List<FakePlayer> online = new List<FakePlayer>();
        int passed, failed;
        BlockPos centre;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            api.ChatCommands.Create("geologytest").WithDescription("Self-test").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("run").HandleWith(_ => Load(Run)).EndSubCommand()
                .BeginSubCommand("reload").HandleWith(_ => { Guard(Reload); return TextCommandResult.Success(); }).EndSubCommand();
        }

        void Log(string text) => Mod.Logger.Notification("TEST " + text.Replace("\n", "\n    "));

        void Check(bool ok, string what, string detail = "")
        {
            if (ok) passed++; else failed++;
            Log((ok ? "pass  " : "FAIL  ") + what + (detail == "" ? "" : ": " + detail));
        }

        TextCommandResult Load(Action then)
        {
            centre = sapi.World.DefaultSpawnPosition.AsBlockPos;
            int cx = centre.X / Cs, cz = centre.Z / Cs, pending = 1;
            sapi.WorldManager.LoadChunkColumnPriority(cx - Radius, cz - Radius, cx + Radius, cz + Radius, new ChunkLoadOptions
            {
                KeepLoaded = true,
                OnLoaded = () => { if (--pending == 0) sapi.Event.RegisterCallback(_ => Guard(then), 2000); }
            });
            return TextCommandResult.Success("Loading land");
        }

        void Guard(Action test)
        {
            try { SetUp(); test(); }
            catch (Exception e) { Check(false, "the test itself", e.ToString()); }
            Mod.Logger.Notification("TESTS DONE {0} passed, {1} failed", passed, failed);
        }

        void SetUp()
        {
            system = sapi.ModLoader.GetModSystem<ProspectingSystem>();
            var claims = Stub.Make<ILandClaimAPI>(null, new Dictionary<string, Answer> { ["TryAccess"] = _ => true });
            fakeWorld = Stub.Make<IServerWorldAccessor>(sapi.World, new Dictionary<string, Answer>
            {
                ["get_AllOnlinePlayers"] = _ => online.Select(p => (IPlayer)p.Player).ToArray(),
                ["PlayerByUid"] = a => online.FirstOrDefault(p => p.Player.PlayerUID == (string)a[0])?.Player,
                ["get_Claims"] = _ => claims,
                ["get_Api"] = _ => fakeApi
            });
            fakeApi = Stub.Make<ICoreServerAPI>(sapi, new Dictionary<string, Answer> { ["get_World"] = _ => fakeWorld });
            Replace(system, "sapi", fakeApi);
            Replace(system.Store, "sapi", fakeApi);
        }

        static void Replace(object on, string field, object value) => on.GetType().GetField(field, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(on, value);

        FakePlayer Join(string name)
        {
            var p = new FakePlayer(name);
            p.Entity.World = fakeWorld;
            online.Add(p);
            return p;
        }

        // ---- What is really in the ground ----

        Dictionary<string, List<Vec3d>> real;

        void FindRealOre()
        {
            real = new Dictionary<string, List<Vec3d>>();
            var ba = sapi.World.BlockAccessor;
            var pos = new BlockPos(0);
            int x0 = (centre.X / Cs - Radius) * Cs, z0 = (centre.Z / Cs - Radius) * Cs, size = (2 * Radius + 1) * Cs;
            for (int x = x0; x < x0 + size; x++)
                for (int z = z0; z < z0 + size; z++)
                {
                    int top = ba.GetRainMapHeightAt(x, z);
                    for (int y = 1; y <= top; y++)
                    {
                        var b = ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Solid);
                        if (b.Id == 0 || !b.Code.Path.StartsWith("ore-", StringComparison.Ordinal)) continue;
                        string code = OreIndex.CodeFor(b.Variant["type"] ?? b.Variant["ore"]);
                        if (code == "flint") continue;   // the pick has never shown it
                        if (!real.TryGetValue(code, out var list)) real[code] = list = new List<Vec3d>();
                        list.Add(new Vec3d(x + 0.5, y + 0.5, z + 0.5));
                    }
                }
            Log("ore in the test land: " + string.Join(", ", real.OrderByDescending(r => r.Value.Count).Select(r => r.Key + " " + r.Value.Count)));
        }

        double DistanceToReal(string code, Vec3d at) => real.TryGetValue(code, out var l) ? Math.Sqrt(l.Min(p => p.SquareDistanceTo(at))) : 9999;
        double FlatToReal(string code, Vec3d at) => real.TryGetValue(code, out var l) ? l.Min(p => SurveyStore.Flat(p, at)) : 9999;

        int OreNear(string code, Vec3d at) => real.TryGetValue(code, out var l) ? l.Count(p => SurveyStore.Flat(p, at) <= 16) : 0;

        BlockPos Rock(double x, double z)
        {
            var ba = sapi.World.BlockAccessor;
            var pos = new BlockPos((int)x, ba.GetRainMapHeightAt((int)x, (int)z), (int)z, 0);
            while (pos.Y > 1 && ba.GetBlock(pos).Attributes?["propickable"].AsBool() != true) pos.Y--;
            return pos;
        }

        // ---- The tests ----

        void Run()
        {
            FindRealOre();
            Assets();
            Readings();
            Walks();
            Pick();
            Sharing();
            Samples();
            Rods();
            Drill();
            Signs();
            River();
        }

        void Assets()
        {
            Check(sapi.World.GetItem(new AssetLocation("prospectingpick-copper")) is ItemSurveyPick, "the game's pick uses the new code");
            foreach (string code in new[] { "touchstone", "coredrill-copper", "coredrill-steel", "rocksample", "surveyreport" })
                Check(sapi.World.GetItem(new AssetLocation("geologyprospecting", code)) != null, "item " + code);
            foreach (string code in new[] { "surveystake", "soundingrod", "assaytable-north", "stainedrock-rust", "indicatorplant-zincviolet-free" })
                Check(sapi.World.GetBlock(new AssetLocation("geologyprospecting", code)) != null, "block " + code);
            var made = sapi.World.GridRecipes.Where(r => r.Output?.Code?.Domain == "geologyprospecting").Select(r => r.Output.Code.Path).Distinct().OrderBy(s => s).ToList();
            Check(made.Count == 11, "recipes", string.Join(", ", made));
            var depths = new[] { "copper", "tinbronze", "iron", "steel" }.Select(m => sapi.World.GetItem(new AssetLocation("geologyprospecting", "coredrill-" + m)).Attributes["drillDepth"].AsInt()).ToArray();
            Check(depths.SequenceEqual(new[] { 40, 60, 90, 128 }), "drill depths", string.Join(" ", depths));
        }

        /// <summary>Each reading against a plain count of the blocks around it.</summary>
        void Readings()
        {
            int n = 0, countsRight = 0, targetsRight = 0, missed = 0;
            var rand = new Random(5);
            for (int i = 0; i < 60; i++)
            {
                var at = Rock(centre.X + rand.Next(-120, 121), centre.Z + rand.Next(-120, 121)).ToVec3d().Add(0.5, 0.5, 0.5);
                var signals = system.Scanner.Read(at, 48);
                foreach (var s in signals)
                {
                    n++;
                    int inner = real[s.Code].Count(p => InRange(p, at, 45)), outer = real[s.Code].Count(p => InRange(p, at, 51));
                    if (s.Blocks >= inner && s.Blocks <= outer) countsRight++;
                    if (DistanceToReal(s.Code, s.Target) < 8) targetsRight++;
                }
                foreach (var kv in real) if (kv.Value.Count(p => InRange(p, at, 45)) > 0 && signals.All(s => s.Code != kv.Key)) missed++;
            }
            Check(n > 0 && countsRight == n, "readings count the blocks that are there", countsRight + " of " + n);
            Check(targetsRight >= n * 0.95, "readings point at ore", targetsRight + " of " + n + " within 8 blocks of real ore");
            Check(missed == 0, "no ore in range is missed", missed + " missed");
        }

        static bool InRange(Vec3d p, Vec3d at, double r)
        {
            double dx = p.X - at.X, dy = (p.Y - at.Y) / 2, dz = p.Z - at.Z;
            return dx * dx + dy * dy + dz * dz < r * r;
        }

        /// <summary>Does following the hints, and nothing else, bring you to ore?</summary>
        void Walks()
        {
            var steps = new Dictionary<string, (int x, int z)> { ["north"] = (0, -1), ["northeast"] = (1, -1), ["east"] = (1, 0), ["southeast"] = (1, 1), ["south"] = (0, 1), ["southwest"] = (-1, 1), ["west"] = (-1, 0), ["northwest"] = (-1, -1) };
            var rand = new Random(9);
            int walks = 0, arrived = 0, samples = 0;
            var gain = new List<double>();
            string story = null;
            for (int i = 0; i < 40; i++)
            {
                var p = Join("Walker" + i);
                double x = centre.X + rand.Next(-90, 91), z = centre.Z + rand.Next(-90, 91);
                var start = Rock(x, z).ToVec3d();
                system.TakeSurvey(p.Player, Rock(x, z));
                string first = p.Heard();
                if (first.Contains("No prospectable")) continue;
                x += 12;
                string ore = null, told = first;
                walks++;
                for (int step = 0; step < 14; step++)
                {
                    var rock = Rock(x, z);
                    system.TakeSurvey(p.Player, rock);
                    samples++;
                    string text = p.Heard();
                    told += "\n---\n" + text;
                    // The hint lines, "Galena: strongest to the north, close by."
                    var hints = text.Split('\n').Where(l => l.Contains(": strongest ")).ToList();
                    string hint = ore == null ? hints.FirstOrDefault() : hints.FirstOrDefault(l => l.StartsWith(ore + ":"));
                    if (hint == null) break;
                    ore = hint.Substring(0, hint.IndexOf(':'));
                    if (hint.Contains("right around here"))
                    {
                        string code = real.Keys.First(c => Lang.Get("ore-" + c) == ore);
                        double d = FlatToReal(code, rock.ToVec3d().Add(0.5, 0, 0.5));
                        gain.Add(OreNear(code, rock.ToVec3d()) / (double)Math.Max(1, OreNear(code, start)));
                        if (d <= 10) arrived++;
                        break;
                    }
                    string dir = steps.Keys.OrderByDescending(k => k.Length).First(k => hint.Contains("to the " + k));
                    double stride = hint.Contains("far off") ? 24 : hint.Contains("some way") ? 16 : 11;
                    if (steps[dir].x != 0 && steps[dir].z != 0) stride *= 0.71;
                    x += steps[dir].x * stride;
                    z += steps[dir].z * stride;
                }
                story ??= told;
            }
            Log("one walk, as the player reads it:\n" + story);
            Check(walks > 0 && arrived >= walks * 0.8, "following the hints leads to ore", string.Format("{0} of {1} walks ended within 10 blocks of real ore, {2:0.0} samples each", arrived, walks, samples / (double)Math.Max(1, walks)));
            gain.Sort();
            Check(gain[gain.Count / 2] >= 1.5, "there is more ore where the hints end", string.Format("{0:0.0} times as much within 16 blocks as at the start (middle of all walks; 10% of walks below {1:0.0})", gain[gain.Count / 2], gain[gain.Count / 10]));
            Check(!story.Contains(centre.X.ToString()), "no coordinates in the text");
        }

        /// <summary>The pick itself, breaking a real block in each mode.</summary>
        void Pick()
        {
            var p = Join("Digger");
            var pick = (ItemSurveyPick)sapi.World.GetItem(new AssetLocation("prospectingpick-copper"));
            p.Hand.Itemstack = new ItemStack(pick);
            for (int mode = 0; mode < 3; mode++)
            {
                p.Hand.Itemstack.Attributes.SetInt("toolMode", mode);
                var pos = Rock(centre.X + mode * 3, centre.Z + 40);
                int before = pick.GetRemainingDurability(p.Hand.Itemstack);
                pick.OnBlockBrokenWith(fakeWorld, p.Entity, p.Hand, new BlockSelection { Position = pos, Face = BlockFacing.UP });
                string text = p.Heard();
                bool gone = sapi.World.BlockAccessor.GetBlock(pos).Attributes?["propickable"].AsBool() != true;
                Check(gone && (mode == 2 ? p.Given.Count == 1 : text != ""), "pick mode " + mode, text + " wear " + (before - pick.GetRemainingDurability(p.Hand.Itemstack)));
            }
            p.Hand.Itemstack.Attributes.RemoveAttribute("toolMode");
            Check(pick.GetToolMode(p.Hand, p.Player, null) == 0, "a new pick starts in survey mode");
        }

        /// <summary>A spot with a good amount of some ore in reach.</summary>
        Vec3d RichSpot()
        {
            var ore = real.Where(r => r.Value.Count > 300).OrderBy(r => r.Value.Count).First().Value;
            var mid = ore.Where(p => Math.Abs(p.X - centre.X) < 150 && Math.Abs(p.Z - centre.Z) < 150).DefaultIfEmpty(ore[0]).ToList();
            return mid[mid.Count / 2];
        }

        void Sharing()
        {
            var anna = Join("Anna"); var ben = Join("Ben"); var stranger = Join("Cleo");
            anna.InGroup(7); ben.InGroup(7); stranger.InGroup(8);
            var spot = RichSpot();
            system.TakeSurvey(anna.Player, Rock(spot.X + 14, spot.Z));
            anna.Heard();
            string b = ben.Heard();
            Check(b.StartsWith("Anna shared a sample"), "the group hears of a sample", b);
            Check(stranger.Heard() == "", "others don't");
            system.TakeSurvey(ben.Player, Rock(spot.X + 14, spot.Z + 14));
            b = ben.Heard();
            Check(b.Contains("strongest"), "two people's samples combine", b);
            Check(b.Contains("close by") || b.Contains("way off") || b.Contains("far off") || b.Contains("right around"), "two people learn a distance from two samples");
            system.TakeSurvey(stranger.Player, Rock(spot.X, spot.Z + 14));
            Check(!stranger.Heard().Contains("strongest"), "a stranger's single sample gives no direction");

            // Stake
            var world = (IWorldAccessor)fakeWorld;
            var pos = Rock(spot.X + 14, spot.Z).UpCopy();
            var stake = sapi.World.GetBlock(new AssetLocation("geologyprospecting", "surveystake"));
            sapi.World.BlockAccessor.SetBlock(stake.Id, pos);
            stake.OnBlockInteractStart(world, ben.Player, new BlockSelection { Position = pos, Face = BlockFacing.UP });
            var info = new System.Text.StringBuilder();
            sapi.World.BlockAccessor.GetBlockEntity<BlockEntitySurveyStake>(pos).GetBlockInfo(stranger.Player, info);
            Check(info.ToString().Contains("Sample by Anna"), "a stake shows the reading to anyone", info.ToString().Trim());

            // Report
            var table = sapi.World.GetBlock(new AssetLocation("geologyprospecting", "assaytable-north"));
            var tpos = pos.AddCopy(2, 0, 0);
            sapi.World.BlockAccessor.SetBlock(table.Id, tpos);
            anna.Hand.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("paper-parchment")), 2);
            table.OnBlockInteractStart(world, anna.Player, new BlockSelection { Position = tpos, Face = BlockFacing.UP });
            Check(anna.Given.Count == 1 && anna.Hand.StackSize == 1, "a report is written on parchment", anna.Heard());
            system.ReadReport(stranger.Player, anna.Given[0]);
            string read = stranger.Heard();
            Check(read.StartsWith("Added"), "a stranger can read it", read);
            system.ReadReport(stranger.Player, anna.Given[0]);
            Check(stranger.Heard().StartsWith("You already know"), "reading it twice adds nothing");
        }

        void Samples()
        {
            var dan = Join("Dan"); var eva = Join("Eva");
            var spot = RichSpot();
            var stack = system.MakeSample(dan.Player, Rock(spot.X + 5, spot.Z + 3));
            // Through the save format, as in a chest.
            var copy = new ItemStack(stack.ToBytes());
            copy.ResolveBlockOrItem(sapi.World);
            eva.Hand.Itemstack = copy;
            var table = sapi.World.GetBlock(new AssetLocation("geologyprospecting", "assaytable-north"));
            table.OnBlockInteractStart(fakeWorld, eva.Player, new BlockSelection { Position = centre.Copy(), Face = BlockFacing.UP });
            string text = eva.Heard();
            Check(text.Contains("Assay of the sample taken by Dan") && text.Contains("ore blocks in reach") && text.Contains("strongest"), "a sealed sample read by someone else", text);
            Check(eva.Hand.Empty, "the sample is used up");
        }

        void Rods()
        {
            var finn = Join("Finn"); var gwen = Join("Gwen");
            var spot = RichSpot();
            var block = sapi.World.GetBlock(new AssetLocation("geologyprospecting", "soundingrod"));
            var rods = new[] { Rock(spot.X - 24, spot.Z).UpCopy(), Rock(spot.X + 30, spot.Z).UpCopy() };
            foreach (var pos in rods)
            {
                sapi.World.BlockAccessor.SetBlock(block.Id, pos);
                sapi.World.BlockAccessor.GetBlockEntity(pos).Api = fakeApi;
            }
            finn.Hand.Itemstack = new ItemStack(sapi.World.GetItem(new AssetLocation("hammer-copper")));
            block.OnBlockInteractStart(fakeWorld, finn.Player, new BlockSelection { Position = rods[0], Face = BlockFacing.UP });
            string alone = finn.Heard();
            Check(alone.Contains("Someone listening") && alone.Contains("in the east"), "a rod struck alone", alone);
            gwen.Entity.Pos.SetPos(rods[1]);
            block.OnBlockInteractStart(fakeWorld, gwen.Player, new BlockSelection { Position = rods[1], Face = BlockFacing.UP });
            gwen.Heard();
            sapi.Event.RegisterCallback(_ => { }, 1);
            System.Threading.Thread.Sleep(2100);
            block.OnBlockInteractStart(fakeWorld, finn.Player, new BlockSelection { Position = rods[0], Face = BlockFacing.UP });
            string f = finn.Heard(), g = gwen.Heard();
            Check(f != "" && !f.Contains("Someone listening") && g.Contains("in the west"), "with someone listening both hear the ores", f + "\n" + g);
            foreach (var pos in rods) sapi.World.BlockAccessor.SetBlock(0, pos);
        }

        void Drill()
        {
            var spot = RichSpot();
            var top = Rock(spot.X, spot.Z);
            string near = system.DrillLog("en", top, (int)(top.Y - spot.Y) + 4), none = system.DrillLog("en", top, 1);
            Check(near.Contains(" blocks") && !near.Contains("No ore"), "a core through ore shows it", near);
            Check(!near.Contains("rock-"), "rock names are translated");
            Check(none.StartsWith("Core of 1"), "a short core", none);
            var hal = Join("Hal");
            system.Drill(hal.Player, top, 40);
            Check(hal.Heard().StartsWith("Core of"), "the drill reports to its user");
        }

        void Signs()
        {
            var ba = sapi.World.BlockAccessor;
            int signs = 0, right = 0, loose = 0;
            string sample = "";
            var ivy = Join("Ivy");
            int x0 = (centre.X / Cs - Radius) * Cs + 32, size = (2 * Radius - 1) * Cs, z0 = (centre.Z / Cs - Radius) * Cs + 32;
            var kinds = new Dictionary<string, int>();
            for (int x = x0; x < x0 + size; x++)
                for (int z = z0; z < z0 + size; z++)
                {
                    int top = ba.GetRainMapHeightAt(x, z);
                    for (int y = top; y <= top + 1; y++)
                    {
                        var pos = new BlockPos(x, y, z, 0);
                        var b = ba.GetBlock(pos);
                        if (!ItemTouchstone.CanTest(b)) continue;
                        if (b.Code.Domain != "geologyprospecting") { loose++; continue; }
                        signs++;
                        kinds[b.Code.Path] = kinds.TryGetValue(b.Code.Path, out int k) ? k + 1 : 1;
                        system.Streak(ivy.Player, pos, b);
                        string text = ivy.Heard();
                        if (text.Contains("shows nothing")) continue;
                        right++;
                        sample = text;
                    }
                }
            Check(signs > 0 && right >= signs * 0.9, "surface signs stand over real ore", right + " of " + signs + ", " + sample + " (" + string.Join(", ", kinds.Select(k => k.Key + " " + k.Value)) + "; " + loose + " loose ores)");
        }

        void River()
        {
            var tree = new TreeAttribute();
            tree.SetInt("x", centre.X); tree.SetInt("z", centre.Z); tree.SetInt("radius", 256);
            sapi.Event.PushEvent("riverpanning:upstreamores", tree);
            var ores = tree["ores"] as ITreeAttribute;
            var list = ores?.Select(o => o.Key + " " + ((FloatAttribute)o.Value).value.ToString("0.00")).ToList();
            Check(ores != null && ores.All(o => ((FloatAttribute)o.Value).value is > 0 and <= 1), "river panning gets an answer", list == null ? "none" : string.Join(", ", list));
        }

        void Reload()
        {
            var anna = Join("Anna"); var ben = Join("Ben"); var cleo = Join("Cleo");
            anna.InGroup(7); ben.InGroup(7);
            Check(system.Store.All.Count > 20, "surveys are saved", system.Store.All.Count.ToString());
            Check(system.Store.All.Any(s => s.AuthorName == "Anna" && system.Store.CanSee(ben.Player, s)), "a group still shares them");
            Check(!system.Store.All.Any(s => s.AuthorName == "Anna" && system.Store.CanSee(cleo.Player, s)), "a stranger still can't see them");
            var report = system.WriteReport(anna.Player, system.Store.All.First(s => s.AuthorName == "Anna").Position.AsBlockPos);
            Check(report != null, "old readings can go into a report", anna.Heard());
        }
    }
}

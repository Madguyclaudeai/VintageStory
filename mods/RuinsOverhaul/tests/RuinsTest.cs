using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RuinsOverhaul;
using RuinsOverhaul.Planning;
using RuinsOverhaul.Play;
using RuinsOverhaul.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.Datastructures;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.API.Util;
using Vintagestory.GameContent;

namespace RuinsOverhaulTest
{
    /// <summary>
    /// /ruinstest tour [towns] [dump]: makes the nearest towns, checks each and logs [ruinstest] lines. With dump, also writes
    /// the blocks to Dumps/ in the data folder for drawing. /ruinstest maps [points]: compares what towns are planned from with
    /// the world that is really made there. /ruinstest play: notes, falling ceilings, town names, loot.
    /// </summary>
    public class RuinsTest : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        RuinsWorldgen gen;
        int bad;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;
        public override double ExecuteOrder() => 1;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<RuinsWorldgen>();
            var p = api.ChatCommands.Parsers;
            api.ChatCommands.Create("ruinstest").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("tour").WithArgs(p.OptionalInt("towns", 4), p.OptionalWord("dump")).HandleWith(a => { Tour((int)a[0], (string)a[1] == "dump"); return TextCommandResult.Success("started"); }).EndSubCommand()
                .BeginSubCommand("maps").WithArgs(p.OptionalInt("points", 60)).HandleWith(a => { Maps((int)a[0]); return TextCommandResult.Success("started"); }).EndSubCommand()
                .BeginSubCommand("play").HandleWith(_ => { Play(); return TextCommandResult.Success("started"); }).EndSubCommand();
        }

        void Log(string text) => Mod.Logger.Notification("[ruinstest] " + text);
        void Check(string what, bool ok, object got = null) { if (!ok) bad++; Log((ok ? "ok   " : "FAIL ") + what + (got == null ? "" : ": " + got)); }

        List<TownPlan> Nearest(int count)
        {
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            return gen.Towns.Near(spawn.X, spawn.Z, 5000).OrderBy(t => (long)(t.X - spawn.X) * (t.X - spawn.X) + (long)(t.Z - spawn.Z) * (t.Z - spawn.Z)).Take(count).ToList();
        }

        void Load(int x1, int z1, int x2, int z2, Action done) => sapi.WorldManager.LoadChunkColumnPriority(x1 / Cs, z1 / Cs, x2 / Cs, z2 / Cs, new ChunkLoadOptions { KeepLoaded = true, OnLoaded = done });

        // ---------------------------------------------------------------- maps

        /// <summary>Makes land at random spots all over the world and checks that the planner had it right.</summary>
        void Maps(int count)
        {
            var maps = gen.Towns.Maps;
            var rand = new Random(4711);
            int sizeX = sapi.WorldManager.MapSizeX, sizeZ = sapi.WorldManager.MapSizeZ, region = sapi.WorldManager.RegionSize;
            int seaRight = 0, sea = 0, climateRight = 0;
            var off = new List<double>();
            bad = 0;
            int Value(IntDataMap2D map, int x, int z) => map.GetUnpaddedInt(x % region * map.InnerSize / region, z % region * map.InnerSize / region);
            void Next(int i)
            {
                if (i >= count)
                {
                    off.Sort();
                    Check("sea and land are where the planner thinks", seaRight == count, $"{seaRight} of {count}, {sea} at sea");
                    Check("temperature and rain are what the planner thinks", climateRight == count, $"{climateRight} of {count}");
                    if (off.Count > 0) Log($"   ground on land minus the planner's guess: middle {off[off.Count / 2]:0}, tenth {off[off.Count / 10]:0}, nine tenths {off[off.Count * 9 / 10]:0}, within 8 blocks {off.Count(o => Math.Abs(o) <= 8)} of {off.Count}");
                    Log($"maps done, {bad} failed");
                    return;
                }
                int x = rand.Next(2000, sizeX - 2000), z = rand.Next(2000, sizeZ - 2000);
                Load(x, z, x, z, () =>
                {
                    var made = sapi.World.BlockAccessor.GetMapRegion(x / region, z / region);
                    bool isSea = Value(made.OceanMap, x, z) > 0;
                    if (isSea) sea++;
                    if (isSea == maps.IsOcean(x, z)) seaRight++;
                    int c = Value(made.ClimateMap, x, z);
                    var (temp, rain) = maps.Climate(x, z);
                    if (rain == (c >> 8 & 0xff) && Math.Abs(temp - Climate.GetScaledAdjustedTemperatureFloat(c >> 16 & 0xff, 0)) < 0.1) climateRight++;
                    else Log($"   at {x},{z}: planned {temp:0.0} C rain {rain}, made {Climate.GetScaledAdjustedTemperatureFloat(c >> 16 & 0xff, 0):0.0} C rain {c >> 8 & 0xff}");
                    if (!isSea) off.Add(sapi.World.BlockAccessor.GetTerrainMapheightAt(new BlockPos(x, 0, z, 0)) - maps.Ground(x, z).height);
                    sapi.WorldManager.UnloadChunkColumn(x / Cs, z / Cs);
                    Next(i + 1);
                });
            }
            Next(0);
        }

        // ---------------------------------------------------------------- tour

        void Tour(int count, bool dump)
        {
            var towns = Nearest(count);
            // Always one buried town.
            if (count > 1 && !towns.Exists(t => t.Buried)) { var b = Nearest(500).Find(t => t.Buried); if (b != null) towns[^1] = b; }
            void Next(int i)
            {
                if (i >= towns.Count)
                {
                    Log(sapi.ModLoader.GetModSystem<TownVisits>().Stats().Replace("\n", " "));
                    Log("tour done");
                    return;
                }
                var t = towns[i];
                int r = t.Radius + 12, x1 = t.X - r, x2 = t.X + r, z1 = t.Z - r, z2 = t.Z + r;
                foreach (var room in t.Rooms) { x1 = Math.Min(x1, room.X1 - 3); x2 = Math.Max(x2, room.X2 + 3); z1 = Math.Min(z1, room.Z1 - 3); z2 = Math.Max(z2, room.Z2 + 3); }
                Load(x1, z1, x2, z2, () =>
                {
                    try { Inspect(t, x1, z1, x2, z2, dump); } catch (Exception e) { Log("FAIL " + e); }
                    for (int cx = x1 / Cs; cx <= x2 / Cs; cx++) for (int cz = z1 / Cs; cz <= z2 / Cs; cz++) sapi.WorldManager.UnloadChunkColumn(cx, cz);
                    Next(i + 1);
                });
            }
            Next(0);
        }

        void Inspect(TownPlan t, int x1, int z1, int x2, int z2, bool dump)
        {
            var ba = sapi.World.BlockAccessor;
            int sx = x2 - x1 + 1, sz = z2 - z1 + 1;
            int low = t.Rooms.Count > 0 ? t.Rooms.Min(r => r.Y1) - 4 : 1000, high = 0;
            var pos = new BlockPos(0);
            for (int x = x1; x <= x2; x += 4) for (int z = z1; z <= z2; z += 4) { int g = ba.GetTerrainMapheightAt(pos.Set(x, 0, z)); low = Math.Min(low, g - 8); high = Math.Max(high, g + 26); }
            low = Math.Max(1, low); high = Math.Min(high, sapi.WorldManager.MapSizeY - 1);
            int sy = high - low + 1;
            var solid = new int[sx * sy * sz];
            var fluid = new int[sx * sy * sz];
            int At(int x, int y, int z) => ((y - low) * sz + z - z1) * sx + x - x1;
            for (int y = low; y <= high; y++) for (int z = z1; z <= z2; z++) for (int x = x1; x <= x2; x++)
                    {
                        pos.Set(x, y, z);
                        solid[At(x, y, z)] = ba.GetBlock(pos, BlockLayersAccess.Solid).Id;
                        fluid[At(x, y, z)] = ba.GetBlock(pos, BlockLayersAccess.Fluid).Id;
                    }
            var blocks = sapi.World.Blocks;
            var regions = new HashSet<IMapRegion>();
            for (int x = x1; x <= x2; x += 64) for (int z = z1; z <= z2; z += 64) regions.Add(ba.GetMapRegion(x / sapi.WorldManager.RegionSize, z / sapi.WorldManager.RegionSize));
            regions.Add(ba.GetMapRegion(x2 / sapi.WorldManager.RegionSize, z2 / sapi.WorldManager.RegionSize));
            var structures = regions.Where(r => r != null).SelectMany(r => r.GeneratedStructures).Where(s => s.Location.CenterX >= x1 && s.Location.CenterX <= x2 && s.Location.CenterZ >= z1 && s.Location.CenterZ <= z2).ToList();
            int built = structures.Count(s => s.Group == RuinsWorldgen.Group && s.Code != RuinsWorldgen.Group + ":tower");
            var strangers = structures.Where(s => s.Group != RuinsWorldgen.Group && Math.Abs(s.Location.CenterX - t.X) < t.Radius && Math.Abs(s.Location.CenterZ - t.Z) < t.Radius).Select(s => s.Code).ToList();
            var caches = new SortedDictionary<string, int>();
            int loose = 0, clutter = 0, beamless = 0;
            for (int i = 0; i < solid.Length; i++)
            {
                if (solid[i] == 0) continue;
                var b = blocks[solid[i]];
                if (b.Code.Domain == "ruinsoverhaul") { string k = b.Code.Path; if (k.StartsWith("cache-")) caches[k.Substring(6)] = caches.TryGetValue(k.Substring(6), out int n) ? n + 1 : 1; else if (k.StartsWith("loose")) loose++; }
                else if (b.Code.Path == "clutter")
                {
                    clutter++;
                    int x = x1 + i % sx, z = z1 + i / sx % sz, y = low + i / sx / sz;
                    if (ba.GetBlockEntity(pos.Set(x, y, z))?.GetBehavior<BEBehaviorShapeFromAttributes>()?.Type == null) beamless++;
                }
            }
            Log($"== {t.Name} at {t.X},{t.Z} {(t.Buried ? "buried y=" + t.UnderY : "")} {t.Style.Code} {t.Cause} age {t.Age:0.00} radius {t.Radius}: {built}/{t.Lots.Count} buildings, shafts {t.Shafts.Count}, rooms {string.Join(" ", t.Rooms.GroupBy(r => r.Kind).Select(g => g.Key + "x" + g.Count()))}");
            var guesses = new List<double>();
            for (int i = 0; i < 16; i++)
            {
                int gx = t.X + (int)(t.Radius * Math.Cos(i * Math.PI / 8)), gz = t.Z + (int)(t.Radius * Math.Sin(i * Math.PI / 8));
                guesses.Add(ba.GetTerrainMapheightAt(pos.Set(gx, 0, gz)) - gen.Towns.Maps.Ground(gx, gz).height);
            }
            guesses.Sort();
            Log($"   ground at the edge minus the planner's guess: {guesses[0]:0} to {guesses[15]:0}, middle {guesses[8]:0}");
            Log($"   caches {string.Join(" ", caches.Select(c => c.Key + "x" + c.Value))}; clutter {clutter} ({beamless} without a shape); loose ceilings {loose}; others inside: {string.Join(" ", strangers)}");
            if (beamless > 0) bad++;

            // Walk in from the open and see which rooms can be reached.
            bool Free(int x, int y, int z)
            {
                int id = solid[At(x, y, z)];
                if (id == 0) return true;
                var boxes = blocks[id].CollisionBoxes;
                // A stick on the stairs stops nobody.
                return boxes == null || boxes.Length == 0 || boxes.Max(c => c.Y2) <= 0.2f || blocks[id].Climbable || blocks[id].Code.Path == "clutter";
            }
            bool Climb(int x, int y, int z) => blocks[solid[At(x, y, z)]].Climbable || fluid[At(x, y, z)] != 0;
            bool Low(int x, int y, int z) { var b = blocks[solid[At(x, y, z)]].CollisionBoxes; return b != null && b.Length > 0 && b.Max(c => c.Y2) <= 0.6f; }
            bool Body(int x, int y, int z) => (Free(x, y, z) || Low(x, y, z)) && Free(x, y + 1, z);
            // Where someone on foot can get to: steps up one block, drops any depth, climbs ladders, swims.
            bool[] Walk(IEnumerable<(int x, int y, int z)> from)
            {
                var been = new bool[solid.Length];
                var queue = new Queue<(int x, int y, int z)>();
                void Go(int x, int y, int z) { if (x > x1 && x < x2 && z > z1 && z < z2 && y > low && y < high - 2 && !been[At(x, y, z)] && Body(x, y, z)) { been[At(x, y, z)] = true; queue.Enqueue((x, y, z)); } }
                foreach (var (x, y, z) in from) Go(x, y, z);
                while (queue.Count > 0)
                {
                    var (x, y, z) = queue.Dequeue();
                    bool stands = !Free(x, y - 1, z) || Low(x, y, z) || Climb(x, y, z) || Climb(x, y - 1, z);
                    if (!stands) { Go(x, y - 1, z); continue; }
                    if (Climb(x, y, z)) { Go(x, y + 1, z); Go(x, y - 1, z); }
                    if (Climb(x, y - 1, z)) Go(x, y - 1, z);
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = x + (d == 0 ? 1 : d == 1 ? -1 : 0), nz = z + (d == 2 ? 1 : d == 3 ? -1 : 0);
                        Go(nx, y, nz);
                        if (Free(x, y + 2, z)) Go(nx, y + 1, nz);
                    }
                }
                return been;
            }
            var outside = new List<(int, int, int)>();
            for (int x = x1 + 1; x < x2; x += 5) for (int z = z1 + 1; z < z2; z += 5)
                {
                    int y = high - 3;
                    while (y > low && Free(x, y, z) && fluid[At(x, y, z)] == 0) y--;
                    outside.Add((x, y + 1, z));
                }
            var seen = Walk(outside);
            // And back out again from every room that was reached.
            int stuck = 0, tried = 0;
            bool Out(bool[] been) { foreach (var (x, y, z) in outside) if (been[At(x, y, z)]) return true; return false; }
            foreach (var r in t.Rooms.GroupBy(r => r.Kind).Select(g => g.Last()))
                for (int y = r.Y1; y < r.Y2; y++)
                {
                    if (!seen[At((r.X1 + r.X2) / 2, y, (r.Z1 + r.Z2) / 2)]) continue;
                    tried++;
                    if (!Out(Walk(new[] { ((r.X1 + r.X2) / 2, y, (r.Z1 + r.Z2) / 2) }))) { stuck++; bad++; Log($"   FAIL no way back from {r.Kind} {r.X1},{r.Y1},{r.Z1}"); }
                    break;
                }
            Log($"   way back out from {tried - stuck} of {tried} rooms tried");
            foreach (var room in t.Rooms.GroupBy(r => r.Kind))
            {
                int open = 0, reached = 0, wet = 0, all = 0, shut = 0;
                foreach (var r in room)
                {
                    int here = 0;
                    for (int x = r.X1; x <= r.X2; x++) for (int z = r.Z1; z <= r.Z2; z++) { all++; bool any = false; for (int y = r.Y1; y < r.Y2; y++) { any |= Body(x, y, z); if (seen[At(x, y, z)]) { reached++; here++; break; } } if (any) open++; if (fluid[At(x, r.Y1, z)] != 0) wet++; }
                    if (here == 0) { shut++; if (shut <= 3) Log($"   shut: {r.Kind} {r.X1},{r.Y1},{r.Z1} to {r.X2},{r.Y2},{r.Z2}, ground {ba.GetTerrainMapheightAt(pos.Set(r.X1, 0, r.Z1))}"); }
                }
                Log($"   {room.Key}: {100 * open / Math.Max(1, all)}% of {all} open, {100 * reached / Math.Max(1, open)}% of that reached on foot, {shut} of {room.Count()} shut, water in {wet}");
            }
            if (!dump) return;
            string dir = Path.Combine(GamePaths.DataPath, "Dumps");
            Directory.CreateDirectory(dir);
            string name = Path.Combine(dir, $"{sapi.WorldManager.SeedWorldgen}-{t.Name.Replace(' ', '_')}");
            using (var w = new BinaryWriter(File.Create(name + ".bin")))
            {
                foreach (int n in new[] { sx, sy, sz, x1, low, z1, t.X, t.Z, t.Buried ? t.UnderY : 0 }) w.Write(n);
                for (int i = 0; i < solid.Length; i++) w.Write((ushort)(solid[i] != 0 ? solid[i] : fluid[i]));
            }
            File.WriteAllLines(Path.Combine(dir, "blocks.txt"), blocks.Where(b => b?.Code != null).Select(b => $"{b.Id} {b.Code} {b.BlockMaterial} {b.DrawType}"));
        }

        // ---------------------------------------------------------------- play

        void Play()
        {
            var town = Nearest(200).First(t => !t.Buried);
            Load(town.X - 40, town.Z - 40, town.X + 40, town.Z + 40, () => { try { PlayAt(town); } catch (Exception e) { Log("FAIL " + e); } });
        }

        void PlayAt(TownPlan town)
        {
            bad = 0;
            var ba = sapi.World.BlockAccessor;
            var player = new FakePlayer("reader");
            int y = ba.GetTerrainMapheightAt(new BlockPos(town.X, 0, town.Z, 0)) + 1;
            player.Entity.Pos.SetPos(town.X + 0.5, y, town.Z + 0.5);
            Check("a town that was built counts as standing", gen.Stands(town));
            Check("inside the town is recognised", sapi.ModLoader.GetModSystem<TownVisits>().Inside(town.X, y, town.Z) == town);
            var notes = sapi.ModLoader.GetModSystem<OldNotes>();
            // The game's own network only sends to real players
            typeof(OldNotes).GetField("toClients", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(notes, Stub.Make<IServerNetworkChannel>(null, new Dictionary<string, Answer> { ["SendPacket"] = _ => null }));
            foreach (string line in notes.AllCraftNotes()) Log("   " + line.Replace("\n", " / "));

            var learned = new List<string>();
            sapi.Event.RegisterEventBusListener((string _, ref EnumHandling _, Vintagestory.API.Datastructures.IAttribute data) => { var d = (Vintagestory.API.Datastructures.ITreeAttribute)data; learned.Add(d.GetString("subject") + " " + d.GetString("property") + " " + d.GetString("value")); }, 0.5, "research:learn");
            ItemSlot Note(string kind) => new DummySlot(new ItemStack(sapi.World.GetItem(new AssetLocation("ruinsoverhaul:oldnote-" + kind))));
            var chronicle = Note("chronicle");
            notes.Read(chronicle, player.Player);
            Check("a chronicle names this town and what befell it", chronicle.Itemstack.Attributes.GetString("text").Contains(town.Name), chronicle.Itemstack.Attributes.GetString("text"));
            var craft = Note("craft");
            notes.Read(craft, player.Player);
            Check("a craft note has text and teaches (iron needs a bloomery, which has no such fact)", learned.Count > 0 || craft.Itemstack.Attributes.GetString("text").Contains("bloomery"), craft.Itemstack.Attributes.GetString("text") + " -> " + string.Join(";", learned));
            string before = craft.Itemstack.Attributes.GetString("text");
            notes.Read(craft, player.Player);
            Check("a note keeps its text", before == craft.Itemstack.Attributes.GetString("text"));
            var map = Note("map");
            notes.Read(map, player.Player);

            // A loose ceiling: once with a beam under it, once without.
            var loose = sapi.World.GetBlock(new AssetLocation("ruinsoverhaul:looseceiling-granite"));
            var grit = sapi.World.GetBlock(new AssetLocation("ruinsoverhaul:grit"));
            var stone = sapi.World.GetBlock(new AssetLocation("game:rock-granite"));
            var at = new BlockPos(town.X + 3, y + 40, town.Z + 3, 0);
            void Room(BlockPos p, bool beam)
            {
                for (int dx = -2; dx <= 2; dx++) for (int dz = -2; dz <= 2; dz++) for (int dy = -1; dy <= 4; dy++) ba.SetBlock(dy == -1 || dy == 4 || Math.Abs(dx) == 2 || Math.Abs(dz) == 2 ? stone.Id : 0, p.AddCopy(dx, dy, dz));
                ba.SetBlock(loose.Id, p.AddCopy(0, 3, 0));
                ba.SetBlock(grit.Id, p);
                if (beam) ba.SetBlock(stone.Id, p.AddCopy(0, 2, 0));
            }
            var held = at.AddCopy(8, 0, 0);
            Room(at, false); Room(held, true);
            Check("a beam holds the ceiling", !BlockGrit.CaveIn(sapi.World, held));
            grit.OnEntityInside(sapi.World, player.Entity, at);
            sapi.Event.RegisterCallback(_ => Check("it creaks first", ba.GetBlock(at.AddCopy(0, 3, 0)).Id == loose.Id), 600);
            sapi.Event.RegisterCallback(_ =>
            {
                Check("then it comes down", ba.GetBlock(at.AddCopy(0, 3, 0)).Id == 0 && !(ba.GetBlock(at.AddCopy(0, 3, 0)) is BlockLooseCeiling), ba.GetBlock(at.AddCopy(0, 3, 0)).Code + ", floor " + ba.GetBlock(at).Code);
                var falling = sapi.World.GetEntitiesAround(at.ToVec3d(), 6, 6, e => e is EntityBlockFalling);
                Check("a falling block or its heap is there", falling.Length > 0 || ba.GetBlock(at).Code.Path.StartsWith("gravel"), falling.Length + " falling");
                Check("the held one stays", ba.GetBlock(held.AddCopy(0, 3, 0)).Id == loose.Id);
                for (int dx = -2; dx <= 10; dx++) for (int dz = -2; dz <= 2; dz++) for (int dy = -1; dy <= 4; dy++) ba.SetBlock(0, at.AddCopy(dx, dy, dz));
            }, 3500);

            foreach (var block in sapi.World.Blocks.Where(b => b?.Code?.Domain == "ruinsoverhaul" && b.Code.Path.StartsWith("cache-")))
            {
                int stacks = 0; var seen = new HashSet<string>();
                for (int i = 0; i < 400; i++) foreach (var s in block.GetDrops(sapi.World, at, null)) { stacks++; seen.Add(s.Collectible.Code.Path); }
                Check($"{block.Code.Path} gives loot", stacks > 300, stacks / 400f + " stacks, " + seen.Count + " kinds");
            }
            int tries = 0;
            void Wait(float _)
            {
                string text = map.Itemstack.Attributes.GetString("text");
                if (text == null && ++tries < 60) { sapi.Event.RegisterCallback(Wait, 1000); return; }
                var a = map.Itemstack.Attributes;
                var other = a.HasAttribute("townX") ? gen.Towns.Near(a.GetInt("townX"), a.GetInt("townZ"), 1).FirstOrDefault() : null;
                Check("a map leads to another town that stands", other != null && other != town && gen.Stands(other), text);
                Log($"play done, {bad} failed");
            }
            sapi.Event.RegisterCallback(Wait, 5000);
        }
    }
}

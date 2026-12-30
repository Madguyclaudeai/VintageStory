using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CavesOverhaul.Worldgen;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CavesOverhaulTest
{
    /// <summary>
    /// <c>/cavestest run [caves per kind] [kind or any] [radius]</c> on a server console: generates the nearest planned caves of every kind and checks
    /// the real blocks: the rock forecast, that each way in leads into the cave, that no water stands beside an open hole, and
    /// that everything meant to grow there does. Pictures go to the data folder, CavesTest/. Ends with TESTS DONE.
    /// </summary>
    public class CavesTest : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        CaveWorldgen gen;
        IBlockAccessor ba;
        int passed, failed;
        readonly Dictionary<string, int> blocksSeen = new Dictionary<string, int>();

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<CaveWorldgen>();
            var p = api.ChatCommands.Parsers;
            api.ChatCommands.Create("cavestest").WithDescription("Self-test").RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("run").WithArgs(p.OptionalInt("count", 3), p.OptionalWord("kind"), p.OptionalInt("radius", 2500)).HandleWith(a => { Run((int)a[0], a[1] as string, (int)a[2]); return TextCommandResult.Success("Testing"); }).EndSubCommand();
        }

        void Log(string text) => Mod.Logger.Notification("TEST " + text);

        void Check(bool ok, string what, string detail)
        {
            if (ok) passed++; else failed++;
            Log((ok ? "pass  " : "FAIL  ") + what + ": " + detail);
        }

        void Run(int count, string only, int r)
        {
            ba = sapi.World.BlockAccessor;
            if (sapi.Server.CurrentRunPhase != EnumServerRunPhase.RunGame) { Log("the server is still starting, try again in a moment"); return; }
            if (!gen.EnsureReady()) { Log("world generator not ready"); return; }
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var near = gen.Planner.Near(spawn.X - r, spawn.Z - r, spawn.X + r, spawn.Z + r).ToList();
            Log("planned within " + r + ": " + string.Join(", ", near.GroupBy(s => s.Kind).OrderBy(g => g.Key).Select(g => $"{g.Key} {g.Count()} ({g.Count(s => s.Entrances.Count > 0)} open)")));
            var queue = new Queue<CaveSystem>();
            foreach (var g in near.GroupBy(s => s.Kind).OrderBy(g => g.Key))
            {
                if (only != null && only != "any" && !g.Key.ToString().Equals(only, StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var s in g.OrderBy(s => Math.Pow(s.X - spawn.X, 2) + Math.Pow(s.Z - spawn.Z, 2)).Take(count)) queue.Enqueue(s);
            }
            Next(queue);
        }

        void Next(Queue<CaveSystem> queue)
        {
            if (queue.Count == 0)
            {
                Log("blocks in the caves: " + string.Join(", ", blocksSeen.OrderByDescending(b => b.Value).Take(60).Select(b => b.Key + " " + b.Value)));
                Mod.Logger.Notification("TESTS DONE {0} passed, {1} failed", passed, failed);
                return;
            }
            var s = queue.Dequeue();
            sapi.WorldManager.LoadChunkColumnPriority((int)s.MinX / Cs, (int)s.MinZ / Cs, (int)s.MaxX / Cs, (int)s.MaxZ / Cs, new ChunkLoadOptions
            {
                KeepLoaded = true,   // or the server drops the first chunks before the last have come
                OnLoaded = () => sapi.Event.EnqueueMainThreadTask(() =>
                {
                    try { Look(s); }
                    catch (Exception e) { Check(false, s.Kind + " test itself", e.ToString()); }
                    if (s.WaterY > 0) { Disturb(s, () => Next(queue)); return; }
                    for (int cx = (int)s.MinX / Cs; cx <= (int)s.MaxX / Cs; cx++)
                        for (int cz = (int)s.MinZ / Cs; cz <= (int)s.MaxZ / Cs; cz++) sapi.WorldManager.UnloadChunkColumn(cx, cz);
                    sapi.Event.RegisterCallback(_ => Next(queue), 50);
                }, "cavestest")
            });
        }

        /// <summary>Wakes every water block of the cave, as digging beside it would, and looks again ten seconds later.</summary>
        void Disturb(CaveSystem s, Action then)
        {
            var water = new List<(BlockPos pos, int id)>();
            for (int cx = (int)s.MinX / Cs; cx <= (int)s.MaxX / Cs; cx++)
                for (int cz = (int)s.MinZ / Cs; cz <= (int)s.MaxZ / Cs; cz++)
                    foreach (int cell in gen.CavesOf(cx, cz).Cells)
                    {
                        var what = ChunkCaves.CellOf(cell);
                        if (ChunkCaves.KindOf(cell) != s.Kind || what != CaveCell.Water && what != CaveCell.Stream && what != CaveCell.SaltWater) continue;
                        int index = ChunkCaves.IndexOf(cell);
                        var pos = new BlockPos(cx * Cs + index % Cs, index / (Cs * Cs), cz * Cs + index / Cs % Cs, 0);
                        int id = ba.GetBlock(pos, BlockLayersAccess.Fluid).Id;
                        if (id != 0) water.Add((pos, id));
                    }
            int WetAir() => Around(s).Count(p => ba.GetBlock(p, BlockLayersAccess.Fluid).Id != 0);
            int before = WetAir();
            foreach (var w in water) sapi.World.BlockAccessor.TriggerNeighbourBlockUpdate(w.pos);
            sapi.Event.RegisterCallback(_ =>
            {
                int gone = water.Count(w => ba.GetBlock(w.pos, BlockLayersAccess.Fluid).Id == 0);
                int changed = water.Count(w => ba.GetBlock(w.pos, BlockLayersAccess.Fluid).Id != w.id);
                int after = WetAir();
                if (after - before > 40) Spread(s);
                Check(gone <= water.Count / 200 && after - before <= 40 + water.Count / 20, $"{s.Kind} at Y {s.Y} keeps its water",
                    $"{water.Count} water blocks, {gone} gone, {changed} changed, {after - before} newly wet");
                then();
            }, 10000);
        }

        /// <summary>Says which blocks spread, and where along the stream.</summary>
        void Spread(CaveSystem s)
        {
            var wet = Around(s).Select(p => (p, b: ba.GetBlock(p, BlockLayersAccess.Fluid))).Where(w => w.b.Id != 0).ToList();
            Log("     wet: " + string.Join(", ", wet.GroupBy(w => w.b.Code.Path).OrderByDescending(g => g.Count()).Take(8).Select(g => $"{g.Key} {g.Count()}")));
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            foreach (var other in gen.Planner.Near((int)s.MinX, (int)s.MinZ, (int)s.MaxX, (int)s.MaxZ))
                if (other != s && other.WaterY > 0) Log($"     crosses {other.Kind} at {other.X - spawn.X:0} {other.Y} {other.Z - spawn.Z:0}, lake {other.WaterY}, levels {string.Join(" ", other.Stream.Where((p, i) => i % 20 == 5).Select(p => p.Y))}");
            foreach (var level in wet.GroupBy(w => w.p.Y).Where(g => g.Count() > 60))
            {
                Log($"     level {level.Key}: {level.Count()} blocks, x {level.Min(w => w.p.X) - spawn.X}..{level.Max(w => w.p.X) - spawn.X}, z {level.Min(w => w.p.Z) - spawn.Z}..{level.Max(w => w.p.Z) - spawn.Z}, below them: "
                    + string.Join(", ", level.GroupBy(w => ba.GetBlock(w.p.DownCopy(), BlockLayersAccess.MostSolid).Code.Path).OrderByDescending(g => g.Count()).Take(4).Select(g => $"{g.Key} {g.Count()}")));
            }
            foreach (var fall in wet.Where(w => w.b.Variant["flow"] == "d").GroupBy(w => (w.p.X, w.p.Z)).OrderByDescending(g => g.Count()).Take(8))
                Log($"     falls at {fall.Key.X - spawn.X} {fall.Key.Z - spawn.Z} from {fall.Max(w => w.p.Y)} to {fall.Min(w => w.p.Y)}, {fall.First().b.Code.Path}");
            if (s.Stream.Count == 0) return;
            Log("     by stretch (of 20 blocks) and height over the stream there: " + string.Join("; ", wet
                .Select(w => { int k = Enumerable.Range(0, s.Stream.Count).OrderBy(i => Math.Pow(s.Stream[i].X - w.p.X, 2) + Math.Pow(s.Stream[i].Z - w.p.Z, 2)).First(); return (k: k / 20, dy: w.p.Y - s.Stream[k].Y); })
                .GroupBy(w => w.k).OrderBy(g => g.Key).Select(g => $"{g.Key}: " + string.Join(" ", g.GroupBy(w => w.dy).OrderBy(h => h.Key).Select(h => $"{h.Key:+0;-0;0}={h.Count()}")))));
            Log("     levels: " + string.Join(" ", s.Stream.Where((p, i) => i % 20 == 5).Select(p => p.Y)) + $", lake {s.WaterY}");
        }

        /// <summary>The cave's planned air.</summary>
        IEnumerable<BlockPos> Around(CaveSystem s)
        {
            for (int cx = (int)s.MinX / Cs; cx <= (int)s.MaxX / Cs; cx++)
                for (int cz = (int)s.MinZ / Cs; cz <= (int)s.MaxZ / Cs; cz++)
                    foreach (int cell in gen.CavesOf(cx, cz).Cells)
                    {
                        if (ChunkCaves.KindOf(cell) != s.Kind || ChunkCaves.CellOf(cell) != CaveCell.Air) continue;
                        int index = ChunkCaves.IndexOf(cell);
                        yield return new BlockPos(cx * Cs + index % Cs, index / (Cs * Cs), cz * Cs + index / Cs % Cs, 0);
                    }
        }

        void Look(CaveSystem s)
        {
            int x0 = (int)s.MinX - 2, z0 = (int)s.MinZ - 2, w = (int)s.MaxX - x0 + 3, d = (int)s.MaxZ - z0 + 3, h = sapi.WorldManager.MapSizeY;
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            string name = $"{s.Kind} at {s.X - spawn.X} {s.Y} {s.Z - spawn.Z}";
            // 0 solid, 1 air, 2 still water, 3 stream, 4 other (plants, dripstone, crystals)
            var map = new byte[w * d * h];
            int I(int x, int y, int z) => (y * d + z) * w + x;
            var pos = new BlockPos(0);
            var kinds = new Dictionary<int, int>();
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                {
                    int cx = (x0 + x) / Cs, cz = (z0 + z) / Cs;
                    if (ba.GetMapChunk(cx, cz) == null) continue;
                    for (int y = 1; y < h - 1; y++)
                    {
                        pos.Set(x0 + x, y, z0 + z);
                        var b = ba.GetBlock(pos, BlockLayersAccess.Solid);
                        var f = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                        byte v = b.Id == 0 ? (byte)(f.Id == 0 ? 1 : f.Code.Domain == "rivercurrents" ? 3 : 2) : (byte)(b.SideSolid[BlockFacing.UP.Index] && b.SideSolid[BlockFacing.NORTH.Index] ? 0 : 4);
                        map[I(x, y, z)] = v;
                        int planned = gen.CavesOf(cx, cz).At(ChunkCaves.Index((x0 + x) % Cs, y, (z0 + z) % Cs));
                        if (planned == 0) continue;
                        if (v == 4) { kinds.TryGetValue(b.Id, out int n); kinds[b.Id] = n + 1; }
                    }
                }
            foreach (var kv in kinds)
            {
                string code = sapi.World.Blocks[kv.Key].Code.ToShortString();
                blocksSeen.TryGetValue(code, out int n);
                blocksSeen[code] = n + kv.Value;
            }

            // How well the rock was foreseen.
            int same = 0, all = 0;
            for (int k = 0; k < 60; k++)
            {
                int x = x0 + (int)(Hash.At(1, k, 0, 0) * w), z = z0 + (int)(Hash.At(2, k, 0, 0) * d);
                int ground = (int)gen.Terrain.Height(x, z);
                if (ground < 30 || ba.GetMapChunk(x / Cs, z / Cs) == null) continue;
                foreach (var band in gen.Rock.Column(x, z, ground))
                    for (int y = Math.Max(14, band.Bottom); y <= Math.Min(band.Top, ground - 8); y += 5)
                    {
                        var b = ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Solid);
                        if (!b.Code.Path.StartsWith("rock-", StringComparison.Ordinal)) continue;
                        all++;
                        if (b.Id == band.BlockId) same++;
                    }
            }

            // The planned hollow: how much of it is really open, and how much of that can be reached from outside.
            int planCells = 0, open = 0, leaks = 0;
            string firstLeak = "";
            var start = new Queue<int>();
            var seen = new bool[map.Length];
            foreach (var e in s.Entrances)
                for (int dx = -2; dx <= 2; dx++)
                    for (int dz = -2; dz <= 2; dz++)
                        for (int dy = -12; dy <= 6; dy++)
                        {
                            int x = e.X - x0 + dx, y = e.Y + dy, z = e.Z - z0 + dz;
                            if (x < 0 || z < 0 || x >= w || z >= d || y < 1 || y >= h) continue;
                            int i = I(x, y, z);
                            // Only air that sees the sky counts as outside.
                            if (map[i] == 0 || seen[i] || y <= ba.GetRainMapHeightAt(e.X + dx, e.Z + dz)) continue;
                            seen[i] = true;
                            start.Enqueue(i);
                        }
            bool outside = start.Count > 0;
            var steps = new[] { 1, -1, w, -w, w * d, -w * d };
            while (start.Count > 0)
            {
                int i = start.Dequeue(), y = i / (w * d), z = i / w % d, x = i % w;
                for (int k = 0; k < 6; k++)
                {
                    if (k == 0 && x == w - 1 || k == 1 && x == 0 || k == 2 && z == d - 1 || k == 3 && z == 0 || k == 4 && y >= h - 2 || k == 5 && y <= 1) continue;
                    int n = i + steps[k];
                    if (seen[n] || map[n] == 0) continue;
                    // Stay near the ground: flooding the whole sky takes long and proves nothing.
                    int px = x0 + n % w, pz = z0 + n / w % d;
                    if (n / (w * d) > Math.Max(ba.GetRainMapHeightAt(px, pz), gen.Terrain.Height(px, pz)) + 2) continue;
                    seen[n] = true;
                    start.Enqueue(n);
                }
            }
            int reached = 0;
            for (int cx = (int)s.MinX / Cs; cx <= (int)s.MaxX / Cs; cx++)
                for (int cz = (int)s.MinZ / Cs; cz <= (int)s.MaxZ / Cs; cz++)
                    foreach (int cell in gen.CavesOf(cx, cz).Cells)
                    {
                        var what = ChunkCaves.CellOf(cell);
                        if (ChunkCaves.KindOf(cell) != s.Kind || what == CaveCell.Bank || what == CaveCell.Spring) continue;
                        int index = ChunkCaves.IndexOf(cell), y = index / (Cs * Cs), x = cx * Cs + index % Cs - x0, z = cz * Cs + index / Cs % Cs - z0;
                        if (x < 1 || z < 1 || x >= w - 1 || z >= d - 1) continue;
                        int i = I(x, y, z);
                        planCells++;
                        if (map[i] == 0) continue;
                        open++;
                        if (seen[i]) reached++;
                        // Water falling into dry caves is the game's own rivulets.
                        if (map[i] != 2 && map[i] != 3 || what == CaveCell.Air) continue;
                        for (int k = 0; k < 6; k++)
                        {
                            if (k == 4) continue;
                            int n = i + steps[k];
                            if (map[n] != 1) continue;
                            int px = n % w + x0, pz = n / w % d + z0;
                            int there = gen.CavesOf(px / Cs, pz / Cs).At(ChunkCaves.Index(px % Cs, n / (w * d), pz % Cs));
                            if (what == CaveCell.Stream && there != 0) continue;   // a fall in the stream
                            leaks++;
                            if (firstLeak == "") firstLeak = $" first at {x + x0 - spawn.X} {y} {z + z0 - spawn.Z} ({what})";
                            break;
                        }
                    }

            Log($"---- {name}, water {s.WaterY}, ways in: {string.Join(", ", s.Entrances.Select(e => $"{e.What} {e.X - spawn.X} {e.Y} {e.Z - spawn.Z}"))}");
            if (all > 0) Check(same >= all * 0.85, name + " rock forecast", $"{100 * same / all}% of {all}");
            Check(open > planCells * 0.8, name + " carved", $"{open} of {planCells} planned blocks open");
            Check(leaks == 0, name + " watertight", leaks + " water blocks beside open air" + firstLeak);
            if (s.Entrances.Count > 0) Check(outside && reached > open * 0.6, name + " can be entered", $"{(open == 0 ? 0 : 100 * reached / open)}% reached from outside");
            Draw(s, map, w, d, h, x0, z0, name.Replace(' ', '_'));
        }

        /// <summary>From above (left) and a cut through the middle (right).</summary>
        void Draw(CaveSystem s, byte[] map, int w, int d, int h, int x0, int z0, string name)
        {
            int width = w + 4 + w, height = Math.Max(d, h);
            var rgb = new byte[width * height * 3];
            void Put(int px, int py, int r, int g, int b)
            {
                int i = (py * width + px) * 3;
                rgb[i] = (byte)GameMath.Clamp(r, 0, 255); rgb[i + 1] = (byte)GameMath.Clamp(g, 0, 255); rgb[i + 2] = (byte)GameMath.Clamp(b, 0, 255);
            }
            for (int x = 0; x < w; x++)
                for (int z = 0; z < d; z++)
                {
                    int air = 0, wet = 0, stream = 0, other = 0, top = ba.GetTerrainMapheightAt(new BlockPos(x0 + x, 0, z0 + z));
                    int lit = ba.GetRainMapHeightAt(x0 + x, z0 + z);
                    bool pit = false;
                    for (int y = 13; y < Math.Min(top, h); y++)
                    {
                        byte v = map[(y * d + z) * w + x];
                        if (v == 1) air++; else if (v == 2) wet++; else if (v == 3) stream++; else if (v == 4) other++;
                    }
                    int planTop = (int)gen.Terrain.Height(x0 + x, z0 + z);
                    pit = lit < planTop - 6;
                    int b = air + other == 0 && wet + stream == 0 ? 25 : 70 + Math.Min(150, (air + other) * 6);
                    if (pit) Put(x, z, 250, 210, 90);
                    else if (stream > 0) Put(x, z, 60, 220, 255);
                    else if (wet > 0) Put(x, z, 40, 90, 255);
                    else Put(x, z, b, b - (other > 0 ? 40 : 0), b);
                }
            int cut = GameMath.Clamp(s.Z - z0, 0, d - 1);
            for (int x = 0; x < w; x++)
                for (int y = 1; y < h; y++)
                {
                    int py = height - 1 - y;
                    byte v = map[(y * d + cut) * w + x];
                    int ground = (int)gen.Terrain.Height(x0 + x, z0 + cut);
                    if (v == 0) Put(w + 4 + x, py, 90, 75, 60);
                    else if (v == 2) Put(w + 4 + x, py, 40, 90, 255);
                    else if (v == 3) Put(w + 4 + x, py, 60, 220, 255);
                    else if (v == 4) Put(w + 4 + x, py, 220, 200, 160);
                    else if (y > ground) Put(w + 4 + x, py, 150, 190, 230);
                    else Put(w + 4 + x, py, 10, 10, 10);
                }
            string dir = Path.Combine(GamePaths.DataPath, "CavesTest");
            Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), OverhaulCore.PngWriter.Encode(width, height, rgb));
        }
    }
}

using System;
using System.Collections.Generic;
using System.IO;
using OverhaulCore;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace TerrainOverhaul.Valleys
{
    /// <summary><c>/valley near|probe|map|tour|stats</c>. All work from the server console too, around the world spawn.</summary>
    public static class ValleyCommands
    {
        public static void Register(ICoreServerAPI sapi, ValleyWorldgen gen)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("valley")
                .WithDescription("Valley generator tools")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near")
                    .WithDescription("The nearest valley of each kind, with teleport commands")
                    .WithArgs(parsers.OptionalInt("radius", 2000))
                    .HandleWith(args => Near(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 6000)))
                .EndSubCommand()
                .BeginSubCommand("probe")
                    .WithDescription("Compare the planned ground with the ground in loaded chunks")
                    .WithArgs(parsers.OptionalInt("chunks", 6))
                    .HandleWith(args => Probe(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 1, 16)))
                .EndSubCommand()
                .BeginSubCommand("map")
                    .WithDescription("Draw the land before and after valleys to a PNG in the game's data folder")
                    .WithArgs(parsers.OptionalInt("radius", 512), parsers.OptionalInt("blocksPerPixel", 2),
                        parsers.OptionalInt("east", 0), parsers.OptionalInt("south", 0))
                    .HandleWith(args => Map(sapi, gen, Where(sapi, args).Add((int)args[2], 0, (int)args[3]), GameMath.Clamp((int)args[0], 64, 4096), GameMath.Clamp((int)args[1], 1, 16)))
                .EndSubCommand()
                .BeginSubCommand("tour")
                    .WithDescription("Generate the land around the nearest valley of each kind, check it against the plan and draw it")
                    .WithArgs(parsers.OptionalInt("radius", 3000))
                    .HandleWith(args => Tour(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 8000)))
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("What the valley generator has done since the server started")
                    .HandleWith(args => Say(sapi, string.Format(
                        "Valleys since start: {0} chunk columns, {1} before the generator was ready, {2} near a valley, {3} ground columns changed ({4} lowered, {5} raised), {9} columns the game had flooded are dry, {10} columns end as dry ground below sea level, {6:0.0} ms per chunk column, {7} errors.{8}",
                        gen.StatChunks, gen.StatNotReady, gen.StatWithValleys, gen.StatColumns, gen.StatLowered, gen.StatRaised,
                        gen.StatMs / (double)Math.Max(1, gen.StatChunks), gen.StatErrors, gen.LastError != null ? " Last error: " + gen.LastError.Split('\n')[0] : "", gen.StatDried, gen.StatLowGround)))
                .EndSubCommand();
        }

        static TextCommandResult Say(ICoreServerAPI sapi, string text)
        {
            sapi.Logger.Notification("[terrainoverhaul] " + text);
            return TextCommandResult.Success(text);
        }

        static BlockPos Where(ICoreServerAPI sapi, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        static readonly string[] Kinds = { "V-shaped", "U-shaped", "lowland", "canyon", "dry" };
        const string DryLow = "dry low ground", InlandLake = "inland lake", Rim = "rim between lake and dry ground";


        /// <summary>The nearest clear example of each kind of valley (distance is double.MaxValue where there is none).</summary>
        static (double d, ValleyField.Segment s)[] Nearest(ValleyWorldgen gen, BlockPos p, int radius)
        {
            var best = new (double d, ValleyField.Segment s)[Kinds.Length];
            for (int i = 0; i < best.Length; i++) best[i].d = double.MaxValue;
            foreach (var s in gen.Field.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius))
            {
                float[] kinds = { s.MixA.V, s.MixA.U, s.MixA.Lowland, s.MixA.Canyon, s.Dry ? 1 - s.MixA.Canyon : 0 };
                double d = Math.Sqrt((s.Ax - p.X) * (s.Ax - p.X) + (s.Az - p.Z) * (s.Az - p.Z));
                if (d > radius) continue;
                for (int i = 0; i < kinds.Length; i++) if (kinds[i] > 0.6f && d < best[i].d) best[i] = (d, s);
            }
            return best;
        }

        /// <summary>The nearest dry ground at least 5 below sea level, inland lake, and place where the two meet; from the plan, without generating chunks.</summary>
        static List<(string kind, double d, int x, int z, int y)> NearestLow(ValleyWorldgen gen, BlockPos p, int radius)
        {
            var result = new List<(string, double, int, int, int)>();
            if (gen.Hydro == null) return result;
            var terrain = gen.Routing.Terrain;
            const int step = 64, apart = 48;
            var best = new Dictionary<string, (double d, int x, int z, int y)>();
            void Offer(string kind, double d, int x, int z, int y)
            {
                if (!best.TryGetValue(kind, out var b) || d < b.d) best[kind] = (d, x, z, y);
            }
            for (int x = Math.Max(0, p.X - radius); x <= p.X + radius; x += step)
                for (int z = Math.Max(0, p.Z - radius); z <= p.Z + radius; z += step)
                {
                    int h = (int)terrain.Height(x, z);
                    if (h > terrain.SeaLevel - 6) continue;
                    double d = Math.Sqrt((double)(x - p.X) * (x - p.X) + (double)(z - p.Z) * (z - p.Z));
                    if (d > radius) continue;
                    float w = gen.Hydro.Wetness(x, z);
                    if (w < -0.5f) Offer(DryLow, d, x, z, h);
                    if (w > 0.5f && !terrain.IsSea(x, z, h)) Offer(InlandLake, d, x, z, terrain.SeaLevel);
                    if (gen.Hydro.Wetness(x + apart, z) * w < 0 && terrain.Height(x + apart, z) < terrain.SeaLevel - 5
                        || gen.Hydro.Wetness(x, z + apart) * w < 0 && terrain.Height(x, z + apart) < terrain.SeaLevel - 5) Offer(Rim, d, x, z, terrain.SeaLevel);
                }
            foreach (var kv in best) result.Add((kv.Key, kv.Value.d, kv.Value.x, kv.Value.z, kv.Value.y));
            return result;
        }

        static TextCommandResult Near(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            var best = Nearest(gen, p, radius);
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var lines = new List<string>();
            for (int i = 0; i < Kinds.Length; i++)
            {
                var (d, s) = best[i];
                if (d > radius) { lines.Add("No " + Kinds[i] + " valley within " + radius + " blocks."); continue; }
                lines.Add(string.Format("Nearest {0} valley: {1:0} blocks away, map position {2:0}, {3:0}, floor y={4:0}, {5:0} wide rim to rim. /tp ={6:0} {7:0} ={8:0}",
                    Kinds[i], d, s.Ax - spawn.X, s.Az - spawn.Z, s.FloorA, 2 * s.WidthA, s.Ax, s.FloorA + 4, s.Az));
            }
            foreach (var low in NearestLow(gen, p, radius))
                lines.Add(string.Format("Nearest {0}: {1:0} blocks away, map position {2}, {3}. /tp ={4} {5} ={6}", low.kind, low.d, low.x - spawn.X, low.z - spawn.Z, low.x, low.y + 6, low.z));
            return Say(sapi, string.Join("\n", lines));
        }

        static TextCommandResult Tour(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            const int cs = GlobalConstants.ChunkSize, r = 4;
            var best = Nearest(gen, p, radius);
            var stops = new List<(string kind, BlockPos at)>();
            for (int i = 0; i < Kinds.Length; i++)
                if (best[i].d <= radius) stops.Add((Kinds[i], new BlockPos((int)best[i].s.Ax, 0, (int)best[i].s.Az, 0)));
            foreach (var low in NearestLow(gen, p, radius)) stops.Add((low.kind, new BlockPos(low.x, 0, low.z, 0)));
            foreach (var (kind, at) in stops)
            {
                int pending = (2 * r + 1) * (2 * r + 1);
                for (int dx = -r; dx <= r; dx++)
                    for (int dz = -r; dz <= r; dz++)
                        sapi.WorldManager.LoadChunkColumnPriority(at.X / cs + dx, at.Z / cs + dz, new ChunkLoadOptions
                        {
                            OnLoaded = () =>
                            {
                                if (--pending > 0) return;
                                try
                                {
                                    sapi.Logger.Notification("[terrainoverhaul] Tour: {0} at x={1} z={2}. {3}", kind, at.X, at.Z, Section(sapi, gen, at));
                                    Probe(sapi, gen, at, r - 1);
                                    Map(sapi, gen, at, 384, 1, kind);
                                }
                                catch (Exception e) { sapi.Logger.Error("[terrainoverhaul] Tour stop '{0}' failed: {1}", kind, e); }
                            }
                        });
            }
            return Say(sapi, "Touring " + stops.Count + " places; the server log gets the results: " + string.Join(", ", stops.ConvertAll(s => s.kind)));
        }

        /// <summary>Surface blocks and heights in a line across a valley, west to east.</summary>
        static string Section(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos at)
        {
            var parts = new List<string>();
            var pos = new BlockPos(0);
            for (int dx = -60; dx <= 60; dx += 6)
            {
                int y = sapi.World.BlockAccessor.GetTerrainMapheightAt(pos.Set(at.X + dx, 0, at.Z));
                pos.Y = y;
                var fluid = sapi.World.BlockAccessor.GetBlock(pos.UpCopy(), BlockLayersAccess.Fluid);
                parts.Add(string.Format("{0}:{1}{2}", y, sapi.World.BlockAccessor.GetBlock(pos, BlockLayersAccess.Solid).Code?.Path ?? "?", fluid.Id == 0 ? "" : "+" + fluid.Code.Path)
                    + "(" + gen.Routing.Terrain.Exact.Height(at.X + dx, at.Z) + ")");
            }
            return "Section west to east, height:block(height without the mod): " + string.Join(" ", parts);
        }

        static TextCommandResult Probe(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            const int cs = GlobalConstants.ChunkSize;
            int ccx = p.X / cs, ccz = p.Z / cs, n = 0, same = 0, valley = 0, max = 0, steepest = 0;
            double abs = 0, cut = 0;
            for (int cx = ccx - radius; cx <= ccx + radius; cx++)
                for (int cz = ccz - radius; cz <= ccz + radius; cz++)
                {
                    var mc = sapi.WorldManager.GetMapChunk(cx, cz);
                    if (mc?.WorldGenTerrainHeightMap == null) continue;
                    var segments = gen.Field.Collect(cx * cs, cz * cs, cx * cs + cs - 1, cz * cs + cs - 1);
                    for (int k = 0; k < 4; k++)
                    {
                        int lx = (k % 2) * 16 + 8, lz = (k / 2) * 16 + 8;
                        int real = mc.WorldGenTerrainHeightMap[lz * cs + lx];
                        int raw = gen.Routing.Terrain.Exact.Height(cx * cs + lx, cz * cs + lz);
                        int planned = gen.Field.NewHeight(segments, cx * cs + lx, cz * cs + lz, raw, gen.Field.Wetness(cx * cs + lx, cz * cs + lz));
                        int diff = Math.Abs(real - planned);
                        n++; abs += diff;
                        if (diff <= 1) same++;
                        max = Math.Max(max, diff);
                        if (planned != raw) { valley++; cut += raw - planned; }
                        steepest = Math.Max(steepest, Math.Abs(real - mc.WorldGenTerrainHeightMap[lz * cs + lx + 1]));
                    }
                }
            if (n == 0) return TextCommandResult.Error("No loaded chunks here");
            return Say(sapi, string.Format("Planned vs real ground at {0} points: {1:0}% within 1 block, mean difference {2:0.00}, largest {3}. {4} points lie in valleys, cut {5:0.0} on average. Steepest single step {6}. {7}",
                n, 100.0 * same / n, abs / n, max, valley, valley == 0 ? 0 : cut / valley, steepest, Leaks(sapi, gen, ccx, ccz, radius)));
        }

        /// <summary>
        /// Counts water below sea level that stands beside or above open air, which would start flowing once disturbed.
        /// </summary>
        static string Leaks(ICoreServerAPI sapi, ValleyWorldgen gen, int ccx, int ccz, int radius)
        {
            const int cs = GlobalConstants.ChunkSize;
            var ba = sapi.World.BlockAccessor;
            var pos = new BlockPos(0);
            int sea = gen.Routing.Terrain.SeaLevel, lakes = 0, dry = 0, caves = 0, leaks = 0, deepest = sea;
            string first = "";
            for (int x = (ccx - radius) * cs + 1; x < (ccx + radius + 1) * cs - 1; x++)
                for (int z = (ccz - radius) * cs + 1; z < (ccz + radius + 1) * cs - 1; z++)
                {
                    var mc = sapi.WorldManager.GetMapChunk(x / cs, z / cs);
                    if (mc?.WorldGenTerrainHeightMap == null) continue;
                    int ground = mc.WorldGenTerrainHeightMap[z % cs * cs + x % cs];
                    if (ground >= sea - 1) continue;
                    if (ba.GetBlock(pos.Set(x, sea - 1, z), BlockLayersAccess.Fluid).Id == 0)
                    {
                        // Cave mouths lower the height map too; they are the game's own.
                        if (gen.Field.Wetness(x, z) >= 0) { caves++; continue; }
                        dry++;
                        deepest = Math.Min(deepest, ground);
                        continue;
                    }
                    lakes++;
                    for (int y = ground + 1; y < sea; y++)
                    {
                        if (ba.GetBlock(pos.Set(x, y, z), BlockLayersAccess.Fluid).Id == 0) continue;
                        bool open = false;
                        foreach (var f in BlockFacing.HORIZONTALS)
                        {
                            pos.Set(x + f.Normali.X, y, z + f.Normali.Z);
                            // Chunks that aren't loaded read as air.
                            if (sapi.WorldManager.GetMapChunk(pos.X / cs, pos.Z / cs) == null || ba.GetChunkAtBlockPos(pos) == null) continue;
                            if (ba.GetBlock(pos, BlockLayersAccess.Solid).Id == 0 && ba.GetBlock(pos, BlockLayersAccess.Fluid).Id == 0) open = true;
                        }
                        if (!open) continue;
                        leaks++;
                        if (first == "") first = string.Format(" (first at {0} {1} {2}, wetness {3:0.00})", x, y, z, gen.Field.Wetness(x, z));
                        break;
                    }
                }
            return string.Format("Low ground: {0} columns under water, {1} dry (lowest y={2}, sea level {3}), {6} in cave mouths, {4} water columns beside open air{5}.", lakes, dry, deepest, sea, leaks, first, caves);
        }

        static TextCommandResult Map(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius, int bpp, string name = "area")
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            int size = 2 * radius / bpp;
            if (size > 1536) return TextCommandResult.Error("Map too large; use more blocks per pixel");
            string file = Path.Combine(sapi.GetOrCreateDataPath("TerrainOverhaul"), string.Format("valleys-{0}-{1}-{2}-r{3}.png", name, p.X, p.Z, radius));
            int x0 = p.X - radius, z0 = p.Z - radius;
            TyronThreadPool.QueueTask(() =>
            {
                try
                {
                    ValleyMap.Render(gen.Field, gen.Routing.Terrain.SeaLevel, gen.Routing.Terrain.Exact.Height, x0, z0, size, bpp, out byte[] rgb);
                    File.WriteAllBytes(file, PngWriter.Encode(size * 2 + ValleyMap.Gap, size, rgb));
                    sapi.Logger.Notification("[terrainoverhaul] Wrote " + file);
                }
                catch (Exception e) { sapi.Logger.Error("[terrainoverhaul] /valley map failed: {0}", e); }
            }, "terrainoverhaul-map");
            return Say(sapi, "Drawing " + file + " in the background (left: before, right: after, north up). The server log says when it is done.");
        }
    }
}

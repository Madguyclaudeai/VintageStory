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
    /// <summary><c>/valley near|probe|map|stats</c>. All work from the server console too, around the world spawn.</summary>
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
                .BeginSubCommand("stats")
                    .WithDescription("What the valley generator has done since the server started")
                    .HandleWith(args => Say(sapi, string.Format(
                        "Valleys since start: {0} chunk columns, {1} before the generator was ready, {2} near a valley, {3} ground columns changed ({4} lowered, {5} raised), {6:0.0} ms per chunk column, {7} errors.{8}",
                        gen.StatChunks, gen.StatNotReady, gen.StatWithValleys, gen.StatColumns, gen.StatLowered, gen.StatRaised,
                        gen.StatMs / (double)Math.Max(1, gen.StatChunks), gen.StatErrors, gen.LastError != null ? " Last error: " + gen.LastError.Split('\n')[0] : "")))
                .EndSubCommand();
        }

        static TextCommandResult Say(ICoreServerAPI sapi, string text)
        {
            sapi.Logger.Notification("[terrainoverhaul] " + text);
            return TextCommandResult.Success(text);
        }

        static BlockPos Where(ICoreServerAPI sapi, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        static TextCommandResult Near(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            var segments = gen.Field.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius);
            string[] names = { "V-shaped", "U-shaped", "lowland", "canyon" };
            var best = new (double d, ValleyField.Segment s)[4];
            for (int i = 0; i < 4; i++) best[i].d = double.MaxValue;
            foreach (var s in segments)
            {
                float[] kinds = { s.MixA.V, s.MixA.U, s.MixA.Lowland, s.MixA.Canyon };
                double d = Math.Sqrt((s.Ax - p.X) * (s.Ax - p.X) + (s.Az - p.Z) * (s.Az - p.Z));
                for (int i = 0; i < 4; i++) if (kinds[i] > 0.6f && d < best[i].d) best[i] = (d, s);
            }
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var lines = new List<string>();
            for (int i = 0; i < 4; i++)
            {
                var (d, s) = best[i];
                if (d > radius) { lines.Add("No " + names[i] + " valley within " + radius + " blocks."); continue; }
                lines.Add(string.Format("Nearest {0} valley{1}: {2:0} blocks away, map position {3:0}, {4:0}, floor y={5:0}, {6:0} wide rim to rim. /tp ={7:0} {8:0} ={9:0}",
                    names[i], s.Dry ? " (dry)" : "", d, s.Ax - spawn.X, s.Az - spawn.Z, s.FloorA, 2 * s.WidthA, s.Ax, s.FloorA + 4, s.Az));
            }
            return Say(sapi, string.Join("\n", lines));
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
                        int planned = gen.Field.NewHeight(segments, cx * cs + lx, cz * cs + lz, raw);
                        int diff = Math.Abs(real - planned);
                        n++; abs += diff;
                        if (diff <= 1) same++;
                        max = Math.Max(max, diff);
                        if (planned != raw) { valley++; cut += raw - planned; }
                        steepest = Math.Max(steepest, Math.Abs(real - mc.WorldGenTerrainHeightMap[lz * cs + lx + 1]));
                    }
                }
            if (n == 0) return TextCommandResult.Error("No loaded chunks here");
            return Say(sapi, string.Format("Planned vs real ground at {0} points: {1:0}% within 1 block, mean difference {2:0.00}, largest {3}. {4} points lie in valleys, cut {5:0.0} on average. Steepest single step {6}.",
                n, 100.0 * same / n, abs / n, max, valley, valley == 0 ? 0 : cut / valley, steepest));
        }

        static TextCommandResult Map(ICoreServerAPI sapi, ValleyWorldgen gen, BlockPos p, int radius, int bpp)
        {
            if (!gen.EnsureReady()) return TextCommandResult.Error("World generator not ready");
            int size = 2 * radius / bpp;
            if (size > 1536) return TextCommandResult.Error("Map too large; use more blocks per pixel");
            string file = Path.Combine(sapi.GetOrCreateDataPath("TerrainOverhaul"), string.Format("valleys-{0}-{1}-r{2}.png", p.X, p.Z, radius));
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

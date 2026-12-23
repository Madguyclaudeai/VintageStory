using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Magic.Ley;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace Magic.Worldgen
{
    /// <summary><c>/ley here|near|map|tour|stats</c>: tools to look at the plan and check the land. All but "here" also work from the server console, around the world spawn.</summary>
    public class LeyCommands : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        MagicWorldgen gen;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<MagicWorldgen>();
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.GetOrCreate("ley")
                .WithDescription("Leyline tools")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("here")
                    .WithDescription("What the leylines give where you stand")
                    .HandleWith(Here)
                .EndSubCommand()
                .BeginSubCommand("near")
                    .WithDescription("The nearest nexuses, with teleport commands. Give a tier, an aspect or a landscape to look for that only")
                    .WithArgs(parsers.OptionalWord("what"))
                    .HandleWith(Near)
                .EndSubCommand()
                .BeginSubCommand("map")
                    .WithDescription("Draw the leylines around you as an image in the Logs folder's parent, under ModData/magic")
                    .WithArgs(parsers.OptionalInt("radius", 5000))
                    .HandleWith(DrawMap)
                .EndSubCommand()
                .BeginSubCommand("tour")
                    .WithDescription("Generate the land of the nearest nexuses and check it (the log gets the result)")
                    .WithArgs(parsers.OptionalInt("count", 5), parsers.OptionalWord("what"))
                    .HandleWith(Tour)
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("What leyline generation has done since the server started")
                    .HandleWith(_ => Say(string.Format("Leylines since start: {0} chunk columns, {1} with magic, {2} vein blocks, {3} landmark blocks, {4} plants and crystals, {5} lights, {6:0.00} ms per column, {7} errors. {8}",
                        gen.StatChunks, gen.StatWithLines, gen.StatVein, gen.StatLandmark, gen.StatPlants, gen.StatLights, gen.MsPerChunk, gen.StatErrors, gen.LastError?.Split('\n')[0])))
                .EndSubCommand();
        }

        TextCommandResult Say(string text)
        {
            Mod.Logger.Notification(text.Replace("{", "{{").Replace("}", "}}"));
            return TextCommandResult.Success(text);
        }

        BlockPos Where(TextCommandCallingArgs args) => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        TextCommandResult Here(TextCommandCallingArgs args)
        {
            var at = Where(args);
            var r = gen.Planner.Read(at.X, at.Z);
            return Say(string.Format("Magic {0:0.00}, {1:0} per hour. Line: {2}. Nexus: {3}.", r.Magic, r.PowerPerHour,
                r.Line == null ? "none" : string.Format("{0}, {1:0} blocks away, strength {2:0.00}, depth {3:0}", Aspects.Codes[r.Line.Aspect], r.Distance, r.Line.Strength(r.At), r.Line.Depth(r.At)),
                r.Nexus == null ? "none" : Name(r.Nexus)));
        }

        string Name(Nexus n) => n.TierCode + " " + (gen.Themes?.For(n).Code ?? "") + " (" + string.Join("+", n.Aspects.Select(a => Aspects.Codes[a])) + ")";

        List<Nexus> Find(BlockPos at, string what, int count)
        {
            for (int radius = 6000; ; radius *= 2)
            {
                var found = gen.Planner.NexusesBetween(at.X - radius, at.Z - radius, at.X + radius, at.Z + radius)
                    .Where(n => what == null || n.TierCode == what || gen.Themes?.For(n).Code == what || n.Aspects.Any(a => Aspects.Codes[a] == what))
                    .OrderBy(n => Distance(n, at)).Take(count).ToList();
                if (found.Count >= count || radius > 40000) return found;
            }
        }

        static double Distance(Nexus n, BlockPos at) => Math.Sqrt((n.X - at.X) * (n.X - at.X) + (n.Z - at.Z) * (n.Z - at.Z));

        TextCommandResult Near(TextCommandCallingArgs args)
        {
            var at = Where(args);
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var found = Find(at, (args[0] as string)?.ToLowerInvariant(), 6);
            if (found.Count == 0) return TextCommandResult.Error("Nothing like that nearby.");
            return Say("Nearest nexuses:\n" + string.Join("\n", found.Select(n => string.Format("{0}, {1:0} blocks away at map position {2:0}, {3:0}, {4:0} per hour. /tp ={5:0} {6} ={7:0}",
                Name(n), Distance(n, at), n.X - spawn.X, n.Z - spawn.Z, gen.Planner.NexusPower(n), n.X + n.Radius * 0.9, "=" + ((gen.FindSite(n)?.BaseY ?? 160) + 12), n.Z))));
        }

        TextCommandResult DrawMap(TextCommandCallingArgs args)
        {
            var at = Where(args);
            int radius = GameMath.Clamp((int)args[0], 500, 20000);
            const int size = 1000;
            double scale = 2.0 * radius / size;
            var rgb = new byte[size * size * 3];
            Array.Fill(rgb, (byte)24);
            void Dot(double x, double z, double r, int color, double alpha)
            {
                double px = (x - at.X + radius) / scale, py = (z - at.Z + radius) / scale;
                for (int j = (int)(py - r); j <= py + r; j++)
                    for (int i = (int)(px - r); i <= px + r; i++)
                    {
                        if (i < 0 || j < 0 || i >= size || j >= size || (i - px) * (i - px) + (j - py) * (j - py) > r * r + 0.3) continue;
                        for (int c = 0; c < 3; c++)
                        {
                            int k = (j * size + i) * 3 + c;
                            rgb[k] = (byte)Math.Max(rgb[k], ((color >> (16 - 8 * c)) & 255) * alpha);
                        }
                    }
            }
            int lines = 0;
            foreach (var line in gen.Planner.LinesTouching(at.X - radius, at.Z - radius, at.X + radius, at.Z + radius))
            {
                lines++;
                for (double s = 0; s <= line.Segments; s += scale / LeyLine.Step)
                {
                    line.PointAt(s, out double x, out double z);
                    Dot(x, z, 1, Aspects.MapColors[line.Aspect], 0.2 + 0.8 * line.Strength(s));
                }
            }
            var nexuses = gen.Planner.NexusesBetween(at.X - radius, at.Z - radius, at.X + radius, at.Z + radius).ToList();
            foreach (var n in nexuses) Dot(n.X, n.Z, 3 + 2.5 * (int)n.Tier, 0xFFFFFF, 1);
            Dot(at.X, at.Z, 4, 0xFF00FF, 1);

            string file = Path.Combine(sapi.GetOrCreateDataPath(Path.Combine("ModData", "magic")), "leylines-" + at.X + "-" + at.Z + "-" + radius + ".png");
            File.WriteAllBytes(file, PngWriter.Encode(size, size, rgb));
            return Say(string.Format("{0} lines, {1} nexuses ({2}). Map: {3}", lines, nexuses.Count,
                string.Join(", ", nexuses.GroupBy(n => n.Tier).OrderBy(g => g.Key).Select(g => g.Count() + " " + g.Key.ToString().ToLowerInvariant())), file));
        }

        TextCommandResult Tour(TextCommandCallingArgs args)
        {
            var found = Find(sapi.World.DefaultSpawnPosition.AsBlockPos, (args[1] as string)?.ToLowerInvariant(), GameMath.Clamp((int)args[0], 1, 60));
            int good = 0;
            // One after the other: the game's queue for new chunks is short.
            void Next(int i)
            {
                if (i == found.Count) { Say(string.Format("Tour done: {0} of {1} nexuses are complete", good, found.Count)); return; }
                var n = found[i];
                int c1 = (int)(n.X - n.Radius * 1.2) / Cs, c2 = (int)(n.X + n.Radius * 1.2) / Cs, d1 = (int)(n.Z - n.Radius * 1.2) / Cs, d2 = (int)(n.Z + n.Radius * 1.2) / Cs;
                sapi.WorldManager.LoadChunkColumnPriority(c1, d1, c2, d2, new ChunkLoadOptions
                {
                    OnLoaded = () =>
                    {
                        if (Check(n, c1, d1, c2, d2)) good++;
                        Next(i + 1);
                    }
                });
            }
            Next(0);
            return Say("Generating the land of " + found.Count + " nexuses");
        }

        bool Check(Nexus n, int c1, int d1, int c2, int d2)
        {
            var counts = new Dictionary<string, int>();
            int high = 0, low = int.MaxValue, unlit = 0;
            BlockPos heart = null;
            for (int cx = c1; cx <= c2; cx++)
                for (int cz = d1; cz <= d2; cz++)
                    for (int cy = 0; cy < sapi.WorldManager.MapSizeY / Cs; cy++)
                    {
                        var chunk = sapi.WorldManager.GetChunk(cx, cy, cz);
                        if (chunk == null) continue;
                        chunk.Unpack_ReadOnly();
                        for (int i = 0; i < Cs * Cs * Cs; i++)
                        {
                            int id = chunk.Data.GetBlockIdUnsafe(i);
                            if (id == 0) continue;
                            var b = sapi.World.Blocks[id];
                            if (b.Code.Domain != "magic") continue;
                            string kind = b.FirstCodePart();
                            counts[kind] = counts.GetValueOrDefault(kind) + 1;
                            var pos = new BlockPos(cx * Cs + i % Cs, cy * Cs + i / (Cs * Cs), cz * Cs + i / Cs % Cs, Dimensions.NormalWorld);
                            if (kind == "nexusheart") heart = pos;
                            if (kind != "leycrystal") { high = Math.Max(high, pos.Y); low = Math.Min(low, pos.Y); }
                            if (b.LightHsv[2] > 0 && sapi.World.BlockAccessor.GetLightLevel(pos, EnumLightLevelType.OnlyBlockLight) == 0) unlit++;
                        }
                    }
            var site = gen.FindSite(n);
            bool reachable = heart != null && sapi.World.BlockAccessor.GetBlock(heart.UpCopy()).Id == 0;
            bool ok = site != null && (site.Blocked || heart != null && reachable && counts.GetValueOrDefault("leycrystal") > 30 && counts.GetValueOrDefault("glowplant") > 5 && unlit == 0);
            Say(string.Format("{0} {1} at {2:0},{3:0}: base {4}, palette {5}{6}, heart {7}{8}, y {9} to {10}, unlit {11}, {12}", ok ? "OK" : "CHECK", Name(n), n.X, n.Z, site?.BaseY, site?.Palette,
                site?.Blocked == true ? ", blocked by a story location" : "", heart, heart != null && !reachable ? " (under " + sapi.World.BlockAccessor.GetBlock(heart.UpCopy()).Code + ")" : "", low, high, unlit, string.Join(", ", counts.OrderByDescending(k => k.Value).Select(k => k.Value + " " + k.Key))));
            return ok;
        }
    }
}

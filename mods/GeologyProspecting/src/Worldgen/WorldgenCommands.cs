using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace GeologyProspecting.Worldgen
{
    /// <summary><c>/geology near|tally|stats</c>: tools to look at and measure the ore plan. All work from the server console, around the world spawn.</summary>
    public class WorldgenCommands : ModSystem
    {
        const int Cs = GlobalConstants.ChunkSize;
        ICoreServerAPI sapi;
        OreWorldgen gen;

        public override bool ShouldLoad(EnumAppSide side) => side == EnumAppSide.Server;

        public override void StartServerSide(ICoreServerAPI api)
        {
            sapi = api;
            gen = api.ModLoader.GetModSystem<OreWorldgen>();
            var parsers = api.ChatCommands.Parsers;
            api.ChatCommands.GetOrCreate("geology")
                .WithDescription("Geology and Prospecting tools")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near")
                    .WithDescription("The nearest planned deposits of an ore, with teleport commands")
                    .WithArgs(parsers.Word("ore"), parsers.OptionalInt("radius", 1500))
                    .HandleWith(Near)
                .EndSubCommand()
                .BeginSubCommand("tally")
                    .WithDescription("Generate a square of land and count the ore in it (the log gets the result)")
                    .WithArgs(parsers.OptionalInt("chunks", 16), parsers.OptionalInt("east", 0), parsers.OptionalInt("south", 0))
                    .HandleWith(Tally)
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("What ore generation has done since the server started")
                    .HandleWith(_ => Say(string.Format("Ore since start: {0} chunk columns, {1} with ore, {2} ore blocks, {3} loose ores and signs, {4:0.00} ms per column, {5} errors. {6}",
                        gen.StatChunks, gen.StatWithOre, gen.StatBlocks, gen.StatSigns, gen.MsPerChunk, gen.StatErrors, gen.LastError?.Split('\n')[0])))
                .EndSubCommand();
        }

        TextCommandResult Say(string text)
        {
            Mod.Logger.Notification(text);
            return TextCommandResult.Success(text);
        }

        BlockPos Where(TextCommandCallingArgs args) => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        TextCommandResult Near(TextCommandCallingArgs args)
        {
            if (gen.Planner == null) return TextCommandResult.Error("This mod isn't placing ore (switched off, or the world generator hasn't started).");
            string code = ((string)args[0]).ToLowerInvariant();
            if (gen.Planner.Specs.All(s => s.Code != code)) return TextCommandResult.Error("No such ore. Known: " + string.Join(", ", gen.Planner.Specs.Select(s => s.Code).Distinct()));
            int radius = GameMath.Clamp((int)args[1], 32, 6000) / Cs;
            var at = Where(args);
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            var found = new List<(double d, OreBody b)>();
            for (int cx = Math.Max(0, at.X / Cs - radius); cx <= at.X / Cs + radius; cx++)
                for (int cz = Math.Max(0, at.Z / Cs - radius); cz <= at.Z / Cs + radius; cz++)
                    foreach (var b in gen.Planner.PlanChunk(cx, cz))
                        if (b.Spec.Code == code) found.Add((Math.Sqrt((b.Cx - at.X) * (b.Cx - at.X) + (b.Cz - at.Z) * (b.Cz - at.Z)), b));
            var lines = found.OrderBy(f => f.d).Take(5).Select(f => string.Format("{0} of about {1:0} blocks, {2:0} away at map position {3:0}, {4:0}, y about {5:0}, running {6:0}° from north. /tp ={7:0} ={8:0} ={9:0}",
                f.b.Shape, f.b.Volume, f.d, f.b.Cx - spawn.X, f.b.Cz - spawn.Z, f.b.Cy, f.b.StrikeDegrees, f.b.Cx, f.b.Cy, f.b.Cz));
            return Say(found.Count + " planned " + code + " deposits (parts outside their host rock stay empty).\n" + string.Join("\n", lines));
        }

        TextCommandResult Tally(TextCommandCallingArgs args)
        {
            int size = GameMath.Clamp((int)args[0], 1, 64);
            var at = Where(args).Add((int)args[1], 0, (int)args[2]);
            int cx0 = at.X / Cs - size / 2, cz0 = at.Z / Cs - size / 2, pending = size * size, solid = 0;
            var counts = new Dictionary<int, long>();
            var chunksWith = new Dictionary<string, int>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < size * size; i++)
            {
                int cx = cx0 + i % size, cz = cz0 + i / size;
                sapi.WorldManager.LoadChunkColumnPriority(cx, cz, new ChunkLoadOptions
                {
                    OnLoaded = () =>
                    {
                        Count(cx, cz, counts, chunksWith, ref solid);
                        if (--pending == 0) Report(size, counts, chunksWith, solid, watch.Elapsed.TotalSeconds);
                    }
                });
            }
            return Say("Generating " + size * size + " chunk columns");
        }

        void Count(int cx, int cz, Dictionary<int, long> counts, Dictionary<string, int> chunksWith, ref int solid)
        {
            var here = new HashSet<string>();
            for (int cy = 0; cy < sapi.WorldManager.MapSizeY / Cs; cy++)
            {
                var chunk = sapi.WorldManager.GetChunk(cx, cy, cz);
                if (chunk == null) continue;
                chunk.Unpack_ReadOnly();
                for (int i = 0; i < Cs * Cs * Cs; i++)
                {
                    int id = chunk.Data.GetBlockIdUnsafe(i);
                    if (id == 0) continue;
                    solid++;
                    var b = sapi.World.Blocks[id];
                    if (b.BlockMaterial != EnumBlockMaterial.Ore && b.Code.Domain != Mod.Info.ModID && !b.Code.Path.StartsWith("looseores-", StringComparison.Ordinal)) continue;
                    counts.TryGetValue(id, out long n);
                    counts[id] = n + 1;
                    here.Add(b.Variant["type"] ?? b.Code.Path);
                }
            }
            foreach (var t in here) { chunksWith.TryGetValue(t, out int n); chunksWith[t] = n + 1; }
        }

        static readonly string[] Grades = { "poor", "medium", "rich", "bountiful", "low", "high" };

        void Report(int size, Dictionary<int, long> counts, Dictionary<string, int> chunksWith, int solid, double seconds)
        {
            var byType = new SortedDictionary<string, (long n, long[] grades)>(StringComparer.Ordinal);
            foreach (var kv in counts)
            {
                var b = sapi.World.Blocks[kv.Key];
                string type = b.Variant["type"] ?? (b.Code.Path.StartsWith("looseores-", StringComparison.Ordinal) ? "loose-" + b.Variant["ore"] : b.Code.ToShortString());
                if (!byType.TryGetValue(type, out var t)) t = (0, new long[Grades.Length]);
                int g = Array.IndexOf(Grades, b.Variant["grade"] ?? b.Variant["potential"]);
                if (g >= 0) t.grades[g] += kv.Value;
                byType[type] = (t.n + kv.Value, t.grades);
            }
            foreach (var kv in byType)
                Mod.Logger.Notification("TALLY {0} {1} chunks={2} grades={3}", kv.Key, kv.Value.n, chunksWith.TryGetValue(kv.Key, out int c) ? c : 0, string.Join("/", kv.Value.grades));
            Say(string.Format("TALLY DONE: {0} chunk columns, {1} filled blocks, {2:0} s", size * size, solid, seconds));
        }
    }
}

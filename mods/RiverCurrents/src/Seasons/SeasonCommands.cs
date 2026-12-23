using System;
using System.Collections.Generic;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using RiverCurrents.Worldgen;

namespace RiverCurrents
{
    /// <summary>/riverseason: inspect and test seasonal rivers (server control privilege, also from the console).</summary>
    public static class SeasonCommands
    {
        public static void Register(ICoreServerAPI sapi, SeasonalRivers sr)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("riverseason")
                .WithDescription("Seasonal rivers: info, year, set, check, flash, stats, test")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("info")
                    .WithDescription("The river season here: speed shift, flood or low water, snowmelt, and nearby washes")
                    .HandleWith(args => Info(sapi, sr, Where(sapi, args)))
                .EndSubCommand()
                .BeginSubCommand("year")
                    .WithDescription("What rivers here do through the coming year")
                    .HandleWith(args =>
                    {
                        if (sr.Model == null) return TextCommandResult.Error("Not ready");
                        string t = "River year at " + Where(sapi, args) + ":\n" + string.Join("\n", sr.Model.Year(Where(sapi, args)));
                        sapi.Logger.Notification("[rivercurrents] /riverseason year: " + t.Replace("\n", " | "));
                        return TextCommandResult.Success(t);
                    })
                .EndSubCommand()
                .BeginSubCommand("set")
                    .WithDescription("Test aid: make every river normal, high, slow, flood or low; auto goes back to the climate")
                    .WithArgs(parsers.Word("phase", new[] { "auto", "normal", "high", "slow", "flood", "low" }))
                    .HandleWith(args =>
                    {
                        if (sr.Model == null) return TextCommandResult.Error("Not ready");
                        sr.Model.Override = Parse((string)args[0]);
                        return TextCommandResult.Success("Rivers now " + args[0] + ". Run /riverseason check to update loaded chunks at once.");
                    })
                .EndSubCommand()
                .BeginSubCommand("check")
                    .WithDescription("Bring rivers in chunk columns around you up to date with the season now")
                    .WithArgs(parsers.OptionalInt("radius", 2))
                    .HandleWith(args =>
                    {
                        int r = GameMath.Clamp((int)args[0], 0, 8);
                        BlockPos p = Where(sapi, args);
                        int cs = GlobalConstants.ChunkSize, changed = 0;
                        for (int dx = -r; dx <= r; dx++)
                            for (int dz = -r; dz <= r; dz++) changed += sr.Reconcile(p.X / cs + dx, p.Z / cs + dz, true);
                        return TextCommandResult.Success("Changed " + changed + " blocks.");
                    })
                .EndSubCommand()
                .BeginSubCommand("flash")
                    .WithDescription("Test aid: start a flash flood now in every dry wash within the radius (chunks), or 'stop'")
                    .WithArgs(parsers.OptionalWord("radiusOrStop"))
                    .HandleWith(args =>
                    {
                        string a = (string)args[0];
                        if (a == "stop") { sr.ClearForced(); return TextCommandResult.Success("Forced flash floods cleared."); }
                        int r = GameMath.Clamp(int.TryParse(a, out int v) ? v : 3, 0, 8);
                        BlockPos p = Where(sapi, args);
                        int cs = GlobalConstants.ChunkSize, n = 0;
                        for (int dx = -r; dx <= r; dx++)
                            for (int dz = -r; dz <= r; dz++)
                            {
                                var d = sr.DataAt(p.X / cs + dx, p.Z / cs + dz);
                                if (d == null) continue;
                                foreach (var s in d.Systems) if (!s.Melt) { sr.ForceFlash(s); n++; }
                            }
                        return TextCommandResult.Success("Flash floods started in " + n + " wash systems (counted per chunk).");
                    })
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("What seasonal rivers have done since the server started")
                    .HandleWith(args =>
                    {
                        var gen = sapi.ModLoader.GetModSystem<RiverWorldgen>();
                        string t = Stats(sr, gen);
                        sapi.Logger.Notification("[rivercurrents] /riverseason stats: " + t);
                        return TextCommandResult.Success(t);
                    })
                .EndSubCommand()
                .BeginSubCommand("test")
                    .WithDescription("Load the nearest floodplain river and dry wash, run them through every phase, log the counts (works from the console)")
                    .WithArgs(parsers.OptionalInt("radius", 3000))
                    .HandleWith(args => Test(sapi, sr, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 4000)))
                .EndSubCommand();
        }

        static BlockPos Where(ICoreServerAPI sapi, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        static SeasonPhase? Parse(string s)
        {
            switch (s)
            {
                case "normal": return new SeasonPhase();
                case "high": return new SeasonPhase { Shift = -1 };
                case "slow": return new SeasonPhase { Shift = 1 };
                case "flood": return new SeasonPhase { Shift = -1, Flood = true };
                case "low": return new SeasonPhase { Shift = 1, Low = true };
                default: return null;
            }
        }

        static string Stats(SeasonalRivers sr, RiverWorldgen gen)
        {
            return string.Format("flood blocks placed {0}, floodplain sheets {1}, low water {2}, restored {3}, tier changes {4}, wash fills {5}, wash drains {6}, washed away {7}, silted farmland {8}, wash cells joined to lakes after load {11}; worldgen floodplain cells {9}, wash cells {10}.",
                sr.StatFlood, sr.StatSheet, sr.StatLow, sr.StatRestored, sr.StatTier, sr.StatWashFill, sr.StatWashDrain, sr.StatWashedAway, sr.StatSilt,
                gen?.StatFloodplainCells ?? 0, gen?.StatWashCells ?? 0, sr.StatWashJoined);
        }

        static TextCommandResult Info(ICoreServerAPI sapi, SeasonalRivers sr, BlockPos p)
        {
            if (sr.Model == null) return TextCommandResult.Error("Not ready");
            SeasonPhase ph = sr.Model.PhaseAt(p);
            float rel = sr.Model.SeasonRel(p, sapi.World.Calendar.TotalDays);
            string s = string.Format("Day {0:0.0}, year {1:0.00}. Rivers here: {2} (speed shift {3}). Catchment snow {4:0} mm, melt {5:0.0} mm/day, rainfall {6:0.00}.{7}",
                sapi.World.Calendar.TotalDays, rel, ph.Name, ph.Shift, ph.Snow, ph.Melt, ph.Rain, sr.Model.Override.HasValue ? " (set by command)" : "");
            int cs = GlobalConstants.ChunkSize, fp = 0;
            var seen = new HashSet<long>();
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    var d = sr.DataAt(p.X / cs + dx, p.Z / cs + dz);
                    if (d == null) continue;
                    fp += d.Floodplain.Count;
                    foreach (var w in d.Systems)
                    {
                        if (!seen.Add(w.Key)) continue;
                        var st = sr.StateOf(w);
                        s += string.Format("\nWash ({0}) ending at x={1} z={2}: {3}, {4}.", w.Melt ? "snowmelt" : "dry", w.EndX, w.EndZ, st.Wet ? "running " + RiverIce.TierCode(st.Tier) : "dry", st.Why);
                    }
                }
            s += "\nFloodplain cells within 2 chunks: " + fp + ".";
            return TextCommandResult.Success(s);
        }

        static TextCommandResult Test(ICoreServerAPI sapi, SeasonalRivers sr, BlockPos p, int radius)
        {
            var gen = sapi.ModLoader.GetModSystem<RiverWorldgen>();
            if (gen == null || !gen.EnsureInit() || sr.Model == null) return TextCommandResult.Error("World generator not ready");
            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            var washes = new List<RiverWorldgen.Sample>();
            var systems = new List<WashSystem>();
            gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, lakes);
            gen.CollectWashes(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, washes, lakes, systems);

            RiverWorldgen.Sample? river = Nearest(samples, p, s => !s.Salt && s.Width >= 5 && s.Y >= sapi.World.SeaLevel);
            RiverWorldgen.Sample? wash = Nearest(washes, p, s => s.Wash > 0 && !systems[s.Wash - 1].Melt && s.Y >= sapi.World.SeaLevel)
                ?? Nearest(washes, p, s => s.Wash > 0 && s.Y >= sapi.World.SeaLevel);
            if (river == null && wash == null) return TextCommandResult.Success("No wide river or wash planned within " + radius + " blocks.");

            int cs = GlobalConstants.ChunkSize;
            var cols = new List<Vec2i>();
            void Around(RiverWorldgen.Sample? s)
            {
                if (s == null) return;
                int cx = (int)s.Value.X / cs, cz = (int)s.Value.Z / cs;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        var c = new Vec2i(cx + dx, cz + dz);
                        if (!cols.Exists(o => o.X == c.X && o.Y == c.Y)) cols.Add(c);
                    }
            }
            Around(river);
            Around(wash);
            int pending = cols.Count;
            foreach (var c in cols)
            {
                sapi.WorldManager.LoadChunkColumnPriority(c.X, c.Y, new ChunkLoadOptions
                {
                    KeepLoaded = true,
                    OnLoaded = () =>
                    {
                        if (--pending > 0) return;
                        string result;
                        try { result = RunPhases(sapi, sr, gen, cols, river, wash); }
                        catch (Exception e) { result = "FAILED: " + e; }
                        foreach (string line in result.Split('\n')) sapi.Logger.Notification("[rivercurrents] /riverseason test: " + line);
                    }
                });
            }
            return TextCommandResult.Success(string.Format("Loading {0} chunk columns: river at {1}, wash at {2}. Results go to the server log as '[rivercurrents] /riverseason test'.",
                cols.Count, river == null ? "none" : (int)river.Value.X + "," + (int)river.Value.Z, wash == null ? "none" : (int)wash.Value.X + "," + (int)wash.Value.Z));
        }

        static RiverWorldgen.Sample? Nearest(List<RiverWorldgen.Sample> list, BlockPos p, System.Func<RiverWorldgen.Sample, bool> ok)
        {
            RiverWorldgen.Sample? best = null;
            double bestD = double.MaxValue;
            foreach (var s in list)
            {
                if (!ok(s)) continue;
                double d = (s.X - p.X) * (s.X - p.X) + (s.Z - p.Z) * (s.Z - p.Z);
                if (d < bestD) { bestD = d; best = s; }
            }
            return best;
        }

        static string RunPhases(ICoreServerAPI sapi, SeasonalRivers sr, RiverWorldgen gen, List<Vec2i> cols, RiverWorldgen.Sample? river, RiverWorldgen.Sample? wash)
        {
            var lines = new List<string>();
            var ba = sapi.World.BlockAccessor;
            int cs = GlobalConstants.ChunkSize;
            int fpCells = 0, washCells = 0, systems = 0;
            var data = new List<(Vec2i c, SeasonData d)>();
            foreach (var c in cols)
            {
                var d = sr.DataAt(c.X, c.Y);
                if (d == null) continue;
                data.Add((c, d));
                fpCells += d.Floodplain.Count;
                washCells += d.Washes.Count;
                systems += d.Systems.Count;
            }
            lines.Add(string.Format("{0} columns loaded; floodplain cells {1}, wash cells {2}, wash systems {3}.", data.Count, fpCells, washCells, systems));

            string Census()
            {
                var total = new SortedDictionary<string, int>();
                foreach (var (c, _) in data)
                {
                    foreach (string kv in sr.Census(c.X, c.Y).Split(' '))
                    {
                        var parts = kv.Split('=');
                        if (parts.Length != 2) continue;
                        total.TryGetValue(parts[0], out int n);
                        total[parts[0]] = n + int.Parse(parts[1]);
                    }
                }
                var sb = new List<string>();
                foreach (var kv in total) sb.Add(kv.Key + "=" + kv.Value);
                return sb.Count == 0 ? "none" : string.Join(" ", sb);
            }
            int Run()
            {
                int n = 0;
                foreach (var (c, _) in data) n += sr.Reconcile(c.X, c.Y, true);
                return n;
            }

            // Fragile things on the first floodplain cells: a crop, a lit torch, a stone (a solid block that must stay), a dropped item.
            BlockPos crop = null, torch = null, stone = null, item = null;
            var fpPos = new List<BlockPos>();
            foreach (var (c, d) in data)
                foreach (int packed in d.Floodplain)
                {
                    int idx = packed & 0x3FF, top = packed >> 10;
                    var pos = new BlockPos(c.X * cs + idx % cs, top + 1, c.Y * cs + idx / cs, 0);
                    if (ba.GetBlock(pos, BlockLayersAccess.Solid).Id == 0 && ba.GetBlock(pos.DownCopy(), BlockLayersAccess.Solid).SideSolid[BlockFacing.UP.Index]) fpPos.Add(pos);
                }
            if (fpPos.Count >= 4)
            {
                crop = fpPos[0]; torch = fpPos[fpPos.Count / 3]; stone = fpPos[2 * fpPos.Count / 3]; item = fpPos[fpPos.Count - 1];
                Set(sapi, crop, "crop-carrot-3");
                Set(sapi, torch, "torch-basic-lit-up");
                Set(sapi, stone, "cobblestone-granite");
                var flint = sapi.World.GetItem(new AssetLocation("game", "flint"));
                if (flint != null) sapi.World.SpawnItemEntity(new ItemStack(flint), item.ToVec3d().Add(0.5, 0.1, 0.5));
            }
            string Show(BlockPos b) => b == null ? "-" : ba.GetBlock(b, BlockLayersAccess.Solid).Code.ToShortString() + (ba.GetBlock(b, BlockLayersAccess.Fluid).Id != 0 ? "+" + ba.GetBlock(b, BlockLayersAccess.Fluid).Code.Path : "");

            var before = sr.Model.Override;
            sr.ClearForced();
            foreach (var (name, phase) in new[] { ("normal", "normal"), ("flood", "flood"), ("low", "low"), ("high", "high"), ("slow", "slow"), ("normal again", "normal") })
            {
                sr.Model.Override = Parse(phase);
                int n = Run();
                lines.Add(string.Format("{0}: changed {1}; {2}", name, n, Census()));
                if (name == "flood" && crop != null)
                {
                    int items = sapi.World.GetEntitiesAround(item.ToVec3d().Add(0.5, 0.5, 0.5), 2, 2, e => e is EntityItem).Length;
                    lines.Add(string.Format("  after the flood: crop cell {0}, torch cell {1}, cobblestone cell {2}, items left at the item cell {3}", Show(crop), Show(torch), Show(stone), items));
                }
            }

            // Washes.
            foreach (var (c, d) in data) foreach (var s in d.Systems) if (!s.Melt) sr.ForceFlash(s);
            int f1 = Run();
            lines.Add(string.Format("flash flood: changed {0}; {1}", f1, Census()));
            sr.ClearForced();
            int f2 = Run();
            lines.Add(string.Format("flash flood over: changed {0}; {1}", f2, Census()));

            sr.Model.Override = before;
            int a = Run();
            var at = river != null ? new BlockPos((int)river.Value.X, river.Value.Y, (int)river.Value.Z, 0) : new BlockPos((int)wash.Value.X, wash.Value.Y, (int)wash.Value.Z, 0);
            lines.Add(string.Format("auto (today's climate, {0}): changed {1}; {2}", sr.Model.PhaseAt(at).Name, a, Census()));
            lines.Add("year at the river: " + string.Join(" | ", sr.Model.Year(at)));
            var shown = new HashSet<long>();
            foreach (var (c, d) in data)
                foreach (var s in d.Systems)
                {
                    if (!shown.Add(s.Key)) continue;
                    var st = sr.StateOf(s);
                    lines.Add(string.Format("wash system {0} ({1}) ending at {2},{3}: {4}, {5}", s.Key, s.Melt ? "snowmelt" : "dry", s.EndX, s.EndZ, st.Wet ? "running" : "dry", st.Why));
                }
            lines.Add("stats: " + Stats(sr, gen));
            return string.Join("\n", lines);
        }

        static void Set(ICoreServerAPI sapi, BlockPos pos, string code)
        {
            Block b = sapi.World.GetBlock(new AssetLocation("game", code));
            if (b != null) sapi.World.BlockAccessor.SetBlock(b.Id, pos);
        }
    }
}

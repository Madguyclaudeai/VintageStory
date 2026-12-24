using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using OverhaulCore.Routing;

namespace RiverCurrents.Worldgen
{
    /// <summary>
    /// <c>/rivergen near|probe|map</c>: find the nearest planned river, compare the terrain estimate with real terrain,
    /// and draw the planned network around you as a PNG.
    /// </summary>
    public static class WorldgenCommands
    {
        public static void Register(ICoreServerAPI sapi, RiverWorldgen gen)
        {
            var parsers = sapi.ChatCommands.Parsers;
            sapi.ChatCommands.Create("rivergen")
                .WithDescription("River generator tools: near, probe, map")
                .RequiresPrivilege(Privilege.controlserver)
                .BeginSubCommand("near")
                    .WithDescription("Nearest planned river to you")
                    .WithArgs(parsers.OptionalInt("radius", 1500))
                    .HandleWith(args => Near(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 4000)))
                .EndSubCommand()
                .BeginSubCommand("probe")
                    .WithDescription("Compare the terrain estimate rivers are planned on with the real terrain around you")
                    .WithArgs(parsers.OptionalInt("chunks", 4))
                    .HandleWith(args => Probe(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 1, 12)))
                .EndSubCommand()
                .BeginSubCommand("test")
                    .WithDescription("Generate the chunks around the nearest planned river and report what was carved (works from the console)")
                    .WithArgs(parsers.OptionalInt("radius", 3000))
                    .HandleWith(args => Test(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 4000)))
                .EndSubCommand()
                .BeginSubCommand("pools")
                    .WithDescription("Generate round the nearest plunge pool, bend pool and oxbow and log their water columns (works from the console)")
                    .WithArgs(parsers.OptionalInt("radius", 3000))
                    .HandleWith(args => Pools(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 4000)))
                .EndSubCommand()
                .BeginSubCommand("survey")
                    .WithDescription("Sizes and speeds of the planned rivers around you: flow and width spread, the widest river and the nearest mountain stream (works from the console)")
                    .WithArgs(parsers.OptionalInt("radius", 4000))
                    .HandleWith(args => Survey(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 256, 20000)))
                .EndSubCommand()
                .BeginSubCommand("agree")
                    .WithDescription("Load round the widest river (or the one at x z) and check that the runtime speed rules give every river block the speed worldgen gave it")
                    .WithArgs(parsers.OptionalInt("radius", 12000), parsers.OptionalInt("x", 0), parsers.OptionalInt("z", 0))
                    .HandleWith(args => Agree(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 64, 20000), (int)args[1], (int)args[2]))
                .EndSubCommand()
                .BeginSubCommand("continents")
                    .WithDescription("Count great rivers (48+ and 64+ wide) on each landmass of a World Layout planet from the plan alone; optional map of one landmass (runs in the background, result in the server log)")
                    .WithArgs(parsers.OptionalInt("landmass", -1), parsers.OptionalInt("map", -1))
                    .HandleWith(args =>
                    {
                        if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
                        int only = (int)args[0], map = (int)args[1];
                        System.Threading.Tasks.Task.Run(() =>
                        {
                            try { GreatRiverCensus.Run(sapi, gen, only, map); }
                            catch (Exception e) { sapi.Logger.Error("[rivercurrents] /rivergen continents failed: {0}", e); }
                        });
                        return TextCommandResult.Success("Counting great rivers in the background; the result goes to the server log as '[rivercurrents] /rivergen continents'.");
                    })
                .EndSubCommand()
                .BeginSubCommand("stats")
                    .WithDescription("What the river generator has done since the server started")
                    .HandleWith(args =>
                    {
                        string t = string.Format("River worldgen since start: {0} chunk columns seen, {1} before the generator was ready, {2} with a river nearby, {3} river columns carved, {4} errors.{5}",
                            gen.StatChunks, gen.StatNotReady, gen.StatWithRivers, gen.StatColumnsCarved, gen.StatErrors,
                            gen.LastError != null ? " Last error: " + gen.LastError.Split('\n')[0] : "");
                        t += string.Format(" Pools: {0} plunge pool columns, {1} bend pool columns, {2} oxbow lake columns ({3} oxbows planned; columns left out: {4} too near a river, {5} ground too low).", gen.StatPoolColumns, gen.StatBendPoolColumns, gen.StatOxbowColumns, gen.StatOxbowsPlanned, gen.StatOxbowNearRiver, gen.StatOxbowLowGround);
                        t += string.Format(" Washes: {0} cells, {1} joined to lakes they run into.", gen.StatWashCells, gen.StatWashJoined);
                        t += string.Format(" Widest river carved: {0}. Gorges: {1}.", gen.StatWidest, gen.StatGorges);
                        sapi.Logger.Notification("[rivercurrents] " + t);
                        return TextCommandResult.Success(t);
                    })
                .EndSubCommand()
                .BeginSubCommand("map")
                    .WithDescription("Draw the planned rivers and estimated terrain around you to a PNG in the game's data folder")
                    .WithArgs(parsers.OptionalInt("radius", 2048), parsers.OptionalInt("blocksPerPixel", 4))
                    .HandleWith(args => Map(sapi, gen, Where(sapi, args), GameMath.Clamp((int)args[0], 128, 8192), GameMath.Clamp((int)args[1], 1, 32)))
                .EndSubCommand();
        }

        /// <summary>The player's position, or the world spawn when run from the server console.</summary>
        static BlockPos Where(ICoreServerAPI sapi, TextCommandCallingArgs args)
            => args.Caller.Player?.Entity?.Pos.AsBlockPos ?? sapi.World.DefaultSpawnPosition.AsBlockPos;

        static TextCommandResult Near(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, lakes);
            if (samples.Count == 0) return TextCommandResult.Success("No river planned within " + radius + " blocks.");
            RiverWorldgen.Sample best = default;
            double bestD = double.MaxValue;
            foreach (var s in samples)
            {
                double d = Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Z - p.Z) * (s.Z - p.Z));
                if (d < bestD) { bestD = d; best = s; }
            }
            int sx = (int)best.X, sz = (int)best.Z;
            var spawn = sapi.World.DefaultSpawnPosition.AsBlockPos;
            return TextCommandResult.Success(string.Format(
                "Nearest river: {0:0} blocks away at x={1} z={2} (relative to spawn {3}, {4}), water surface y={5}, width {6:0}{7}. {8} centre-line samples and {9} lakes within {10} blocks. Teleport: /tp ={1} {11} ={2}",
                bestD, sx, sz, sx - spawn.X, sz - spawn.Z, best.Y, best.Width, best.Salt ? ", estuary" : "", samples.Count, lakes.Count, radius, best.Y + 3));
        }

        static TextCommandResult Survey(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, lakes);
            samples.RemoveAll(s => Math.Abs(s.X - p.X) > radius || Math.Abs(s.Z - p.Z) > radius);
            if (samples.Count == 0) return TextCommandResult.Success("No river planned within " + radius + " blocks.");
            // Samples are about half a block apart along each river, so counts of samples are river lengths x 2.
            int[] volBins = { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, int.MaxValue };
            var volLen = new double[volBins.Length];
            int[] widthBins = { 2, 4, 8, 16, 32, 48, 64, 80, int.MaxValue };
            var widthLen = new double[widthBins.Length];
            var tierLen = new double[4];
            int maxVol = 0, gorge = 0;
            RiverWorldgen.Sample widest = samples[0], stream = default, high = default;
            double streamD = double.MaxValue;
            int highY = int.MinValue;
            foreach (var s in samples)
            {
                for (int i = 0; i < volBins.Length; i++) if (s.Volume <= volBins[i]) { volLen[i] += 0.5; break; }
                for (int i = 0; i < widthBins.Length; i++) if (s.Width <= widthBins[i]) { widthLen[i] += 0.5; break; }
                tierLen[(int)(s.Rapids ? RiverTier.Rapids : s.Tier)] += 0.5;
                if (s.Gorge) gorge++;
                maxVol = Math.Max(maxVol, s.Volume);
                if (s.Width > widest.Width && !s.Salt) widest = s;
                if ((s.Rapids || s.Tier == RiverTier.Rapids) && s.Width <= 5 && !s.Salt)
                {
                    double d = (s.X - p.X) * (s.X - p.X) + (s.Z - p.Z) * (s.Z - p.Z);
                    if (d < streamD) { streamD = d; stream = s; }
                    if (s.Y > highY) { highY = s.Y; high = s; }
                }
            }
            var sb = new System.Text.StringBuilder();
            sb.AppendFormat("River survey within {0} blocks of {1} {2}: {3:0} blocks of river, largest flow {4} springs.", radius, p.X, p.Z, samples.Count * 0.5, maxVol);
            sb.Append(" Length by flow (springs up to):");
            for (int i = 0; i < volBins.Length; i++) if (volLen[i] > 0) sb.AppendFormat(" {0}={1:0}", volBins[i] == int.MaxValue ? "more" : volBins[i].ToString(), volLen[i]);
            sb.Append(". Length by width (up to):");
            for (int i = 0; i < widthBins.Length; i++) if (widthLen[i] > 0) sb.AppendFormat(" {0}={1:0}", widthBins[i] == int.MaxValue ? "more" : widthBins[i].ToString(), widthLen[i]);
            sb.AppendFormat(". Length by speed: rapids {0:0}, calm {1:0}, slow {2:0}. Gorge length {3:0}.", tierLen[0], tierLen[1], tierLen[2] + tierLen[3], gorge * 0.5);
            sb.AppendFormat(" Widest: {0:0} wide, flow {1}, at ={2} {3} ={4} ({5}).", widest.Width, widest.Volume, (int)widest.X, widest.Y, (int)widest.Z, widest.Tier.ToString().ToLowerInvariant());
            if (streamD < double.MaxValue)
                sb.AppendFormat(" Nearest mountain stream: {0:0} wide at ={1} {2} ={3}. Highest: {4:0} wide at ={5} {6} ={7}.", stream.Width, (int)stream.X, stream.Y, (int)stream.Z,
                    high.Width, (int)high.X, high.Y, (int)high.Z);
            string t = sb.ToString();
            sapi.Logger.Notification("[rivercurrents] " + t);
            return TextCommandResult.Success(t);
        }

        static TextCommandResult Agree(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius, int atX, int atZ)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            int bx = atX, bz = atZ;
            if (atX == 0 && atZ == 0)
            {
                var samples = new List<RiverWorldgen.Sample>();
                gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, new List<RiverWorldgen.Lake>());
                samples.RemoveAll(s => s.Salt || Math.Abs(s.X - p.X) > radius || Math.Abs(s.Z - p.Z) > radius);
                if (samples.Count == 0) return TextCommandResult.Success("No river planned within " + radius + " blocks.");
                var w = samples[0];
                foreach (var s in samples) if (s.Width > w.Width) w = s;
                bx = (int)w.X; bz = (int)w.Z;
            }
            int cs = GlobalConstants.ChunkSize, cx = bx / cs, cz = bz / cs, r = 3;
            sapi.WorldManager.LoadChunkColumnPriority(cx - r, cz - r, cx + r, cz + r, new ChunkLoadOptions
            {
                OnLoaded = () =>
                {
                    var ba = sapi.World.BlockAccessor;
                    var pos = new BlockPos(0);
                    int cols = 0, planned = 0, agree = 0, keep = 0, maxDepth = 0;
                    var differ = new SortedDictionary<string, int>();
                    int maxY = sapi.WorldManager.MapSizeY - 2;
                    for (int x = (cx - r) * cs; x < (cx + r + 1) * cs; x++)
                        for (int z = (cz - r) * cs; z < (cz + r + 1) * cs; z++)
                        {
                            // Top river block of the column.
                            int top = -1;
                            for (int y = Math.Min(maxY, sapi.World.SeaLevel + 120); y > 2; y--)
                            {
                                pos.Set(x, y, z);
                                if (RiverFlow.IsRiver(ba.GetBlock(pos, BlockLayersAccess.Fluid))) { top = y; break; }
                            }
                            if (top < 0) continue;
                            cols++;
                            int depth = 0;
                            pos.Set(x, top, z);
                            while (depth < 20 && RiverFlow.IsRiver(ba.GetBlock(pos, BlockLayersAccess.Fluid))) { depth++; pos.Y--; }
                            maxDepth = Math.Max(maxDepth, depth);
                            pos.Set(x, top, z);
                            Block b = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                            if (ReachMap.At(ba, pos).Present) planned++;
                            if (Ford.IsFord(b)) continue;
                            var want = RiverRules.TierFor(ba, pos, b, RiverFlow.FlowOf(b));
                            var have = RiverRules.TierOfBlock(b);
                            if (want == null) keep++;
                            else if (want.Value == have) agree++;
                            else
                            {
                                string k = have.ToString().ToLowerInvariant() + " to " + want.Value.ToString().ToLowerInvariant();
                                differ[k] = differ.GetValueOrDefault(k) + 1;
                            }
                        }
                    string t = string.Format("/rivergen agree at {0} {1}: {2} river columns ({3} in the reach map), deepest {4}. Runtime speed agrees on {5}, keeps {6} (width not measurable), would change {7}: {8}",
                        bx, bz, cols, planned, maxDepth, agree, keep, cols - agree - keep, string.Join(", ", System.Linq.Enumerable.Select(differ, d => d.Key + " " + d.Value)));
                    sapi.Logger.Notification("[rivercurrents] " + t);
                }
            });
            return TextCommandResult.Success(string.Format("Loading 7x7 chunk columns round {0} {1}; the result goes to the server log as '[rivercurrents] /rivergen agree'.", bx, bz));
        }

        static TextCommandResult Test(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, lakes);
            if (samples.Count == 0) return TextCommandResult.Success("No river planned within " + radius + " blocks.");
            RiverWorldgen.Sample best = default;
            double bestD = double.MaxValue;
            foreach (var s in samples)
            {
                if (s.Salt) continue;
                double d = Math.Sqrt((s.X - p.X) * (s.X - p.X) + (s.Z - p.Z) * (s.Z - p.Z));
                if (d < bestD) { bestD = d; best = s; }
            }
            int cs = GlobalConstants.ChunkSize;
            int bx = (int)best.X, bz = (int)best.Z, cx = bx / cs, cz = bz / cs;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int pending = 25;
            for (int dx = -2; dx <= 2; dx++)
                for (int dz = -2; dz <= 2; dz++)
                {
                    sapi.WorldManager.LoadChunkColumnPriority(cx + dx, cz + dz, new ChunkLoadOptions
                    {
                        OnLoaded = () =>
                        {
                            if (--pending > 0) return;
                            sapi.Logger.Notification("[rivercurrents] /rivergen test: " + Inspect(sapi, best, bx, bz, watch.ElapsedMilliseconds)
                                + string.Format(" Generator: {0} columns seen, {1} not ready, {2} with rivers, {3} carved, {4} errors{5}",
                                    gen.StatChunks, gen.StatNotReady, gen.StatWithRivers, gen.StatColumnsCarved, gen.StatErrors,
                                    gen.LastError != null ? ": " + gen.LastError.Split('\n')[0] : "."));
                        }
                    });
                }
            return TextCommandResult.Success(string.Format("Loading 5x5 chunk columns around the river at x={0} z={1} (planned surface y={2}, width {3:0}); the result goes to the server log as '[rivercurrents] /rivergen test'.", bx, bz, best.Y, best.Width));
        }

        static TextCommandResult Pools(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            gen.Collect(p.X - radius, p.Z - radius, p.X + radius, p.Z + radius, samples, lakes);
            var targets = new List<(string name, int x, int z, int y)>();
            RiverWorldgen.Sample? Near(System.Func<RiverWorldgen.Sample, bool> ok)
            {
                RiverWorldgen.Sample? best = null; double bd = double.MaxValue;
                foreach (var s in samples)
                {
                    if (!ok(s)) continue;
                    double d = (s.X - p.X) * (s.X - p.X) + (s.Z - p.Z) * (s.Z - p.Z);
                    if (d < bd) { bd = d; best = s; }
                }
                return best;
            }
            var plunge = Near(s => s.PoolDepth > 0 && !s.Salt && s.Y >= sapi.World.SeaLevel);
            if (plunge != null) targets.Add(("plunge pool", (int)plunge.Value.X, (int)plunge.Value.Z, plunge.Value.Y));
            var bend = Near(s => s.Outside != 0 && !s.Salt && s.Y >= sapi.World.SeaLevel);
            if (bend != null)
            {
                // A point on the outside of the bend, a third of the way out from the centre line.
                var b = bend.Value;
                float nx = -b.Tz * b.Outside, nz = b.Tx * b.Outside;
                targets.Add(("bend pool", (int)Math.Floor(b.X + nx * b.Width / 4f), (int)Math.Floor(b.Z + nz * b.Width / 4f), b.Y));
            }
            RiverWorldgen.Lake? ox = null; double od = double.MaxValue;
            foreach (var l in lakes)
            {
                if (l.Ring <= 0) continue;
                double d = (l.X - p.X) * (l.X - p.X) + (l.Z - p.Z) * (l.Z - p.Z);
                if (d < od) { od = d; ox = l; }
            }
            if (ox != null)
            {
                // The far side of the crescent, away from the river.
                var l = ox.Value;
                targets.Add(("oxbow", (int)Math.Floor(l.X - l.OpenX * l.Radius), (int)Math.Floor(l.Z - l.OpenZ * l.Radius), l.Y));
            }
            if (targets.Count == 0) return TextCommandResult.Success("No pools planned within " + radius + " blocks.");
            int cs = GlobalConstants.ChunkSize;
            foreach (var t in targets)
            {
                int pending = 9;
                for (int dx = -1; dx <= 1; dx++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        sapi.WorldManager.LoadChunkColumnPriority(t.x / cs + dx, t.z / cs + dz, new ChunkLoadOptions
                        {
                            KeepLoaded = true,
                            OnLoaded = () =>
                            {
                                if (--pending > 0) return;
                                var ba = sapi.World.BlockAccessor;
                                var lines = new List<string>();
                                var pos = new BlockPos(0);
                                for (int y = t.y + 2; y >= t.y - 6; y--)
                                {
                                    pos.Set(t.x, y, t.z);
                                    Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
                                    Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                                    lines.Add(string.Format("y{0}: {1}{2}", y, solid.Id == 0 ? "air" : solid.Code.ToShortString(), fluid.Id == 0 ? "" : " + " + fluid.Code.ToShortString()));
                                }
                                // Slow or still water and rapids within 10 blocks (what a fishing spot looks for).
                                int slow = 0, rapids = 0;
                                for (int x = t.x - 10; x <= t.x + 10; x++)
                                    for (int z = t.z - 10; z <= t.z + 10; z++)
                                        for (int y = t.y - 6; y <= t.y + 1; y++)
                                        {
                                            pos.Set(x, y, z);
                                            Block f = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                                            if (f.Id == 0) continue;
                                            string c = f.Code.Path;
                                            if (c.StartsWith("riverslow") || c.Contains("-still-")) slow++;
                                            if (c.StartsWith("riverrapids")) rapids++;
                                        }
                                int deepest = 0, dx0 = 0, dz0 = 0;
                                for (int x = t.x - 6; x <= t.x + 6; x++)
                                    for (int z = t.z - 6; z <= t.z + 6; z++)
                                    {
                                        int dep = 0;
                                        for (int y = t.y + 1; y >= t.y - 8; y--)
                                        {
                                            pos.Set(x, y, z);
                                            Block f = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                                            if (f.Id != 0 && !f.Code.Path.StartsWith("riverflood")) dep++;
                                            else if (dep > 0) break;
                                        }
                                        if (dep > deepest) { deepest = dep; dx0 = x - t.x; dz0 = z - t.z; }
                                    }
                                sapi.Logger.Notification(string.Format("[rivercurrents] /rivergen pools: {0} at x={1} z={2}: {3}. Within 10 blocks: {4} slow or still water blocks, {5} rapids blocks. Deepest water within 6 blocks: {6} (at {7},{8} from here).",
                                    t.name, t.x, t.z, string.Join("; ", lines), slow, rapids, deepest, dx0, dz0));
                            }
                        });
                    }
            }
            return TextCommandResult.Success("Loading round " + targets.Count + " pools; results go to the server log as '[rivercurrents] /rivergen pools'.");
        }

        static string Inspect(ICoreServerAPI sapi, RiverWorldgen.Sample s, int x, int z, long ms)
        {
            var ba = sapi.World.BlockAccessor;
            var lines = new List<string>();
            var pos = new BlockPos(0);
            for (int y = s.Y + 3; y >= s.Y - 4; y--)
            {
                pos.Set(x, y, z);
                Block solid = ba.GetBlock(pos, BlockLayersAccess.Solid);
                Block fluid = ba.GetBlock(pos, BlockLayersAccess.Fluid);
                lines.Add(string.Format("y{0}: {1}{2}", y, solid.Id == 0 ? "air" : solid.Code.ToShortString(), fluid.Id == 0 ? "" : " + " + fluid.Code.ToShortString()));
            }
            // Count river blocks in the centre chunk column's surface band.
            int river = 0, cs = GlobalConstants.ChunkSize;
            int x0 = x / cs * cs, z0 = z / cs * cs;
            for (int lx = 0; lx < cs; lx++)
                for (int lz = 0; lz < cs; lz++)
                    for (int y = s.Y - 3; y <= s.Y; y++)
                    {
                        pos.Set(x0 + lx, y, z0 + lz);
                        if (RiverFlow.IsRiver(ba.GetBlock(pos, BlockLayersAccess.Fluid))) river++;
                    }
            return string.Format("25 columns loaded in {0} ms. Centre column at x={1} z={2}, planned surface y={3}: {4}. River blocks in that chunk column: {5}.",
                ms, x, z, s.Y, string.Join("; ", lines), river);
        }

        static TextCommandResult Probe(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int chunkRadius)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            int cs = GlobalConstants.ChunkSize;
            int ccx = p.X / cs, ccz = p.Z / cs;
            var diffs = new List<double>();
            for (int dx = -chunkRadius; dx <= chunkRadius; dx++)
                for (int dz = -chunkRadius; dz <= chunkRadius; dz++)
                {
                    var mc = sapi.WorldManager.GetMapChunk(ccx + dx, ccz + dz);
                    if (mc == null) continue;
                    for (int k = 0; k < 4; k++)
                    {
                        int lx = (k % 2) * 16 + 8, lz = (k / 2) * 16 + 8;
                        int real = mc.WorldGenTerrainHeightMap[lz * cs + lx];
                        float est = gen.Terrain.Height((ccx + dx) * cs + lx, (ccz + dz) * cs + lz);
                        diffs.Add(real - est);
                    }
                }
            if (diffs.Count == 0) return TextCommandResult.Error("No loaded chunks around you");
            double mean = 0, abs = 0, min = double.MaxValue, max = double.MinValue;
            foreach (var d in diffs) { mean += d; abs += Math.Abs(d); min = Math.Min(min, d); max = Math.Max(max, d); }
            mean /= diffs.Count; abs /= diffs.Count;
            double var = 0;
            foreach (var d in diffs) var += (d - mean) * (d - mean);
            double sd = Math.Sqrt(var / diffs.Count);
            string text = string.Format("Terrain estimate vs real ground, {0} points: real minus estimate mean {1:0.0}, mean abs {2:0.0}, sd {3:0.0}, min {4:0}, max {5:0}. Sea level {6}.",
                diffs.Count, mean, abs, sd, min, max, sapi.World.SeaLevel);
            return TextCommandResult.Success(text);
        }

        static TextCommandResult Map(ICoreServerAPI sapi, RiverWorldgen gen, BlockPos p, int radius, int bpp)
        {
            if (!gen.EnsureInit()) return TextCommandResult.Error("World generator not ready");
            int size = 2 * radius / bpp;
            if (size > 4096) return TextCommandResult.Error("Map too large; use a bigger blocks-per-pixel");
            var rgb = new byte[size * size * 3];
            int sea = sapi.World.SeaLevel;
            int x0 = p.X - radius, z0 = p.Z - radius;
            // Terrain shading from the estimate (sampled every 4 pixels to keep it quick).
            int step = Math.Max(1, 16 / bpp);
            for (int py = 0; py < size; py += step)
                for (int px = 0; px < size; px += step)
                {
                    float h = gen.Terrain.Height(x0 + px * bpp, z0 + py * bpp);
                    byte r, g, b;
                    if (gen.Terrain.IsSea(x0 + px * bpp, z0 + py * bpp, h)) { r = 30; g = 60; b = (byte)GameMath.Clamp(120 + (h - sea) * 2, 60, 160); }
                    else { int v = GameMath.Clamp((int)(80 + (h - sea) * 1.6f), 60, 250); r = (byte)(v * 0.75); g = (byte)v; b = (byte)(v * 0.55); }
                    for (int yy = py; yy < Math.Min(size, py + step); yy++)
                        for (int xx = px; xx < Math.Min(size, px + step); xx++)
                        {
                            int i = (yy * size + xx) * 3;
                            rgb[i] = r; rgb[i + 1] = g; rgb[i + 2] = b;
                        }
                }

            var samples = new List<RiverWorldgen.Sample>();
            var lakes = new List<RiverWorldgen.Lake>();
            gen.Collect(x0, z0, x0 + 2 * radius, z0 + 2 * radius, samples, lakes);
            foreach (var s in samples)
            {
                int w = Math.Max(1, (int)(s.Width / bpp));
                for (int oy = -w / 2; oy <= w / 2; oy++)
                    for (int ox = -w / 2; ox <= w / 2; ox++)
                    {
                        int px = (int)((s.X - x0) / bpp) + ox, py = (int)((s.Z - z0) / bpp) + oy;
                        if (px < 0 || py < 0 || px >= size || py >= size) continue;
                        int i = (py * size + px) * 3;
                        rgb[i] = (byte)(s.Rapids ? 255 : s.Salt ? 0 : 20);
                        rgb[i + 1] = (byte)(s.Rapids ? 255 : s.Salt ? 200 : 90);
                        rgb[i + 2] = (byte)(s.Rapids ? 255 : 255);
                    }
            }
            foreach (var l in lakes)
            {
                int r = Math.Max(1, (int)(l.Radius / bpp));
                for (int oy = -r; oy <= r; oy++)
                    for (int ox = -r; ox <= r; ox++)
                    {
                        if (ox * ox + oy * oy > r * r) continue;
                        int px = (int)((l.X - x0) / bpp) + ox, py = (int)((l.Z - z0) / bpp) + oy;
                        if (px < 0 || py < 0 || px >= size || py >= size) continue;
                        int i = (py * size + px) * 3;
                        rgb[i] = 60; rgb[i + 1] = 120; rgb[i + 2] = 255;
                    }
            }
            // You are here: red cross.
            for (int k = -6; k <= 6; k++)
            {
                Plot(rgb, size, size / 2 + k, size / 2, 255, 0, 0);
                Plot(rgb, size, size / 2, size / 2 + k, 255, 0, 0);
            }

            string dir = sapi.GetOrCreateDataPath("RiverCurrents");
            string file = Path.Combine(dir, string.Format("rivermap-{0}-{1}.png", p.X, p.Z));
            File.WriteAllBytes(file, Png(size, size, rgb));
            return TextCommandResult.Success(string.Format("Wrote {0} ({1}x{1} px, {2} blocks per pixel, north up). {3} river samples, {4} lakes. Light blue = river, white = rapids, cyan = estuary, blue disc = lake.",
                file, size, bpp, samples.Count, lakes.Count));
        }

        static void Plot(byte[] rgb, int size, int x, int y, byte r, byte g, byte b)
        {
            if (x < 0 || y < 0 || x >= size || y >= size) return;
            int i = (y * size + x) * 3;
            rgb[i] = r; rgb[i + 1] = g; rgb[i + 2] = b;
        }

        // Minimal PNG writer (8-bit RGB, no filter).
        internal static byte[] Png(int w, int h, byte[] rgb)
        {
            using var ms = new MemoryStream();
            ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });
            var ihdr = new byte[13];
            WriteBE(ihdr, 0, w); WriteBE(ihdr, 4, h);
            ihdr[8] = 8; ihdr[9] = 2; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
            Chunk(ms, "IHDR", ihdr);
            using (var raw = new MemoryStream())
            {
                using (var z = new ZLibStream(raw, CompressionLevel.Fastest, true))
                {
                    for (int y = 0; y < h; y++)
                    {
                        z.WriteByte(0);
                        z.Write(rgb, y * w * 3, w * 3);
                    }
                }
                Chunk(ms, "IDAT", raw.ToArray());
            }
            Chunk(ms, "IEND", Array.Empty<byte>());
            return ms.ToArray();
        }

        static void WriteBE(byte[] b, int o, int v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static uint[] crcTable;

        static void Chunk(Stream s, string type, byte[] data)
        {
            var len = new byte[4]; WriteBE(len, 0, data.Length); s.Write(len);
            var t = System.Text.Encoding.ASCII.GetBytes(type);
            s.Write(t); s.Write(data);
            uint crc = Crc(Crc(0xffffffff, t), data) ^ 0xffffffff;
            var c = new byte[4]; WriteBE(c, 0, (int)crc); s.Write(c);
        }

        static uint Crc(uint crc, byte[] data)
        {
            if (crcTable == null)
            {
                crcTable = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xedb88320 ^ (c >> 1) : c >> 1;
                    crcTable[n] = c;
                }
            }
            foreach (byte b in data) crc = crcTable[(crc ^ b) & 0xff] ^ (crc >> 8);
            return crc;
        }
    }
}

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
                .BeginSubCommand("stats")
                    .WithDescription("What the river generator has done since the server started")
                    .HandleWith(args =>
                    {
                        string t = string.Format("River worldgen since start: {0} chunk columns seen, {1} before the generator was ready, {2} with a river nearby, {3} river columns carved, {4} errors.{5}",
                            gen.StatChunks, gen.StatNotReady, gen.StatWithRivers, gen.StatColumnsCarved, gen.StatErrors,
                            gen.LastError != null ? " Last error: " + gen.LastError.Split('\n')[0] : "");
                        t += string.Format(" Pools: {0} plunge pool columns, {1} bend pool columns, {2} oxbow lake columns ({3} oxbows planned; columns left out: {4} too near a river, {5} ground too low).", gen.StatPoolColumns, gen.StatBendPoolColumns, gen.StatOxbowColumns, gen.StatOxbowsPlanned, gen.StatOxbowNearRiver, gen.StatOxbowLowGround);
                        t += string.Format(" Washes: {0} cells, {1} joined to lakes they run into.", gen.StatWashCells, gen.StatWashJoined);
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
        static byte[] Png(int w, int h, byte[] rgb)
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

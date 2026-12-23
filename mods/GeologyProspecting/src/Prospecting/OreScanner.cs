using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace GeologyProspecting.Prospecting
{
    /// <summary>What a sample says about one ore.</summary>
    public class OreSignal
    {
        public string Code;
        /// <summary>0 to 1; 0.5 is an ordinary deposit at half the range.</summary>
        public double Strength;
        /// <summary>Real ore blocks in range.</summary>
        public int Blocks;
        /// <summary>Middle of the ore that is felt most. Never shown to players as it is.</summary>
        public Vec3d Target;
        /// <summary>Blocks by grade, poor to bountiful.</summary>
        public int[] Grades = new int[4];
        public double PartsPerThousand;
    }

    /// <summary>
    /// Finds the ore that is really in the ground by looking at the blocks of loaded chunks, so it also works on land
    /// made before this mod, on other mods' ores, and after ore has been mined.
    /// </summary>
    public class OreScanner
    {
        const int Cs = GlobalConstants.ChunkSize, CellSize = 4;
        const double KeepSeconds = 300;

        struct Cell { public short Ore; public float X, Y, Z; public int Count; public int G0, G1, G2, G3; }
        class Column { public Cell[] Cells; public long ScannedMs; public bool Complete; }

        readonly ICoreServerAPI sapi;
        public readonly OreIndex Index;
        readonly Dictionary<long, Column> columns = new Dictionary<long, Column>();
        readonly List<int> ids = new List<int>();

        public OreScanner(ICoreServerAPI sapi)
        {
            this.sapi = sapi;
            Index = new OreIndex(sapi);
            sapi.Event.DidBreakBlock += (player, oldId, sel) => Changed(oldId, sel?.Position);
            sapi.Event.DidPlaceBlock += (player, oldId, sel, stack) => Changed(stack?.Block?.Id ?? 0, sel?.Position);
        }

        static long Key(int cx, int cz) => (long)cx << 32 | (uint)cz;

        void Changed(int blockId, BlockPos pos)
        {
            if (pos != null && blockId > 0 && blockId < Index.OreOf.Length && Index.OreOf[blockId] > 0) columns.Remove(Key(pos.X / Cs, pos.Z / Cs));
        }

        Column Get(int cx, int cz, bool fresh)
        {
            long key = Key(cx, cz), now = sapi.World.ElapsedMilliseconds;
            if (!fresh && columns.TryGetValue(key, out var col) && col.Complete && now - col.ScannedMs < KeepSeconds * 1000) return col;
            col = Scan(cx, cz);
            col.ScannedMs = now;
            if (columns.Count > 600) columns.Clear();
            columns[key] = col;
            return col;
        }

        Column Scan(int cx, int cz)
        {
            var cells = new Dictionary<int, Cell>();
            bool complete = true;
            const int perSide = Cs / CellSize;
            for (int cy = 0; cy < sapi.WorldManager.MapSizeY / Cs; cy++)
            {
                var chunk = sapi.WorldManager.GetChunk(cx, cy, cz);
                if (chunk == null) { complete = false; continue; }
                chunk.Unpack_ReadOnly();
                var data = chunk.Data;
                ids.Clear();
                data.FuzzyListBlockIds(ids);
                bool any = false;
                foreach (int id in ids) if (Index.OreOf[id] > 0) { any = true; break; }
                if (!any) continue;

                data.TakeBulkReadLock();
                try
                {
                    for (int i = 0; i < Cs * Cs * Cs; i++)
                    {
                        int id = data.GetBlockIdUnsafe(i);
                        short ore = Index.OreOf[id];
                        if (ore == 0) continue;
                        int lx = i % Cs, lz = i / Cs % Cs, y = cy * Cs + i / (Cs * Cs);
                        int key = ((ore * 256 + y / CellSize) * perSide + lz / CellSize) * perSide + lx / CellSize;
                        if (!cells.TryGetValue(key, out var c)) c.Ore = (short)(ore - 1);
                        c.Count++;
                        c.X += lx; c.Y += y; c.Z += lz;
                        switch (Index.GradeOf[id]) { case 0: c.G0++; break; case 1: c.G1++; break; case 2: c.G2++; break; default: c.G3++; break; }
                        cells[key] = c;
                    }
                }
                finally { data.ReleaseBulkReadLock(); }
            }
            return new Column
            {
                Complete = complete,
                Cells = cells.Values.Select(c =>
                {
                    c.X = cx * Cs + c.X / c.Count + 0.5f; c.Y = c.Y / c.Count + 0.5f; c.Z = cz * Cs + c.Z / c.Count + 0.5f;
                    return c;
                }).ToArray()
            };
        }

        /// <summary>
        /// Ore around a spot, strongest first. Range is to the sides; up and down it reaches twice as far, because
        /// most samples are taken at the surface and most ore lies deep. Closer ore counts for more.
        /// </summary>
        public List<OreSignal> Read(Vec3d at, int range, bool sphere = false, bool fresh = false)
        {
            int n = Index.Codes.Count;
            var weight = new double[n];
            var signals = new OreSignal[n];
            var felt = new List<(int ore, double w, Cell c)>();
            double tall = sphere ? 1 : 2;
            for (int cx = Math.Max(0, (int)(at.X - range) / Cs); cx <= (int)(at.X + range) / Cs; cx++)
                for (int cz = Math.Max(0, (int)(at.Z - range) / Cs); cz <= (int)(at.Z + range) / Cs; cz++)
                    foreach (var c in Get(cx, cz, fresh).Cells)
                    {
                        double dx = c.X - at.X, dy = (c.Y - at.Y) / tall, dz = c.Z - at.Z;
                        double d = Math.Sqrt(dx * dx + dy * dy + dz * dz) / range;
                        if (d >= 1) continue;
                        double w = c.Count * (1 - d) * (1 - d);
                        weight[c.Ore] += w;
                        var s = signals[c.Ore] ??= new OreSignal { Code = Index.Codes[c.Ore] };
                        s.Blocks += c.Count;
                        s.Grades[0] += c.G0; s.Grades[1] += c.G1; s.Grades[2] += c.G2; s.Grades[3] += c.G3;
                        felt.Add((c.Ore, c.Count * (1 - d), c));   // the richest place counts for more than the nearest
                    }

            double rock = Math.PI * range * range * Math.Max(16, Math.Min(at.Y, 2.0 * range));
            for (int i = 0; i < n; i++)
            {
                var s = signals[i];
                if (s == null) continue;
                s.Strength = weight[i] / (weight[i] + 0.25 * Index.TypicalDeposit(i));
                s.PartsPerThousand = s.Blocks * 1000 / rock;
                s.Target = Target(felt.Where(f => f.ore == i));
            }
            return signals.Where(s => s != null).OrderByDescending(s => s.Strength).ToList();
        }

        /// <summary>Middle of the strongest gathering of ore.</summary>
        static Vec3d Target(IEnumerable<(int ore, double w, Cell c)> felt)
        {
            const int bucket = 16;
            var best = felt.GroupBy(f => ((int)f.c.X / bucket, (int)f.c.Y / bucket, (int)f.c.Z / bucket)).OrderByDescending(g => g.Sum(f => f.w)).First();
            var mid = Middle(best);
            return Middle(felt.Where(f => Math.Abs(f.c.X - mid.X) < bucket && Math.Abs(f.c.Y - mid.Y) < bucket && Math.Abs(f.c.Z - mid.Z) < bucket));
        }

        static Vec3d Middle(IEnumerable<(int ore, double w, Cell c)> felt)
        {
            double x = 0, y = 0, z = 0, w = 0;
            foreach (var f in felt) { double k = f.w + 1e-6; x += f.c.X * k; y += f.c.Y * k; z += f.c.Z * k; w += k; }
            return new Vec3d(x / w, y / w, z / w);
        }

        /// <summary>Ore in a corridor under the line between two spots: blocks per ore in each third of the line, and their mean height.</summary>
        public Dictionary<string, (double[] thirds, double y)> ReadLine(Vec3d a, Vec3d b, double halfWidth)
        {
            var result = new Dictionary<string, (double[] thirds, double y)>();
            double lx = b.X - a.X, lz = b.Z - a.Z, len2 = lx * lx + lz * lz;
            if (len2 < 1) return result;
            for (int cx = Math.Max(0, (int)(Math.Min(a.X, b.X) - halfWidth) / Cs); cx <= (int)(Math.Max(a.X, b.X) + halfWidth) / Cs; cx++)
                for (int cz = Math.Max(0, (int)(Math.Min(a.Z, b.Z) - halfWidth) / Cs); cz <= (int)(Math.Max(a.Z, b.Z) + halfWidth) / Cs; cz++)
                    foreach (var c in Get(cx, cz, false).Cells)
                    {
                        double t = ((c.X - a.X) * lx + (c.Z - a.Z) * lz) / len2;
                        if (t < 0 || t >= 1) continue;
                        double off = Math.Abs((c.X - a.X) * lz - (c.Z - a.Z) * lx) / Math.Sqrt(len2);
                        if (off > halfWidth) continue;
                        string code = Index.Codes[c.Ore];
                        if (!result.TryGetValue(code, out var r)) r = (new double[3], 0);
                        double before = r.thirds.Sum();
                        r.thirds[(int)(t * 3)] += c.Count;
                        result[code] = (r.thirds, (r.y * before + c.Y * c.Count) / (before + c.Count));
                    }
            return result;
        }
    }
}

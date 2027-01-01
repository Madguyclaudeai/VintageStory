using System;
using System.Collections.Generic;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;

namespace CavesOverhaul.Worldgen
{
    /// <summary>What a cave puts in one block.</summary>
    public enum CaveCell : byte
    {
        None = 0,
        Air = 1,
        /// <summary>Still water: lakes and flooded passages.</summary>
        Water = 2,
        SaltWater = 3,
        /// <summary>Flowing water; which kind is in <see cref="ChunkCaves.StreamKind"/>.</summary>
        Stream = 4,
        /// <summary>Rock that keeps a stream in its bed.</summary>
        Bank = 5,
        /// <summary>The rock a stream springs from.</summary>
        Spring = 6
    }

    /// <summary>
    /// The planned caves of one chunk column, block by block. A pure result of the plan: it doesn't look at the world, so
    /// it can be worked out again at any time, also for a neighbouring chunk.
    /// </summary>
    public class ChunkCaves
    {
        const int Cs = GlobalConstants.ChunkSize;
        public static readonly ChunkCaves Empty = new ChunkCaves();

        /// <summary>Sorted by height, then z, then x: (index &lt;&lt; 8) | (cave kind &lt;&lt; 4) | cell.</summary>
        public int[] Cells = Array.Empty<int>();
        /// <summary>For stream cells: flow direction 0-7 (east, then clockwise), plus 8 for rapids, plus 16 per width step.</summary>
        public Dictionary<int, byte> StreamKind = new Dictionary<int, byte>();
        /// <summary>The crystal lining crystal hollows here.</summary>
        public string Crystal;

        public static int Index(int lx, int y, int lz) => (y * Cs + lz) * Cs + lx;
        public static int IndexOf(int cell) => cell >> 8;
        public static CaveCell CellOf(int cell) => (CaveCell)(cell & 15);
        public static CaveKind KindOf(int cell) => (CaveKind)((cell >> 4) & 15);

        /// <summary>The planned cell at an index, or 0.</summary>
        public int At(int index)
        {
            int lo = 0, hi = Cells.Length - 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1, i = Cells[mid] >> 8;
                if (i == index) return Cells[mid];
                if (i < index) lo = mid + 1; else hi = mid - 1;
            }
            return 0;
        }

        [ThreadStatic] static byte[] grid;

        public static ChunkCaves Build(IEnumerable<CaveSystem> systems, NormalizedSimplexNoise noise, int chunkX, int chunkZ, int worldHeight)
        {
            ChunkCaves result = null;
            byte[] g = null;
            foreach (var s in systems)
            {
                if (result == null)
                {
                    result = new ChunkCaves();
                    if (grid == null || grid.Length != Cs * Cs * worldHeight) grid = new byte[Cs * Cs * worldHeight];
                    else Array.Clear(grid);
                    g = grid;
                }
                if (s.Kind == CaveKind.Crystal) result.Crystal = s.Crystal;
                result.Draw(s, g, noise, chunkX * Cs, chunkZ * Cs, worldHeight);
            }
            if (result == null) return Empty;
            int n = 0;
            foreach (byte b in g) if (b != 0) n++;
            if (n == 0) return Empty;
            result.Cells = new int[n];
            n = 0;
            for (int i = 0; i < g.Length; i++) if (g[i] != 0) result.Cells[n++] = (i << 8) | g[i];
            return result;
        }

        static void Put(byte[] g, int index, CaveKind kind, CaveCell cell)
        {
            var there = (CaveCell)(g[index] & 15);
            // Where caves cross, a stream and its bed win over still water, and water over air.
            if (there != CaveCell.None && there >= cell) return;
            g[index] = (byte)(((int)kind << 4) | (int)cell);
        }

        void Draw(CaveSystem s, byte[] g, NormalizedSimplexNoise noise, int x0, int z0, int worldHeight)
        {
            const int minY = 13;
            var pillars = s.Standing;
            int firstWet = s.WaterY;
            foreach (var h in s.Hollows)
            {
                int minX = Math.Max(0, (int)Math.Floor(h.MinX) - x0), maxX = Math.Min(Cs - 1, (int)Math.Ceiling(h.MaxX) - x0);
                int minZ = Math.Max(0, (int)Math.Floor(h.MinZ) - z0), maxZ = Math.Min(Cs - 1, (int)Math.Ceiling(h.MaxZ) - z0);
                if (minX > maxX || minZ > maxZ) continue;
                float grow = 1 + h.Rough;
                int y0 = Math.Max(minY, (int)Math.Floor(Math.Min(h.Ay - h.Da * grow, h.By - h.Db * grow)));
                int y1 = Math.Min(worldHeight - 3, (int)Math.Ceiling(Math.Max(h.Ay + h.Ua * grow, h.By + h.Ub * grow)));
                float dx = h.Bx - h.Ax, dy = h.By - h.Ay, dz = h.Bz - h.Az, len2 = dx * dx + dy * dy + dz * dz;

                for (int lz = minZ; lz <= maxZ; lz++)
                    for (int lx = minX; lx <= maxX; lx++)
                    {
                        float x = x0 + lx + 0.5f, z = z0 + lz + 0.5f, px = x - h.Ax, pz = z - h.Az;
                        for (int y = y0; y <= y1; y++)
                        {
                            float py = y + 0.5f - h.Ay;
                            float t = len2 < 0.01f ? 0 : GameMath.Clamp((px * dx + py * dy + pz * dz) / len2, 0, 1);
                            float ox = px - dx * t, oy = py - dy * t, oz = pz - dz * t;
                            float r = h.Ra + (h.Rb - h.Ra) * t, v = oy > 0 ? h.Ua + (h.Ub - h.Ua) * t : h.Da + (h.Db - h.Da) * t;
                            float q = (ox * ox + oz * oz) / (r * r) + oy * oy / (v * v);
                            float outer = grow * grow, inner = 1 - h.Rough;
                            if (q >= outer) continue;
                            if (q > inner * inner)
                            {
                                // Near the wall: noise decides.
                                float n = (float)noise.Noise(x, y * 1.3, z);
                                float edge = 1 + h.Rough * GameMath.Clamp((n - 0.5f) * 2.6f, -1, 1);
                                if (q >= edge * edge) continue;
                            }
                            if (pillars.Count > 0 && Stands(pillars, x, y + 0.5f, z)) continue;
                            Put(g, Index(lx, y, lz), s.Kind, y <= firstWet ? (s.Salt ? CaveCell.SaltWater : CaveCell.Water) : CaveCell.Air);
                        }
                    }
            }
            if (s.Stream.Count > 0) DrawStream(s, g, x0, z0);
        }

        static bool Stands(List<Hollow> standing, float x, float y, float z)
        {
            foreach (var p in standing)
            {
                float dx = x - p.Ax, dz = z - p.Az, d2 = dx * dx + dz * dz;
                if (d2 > p.Rb * p.Rb) continue;
                float t = (y - p.Ay) / (p.By - p.Ay);
                float r;
                if (p.Heap) r = p.Ra * (1 - Math.Max(0, t));
                else
                {
                    float c = Math.Abs(GameMath.Clamp(t, 0, 1) * 2 - 1);
                    r = p.Ra + (p.Rb - p.Ra) * c * c * c;
                }
                if (t <= 1 && d2 < r * r) return true;
            }
            return false;
        }

        /// <summary>Cuts the stream's bed into the floor of its gallery: water, rock below it and at both sides, air above.</summary>
        void DrawStream(CaveSystem s, byte[] g, int x0, int z0)
        {
            var near = new List<StreamPoint>();
            const float bank = 1.6f;
            foreach (var p in s.Stream)
            {
                float reach = p.Width / 2 + bank + 1;
                if (p.X > x0 - reach && p.X < x0 + Cs + reach && p.Z > z0 - reach && p.Z < z0 + Cs + reach) near.Add(p);
            }
            if (near.Count == 0) return;

            for (int lz = 0; lz < Cs; lz++)
                for (int lx = 0; lx < Cs; lx++)
                {
                    float x = x0 + lx + 0.5f, z = z0 + lz + 0.5f, best = float.MaxValue;
                    int bestI = -1, high = 0;
                    bool spring = false;
                    for (int i = 0; i < near.Count; i++)
                    {
                        var p = near[i];
                        float dx = x - p.X, dz = z - p.Z, d = (float)Math.Sqrt(dx * dx + dz * dz) - p.Width / 2;
                        if (d < best) { best = d; bestI = i; }
                        // Beside a ford the banks are a block higher, or a one-block fall would run over them.
                        if (d <= bank) high = Math.Max(high, p.Rapids ? p.Y + 1 : p.Y);
                        if (p.Spring && d < 2.4f && dx * p.Tx + dz * p.Tz < 0) spring = true;
                    }
                    if (best > bank) continue;
                    var c = near[bestI];
                    if (best <= 0 && !spring)
                    {
                        // Shallow at the foot of a fall, where River Currents' water needs a ford (see CaveWorldgen).
                        int depth = c.Width >= 4 && best < -1.2f && !c.Rapids ? 2 : 1;
                        int dir = ((int)Math.Round(Math.Atan2(c.Tz, c.Tx) / (Math.PI / 4)) % 8 + 8) % 8;
                        byte kind = (byte)(dir | (c.Rapids ? 8 : 0) | (c.Width >= 4 ? 16 : 0));
                        for (int k = 0; k < 4; k++)
                        {
                            int i = Index(lx, c.Y - depth - k, lz);
                            if (c.Y > s.WaterY || k > 0 || c.Rapids) g[i] = (byte)(((int)s.Kind << 4) | (int)CaveCell.Bank);
                        }
                        for (int k = 0; k < depth; k++)
                        {
                            int i = Index(lx, c.Y - k, lz);
                            g[i] = (byte)(((int)s.Kind << 4) | (int)CaveCell.Stream);
                            StreamKind[i] = kind;
                        }
                        // Clear the way for the water, and for whoever wades through it.
                        for (int k = 1; k <= 3; k++)
                        {
                            int i = Index(lx, c.Y + k, lz);
                            var there = (CaveCell)(g[i] & 15);
                            if (there == CaveCell.None || there == CaveCell.Bank) g[i] = (byte)(((int)s.Kind << 4) | (int)CaveCell.Air);
                        }
                    }
                    else
                    {
                        // The banks of the lake stay open, or the stream would never reach it.
                        if (high <= s.WaterY && !spring && !c.Rapids) continue;
                        int top = spring ? c.Y + 1 : high;
                        for (int y = top; y >= Math.Min(high, c.Y) - 3; y--)
                            g[Index(lx, y, lz)] = (byte)(((int)s.Kind << 4) | (int)(spring && y <= c.Y ? CaveCell.Spring : CaveCell.Bank));
                    }
                }
        }
    }
}

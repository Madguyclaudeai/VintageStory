using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using OverhaulCore.Routing;
using Vintagestory.API.Common;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;

namespace CavesOverhaul.Worldgen
{
    /// <summary>
    /// Decides where caves lie and what they look like. The world is split into 256 x 256 areas; each area's caves depend
    /// only on the world seed, the ground height and the rock there, so every chunk that a cave crosses agrees on it.
    /// </summary>
    public class CavePlanner
    {
        public const int Cell = 256;
        /// <summary>No part of a cave lies further than this from the middle of its area.</summary>
        const int MaxReach = 250;
        /// <summary>Below this the game puts its lava layer.</summary>
        const int MinY = 16;

        readonly CavesConfig config;
        readonly TerrainEstimate terrain;
        readonly RockOracle rock;
        readonly long seed;
        readonly int sea, worldHeight, mapX, mapZ;
        readonly HashSet<int> soluble = new HashSet<int>();
        readonly int basalt;
        readonly ConcurrentDictionary<long, CaveSystem[]> cells = new ConcurrentDictionary<long, CaveSystem[]>();

        public CavePlanner(ICoreServerAPI sapi, CavesConfig config, TerrainEstimate terrain, RockOracle rock)
        {
            this.config = config;
            this.terrain = terrain;
            this.rock = rock;
            seed = sapi.WorldManager.SeedWorldgen + 77041L;
            sea = terrain.SeaLevel;
            worldHeight = sapi.WorldManager.MapSizeY;
            mapX = sapi.WorldManager.MapSizeX;
            mapZ = sapi.WorldManager.MapSizeZ;
            foreach (var code in new[] { "rock-limestone", "rock-chalk" })
            {
                var b = sapi.World.GetBlock(new AssetLocation(code));
                if (b != null) soluble.Add(b.Id);
            }
            basalt = sapi.World.GetBlock(new AssetLocation("rock-basalt"))?.Id ?? 0;
        }

        /// <summary>Every cave that may reach into this block area.</summary>
        public IEnumerable<CaveSystem> Near(int x0, int z0, int x1, int z1)
        {
            int c0 = Math.Max(0, (x0 - MaxReach) / Cell), c1 = (x1 + MaxReach) / Cell;
            int d0 = Math.Max(0, (z0 - MaxReach) / Cell), d1 = (z1 + MaxReach) / Cell;
            for (int ci = c0; ci <= c1; ci++)
                for (int cj = d0; cj <= d1; cj++)
                    foreach (var s in InCell(ci, cj))
                        if (s.MaxX >= x0 && s.MinX <= x1 + 1 && s.MaxZ >= z0 && s.MinZ <= z1 + 1) yield return s;
        }

        public CaveSystem[] InCell(int ci, int cj)
        {
            long key = ((long)ci << 32) ^ (uint)cj;
            if (cells.TryGetValue(key, out var list)) return list;
            if (cells.Count > 2000) cells.Clear();
            return cells[key] = Plan(ci, cj).ToArray();
        }

        float Height(double x, double z) => terrain.Height((int)x, (int)z);
        bool Inside(double x, double z) => x > 32 && z > 32 && x < mapX - 32 && z < mapZ - 32;
        bool Dry(double x, double z, float h) => h > sea + 1 || !terrain.IsSea((int)x, (int)z, h);
        float Temperature(double x, double z, float h) => terrain.Temperature(x, z) - Math.Max(0, h - sea) * 0.157f;

        // ---- What goes where ----

        List<CaveSystem> Plan(int ci, int cj)
        {
            var result = new List<CaveSystem>();
            var rng = new Hash(seed, ci, cj, 1);
            double mx = ci * (double)Cell + Cell / 2, mz = cj * (double)Cell + Cell / 2;
            if (!Inside(mx - Cell, mz - Cell) || !Inside(mx + Cell, mz + Cell)) return result;

            void Try(Func<CaveSystem> make)
            {
                var s = make();
                if (s != null && s.Hollows.Count > 0) result.Add(s);
            }

            Main(ref rng, mx, mz, Try);
            var crystal = new Hash(seed, ci, cj, 2);
            if (crystal.Next() < config.CrystalHollows * config.Amount) Try(() => CrystalHollow(new Hash(seed, ci, cj, 3), mx, mz));
            var coast = new Hash(seed, ci, cj, 4);
            if (coast.Next() < config.SeaCaves * config.Amount) Try(() => SeaCave(new Hash(seed, ci, cj, 5), mx, mz));
            return result;
        }

        void Main(ref Hash rng, double mx, double mz, Action<Func<CaveSystem>> add)
        {
            // Look for special rock at a few spots; take the first that suits a cave type of its own.
            double x = 0, z = 0;
            float h = 0;
            bool land = false;
            for (int i = 0; i < 5; i++)
            {
                double px = mx + rng.Range(-70, 70), pz = mz + rng.Range(-70, 70);
                float ph = Height(px, pz);
                if (!Dry(px, pz, ph)) continue;
                if (!land) { x = px; z = pz; h = ph; land = true; }
                var s = new Hash(rng.Long(), i, 0, 0);
                if (SolubleBand(px, pz, out int bottom, out int top, out _) && top - bottom >= 14)
                {
                    if (rng.Next() < config.KarstCaves * config.Amount) { add(() => Karst(s, px, pz)); return; }
                    break;
                }
                if (BasaltDepth(px, pz, ph) >= 9 && ph > sea + 4)
                {
                    if (rng.Next() < config.LavaTubes * config.Amount) { add(() => LavaTube(s, px, pz)); return; }
                    break;
                }
            }
            if (!land) return;

            var own = new Hash(rng.Long(), 1, 1, 1);
            double roll = rng.Next();
            if (Temperature(x, z, h) < -12 && h > sea + 6)
            {
                if (roll < config.IceCaves * config.Amount) { add(() => IceCave(own, x, z)); return; }
                roll = rng.Next();
            }
            if ((roll -= config.UndergroundRivers * config.Amount) < 0) add(() => River(own, x, z));
            else if ((roll -= config.Rifts * config.Amount) < 0) add(() => Rift(own, x, z));
            else if ((roll -= config.Ravines * config.Amount) < 0) add(() => Ravine(own, x, z));
            else if ((roll -= config.HugeCaverns * config.Amount) < 0) add(() => Cavern(own, x, z));
        }

        CaveSystem New(CaveKind kind, ref Hash rng, double x, double y, double z)
            => new CaveSystem { Kind = kind, X = (int)x, Y = (int)y, Z = (int)z, Seed = rng.Long() };

        /// <summary>The thickest stretch of rock that water can dissolve.</summary>
        bool SolubleBand(double x, double z, out int bottom, out int top, out float ground)
        {
            ground = Height(x, z);
            bottom = top = 0;
            int from = -1, to = -1, best = 0;
            foreach (var b in rock.Column((int)x, (int)z, (int)ground))
            {
                if (!soluble.Contains(b.BlockId)) { from = -1; continue; }
                if (from < 0) from = b.Bottom;
                to = b.Top;
                if (to - from + 1 > best) { best = to - from + 1; bottom = from; top = to; }
            }
            return best > 0;
        }

        int BasaltDepth(double x, double z, float ground)
        {
            var bands = rock.Column((int)x, (int)z, (int)ground);
            var last = bands[bands.Count - 1];
            return last.BlockId == basalt ? last.Thickness : 0;
        }

        static double Turn(ref Hash rng, double by) => (rng.Next() + rng.Next() - 1) * by;

        static bool InReach(double mx, double mz, double x, double z, double margin = 20)
            => Math.Abs(x - mx) < MaxReach - margin && Math.Abs(z - mz) < MaxReach - margin;

        static void Middle(double x, double z, out double mx, out double mz)
        {
            mx = Math.Floor(x / Cell) * Cell + Cell / 2;
            mz = Math.Floor(z / Cell) * Cell + Cell / 2;
        }

        // ---- Ways in ----

        /// <summary>A winding passage up to daylight that can be walked. False if none fits.</summary>
        bool WayUp(CaveSystem s, ref Hash rng, Node from, double mx, double mz, float r)
        {
            for (int attempt = 0; attempt < 6; attempt++)
            {
                double dir = rng.Range(0, Math.PI * 2), bend = rng.Range(-0.35, 0.35), slope = rng.Range(0.5, 0.75);
                double x = from.X, y = from.Y, z = from.Z;
                var nodes = new List<Node> { from };
                for (int i = 0; i < 60; i++)
                {
                    x += Math.Cos(dir) * 5; z += Math.Sin(dir) * 5; y += 5 * slope;
                    dir += bend + Turn(ref rng, 0.25);
                    if (!InReach(mx, mz, x, z)) break;
                    float w = r * (float)rng.Range(0.85, 1.2);
                    nodes.Add(new Node((float)x, (float)y, (float)z, w, w * 1.1f + 0.6f, w * 0.7f));
                    float h = Height(x, z);
                    if (!Dry(x, z, h) || h < sea + 1) break;
                    if (y < h + 2) continue;
                    for (int k = 1; k < nodes.Count; k++) s.Passage(nodes[k - 1], nodes[k], 0.25f);
                    s.Entrance(x, h, z, "slope");
                    return true;
                }
            }
            return false;
        }

        /// <summary>A shaft where the roof fell in, with the fallen rock heaped below. False under the sea.</summary>
        bool Sinkhole(CaveSystem s, ref Hash rng, double x, double y, double z, double floor, float r, bool heap)
        {
            float h = Height(x, z);
            if (!Dry(x, z, h) || h < sea + 1 || h < y) return false;
            s.Add(new Hollow
            {
                Ax = (float)x, Ay = (float)y, Az = (float)z, Bx = (float)(x + rng.Range(-2, 2)), By = h + 5, Bz = (float)(z + rng.Range(-2, 2)),
                Ra = r * 1.15f, Rb = r, Ua = 2, Ub = 2, Da = 2, Db = 2, Rough = 0.3f
            });
            // The rim crumbles into a funnel. It stays shallow so that it never cuts a hillside away.
            s.Room((float)x, h + 1, (float)z, r + 3.5f, 6, 5, 0.4f);
            if (heap) s.Heap((float)x, (float)z, (float)floor, 5, r + 3);
            s.Entrance(x, h, z, "sinkhole");
            return true;
        }

        // ---- Limestone and chalk: passages dissolved by water, partly still flooded ----

        CaveSystem Karst(Hash rng, double x, double z)
        {
            if (!SolubleBand(x, z, out int bottom, out int top, out float ground)) return null;
            Middle(x, z, out double mx, out double mz);
            int low = Math.Max(MinY, bottom + 3), high = Math.Min(top - 7, (int)ground - 12);
            if (high - low < 3) { low = Math.Max(MinY, bottom - 4); high = low + 6; }
            if (high > ground - 11) return null;
            double y0 = low + (high - low) * rng.Range(0.3, 0.7);
            var s = New(CaveKind.Karst, ref rng, x, y0, z);
            var nodes = new List<Node>();
            var rooms = new List<Node>();

            float mainRoom = (float)rng.Range(10, 15);
            var centre = new Node((float)x, (float)y0, (float)z, mainRoom, (float)rng.Range(7, 10), (float)rng.Range(5, 7));
            nodes.Add(centre);
            rooms.Add(centre);

            double dir = rng.Range(0, Math.PI * 2);
            for (int arm = 0; arm < 2; arm++) Arm(s, ref rng, centre, dir + arm * Math.PI, rng.Int(4) + 6, 2.8, 4.4, mx, mz, nodes, rooms);
            int side = 3 + rng.Int(3), trunk = nodes.Count;
            for (int i = 0; i < side; i++) Arm(s, ref rng, nodes[rng.Int(trunk)], rng.Range(0, Math.PI * 2), rng.Int(3) + 2, 1.7, 2.7, mx, mz, nodes, rooms);
            foreach (var r in rooms) s.Room(r.X, r.Y, r.Z, r.R, r.Up, r.Down);

            // The water table: the lowest passages are flooded, the rest dry.
            var ys = nodes.Select(n => n.Y - n.Down).OrderBy(v => v).ToList();
            s.WaterY = Math.Max(MinY, (int)ys[ys.Count / 4] + 1);
            bool cenote = centre.Y - centre.Down < s.WaterY - 1;

            Sinkhole(s, ref rng, centre.X, centre.Y, centre.Z, centre.Y - centre.Down - 1, (float)rng.Range(3.5, 7.5), !cenote);
            var dry = nodes.Where(n => n.Y - n.Down > s.WaterY).ToList();
            if (dry.Count > 0) WayUp(s, ref rng, dry[dry.Count - 1 - rng.Int(Math.Min(3, dry.Count))], mx, mz, 2.2f);
            return s;
        }

        void Arm(CaveSystem s, ref Hash rng, Node from, double dir, int steps, double rMin, double rMax, double mx, double mz, List<Node> nodes, List<Node> rooms)
        {
            var prev = from;
            prev.R = Math.Min(prev.R, (float)rMax);
            prev.Up = Math.Min(prev.Up, prev.R);
            prev.Down = Math.Min(prev.Down, prev.R * 0.8f);
            for (int i = 0; i < steps; i++)
            {
                bool found = false;
                double nx = 0, nz = 0;
                int bottom = 0, top = 0;
                float ground = 0;
                // Follow the soluble rock: if it runs out ahead, try to either side.
                foreach (double off in new[] { 0, 0.9, -0.9, 1.7, -1.7 })
                {
                    nx = prev.X + Math.Cos(dir + off) * 22; nz = prev.Z + Math.Sin(dir + off) * 22;
                    if (!InReach(mx, mz, nx, nz)) continue;
                    if (!SolubleBand(nx, nz, out bottom, out top, out ground) || top - bottom < 7) continue;
                    if (ground < sea - 2 && !Dry(nx, nz, ground) && top > ground - 10 && bottom > ground - 20) continue;
                    dir += off;
                    found = true;
                    break;
                }
                if (!found) return;
                int low = Math.Max(MinY, bottom + 2), high = Math.Min(top - 5, (int)ground - 11);
                if (high < low) return;
                double y = GameMath.Clamp(prev.Y + Turn(ref rng, 11), low, high);
                y = GameMath.Clamp(y, prev.Y - 13, prev.Y + 13);
                float r = (float)rng.Range(rMin, rMax);
                // Some stretches are low and wide, some are tall slots cut by a stream.
                double shape = rng.Next();
                float up = shape < 0.25 ? r * 0.65f : shape > 0.8 ? r * 1.7f : r;
                var node = new Node((float)nx, (float)y, (float)nz, shape < 0.25 ? r * 1.35f : r, Math.Max(1.6f, up), Math.Max(1.3f, r * 0.75f));

                // A bend halfway, so that passages wind.
                double off2 = Turn(ref rng, 9);
                var mid = new Node((prev.X + node.X) / 2 - (float)(Math.Sin(dir) * off2), (prev.Y + node.Y) / 2, (prev.Z + node.Z) / 2 + (float)(Math.Cos(dir) * off2),
                    (prev.R + node.R) / 2 * (float)rng.Range(0.75, 1.1), (prev.Up + node.Up) / 2, (prev.Down + node.Down) / 2);
                s.Passage(prev, mid);
                s.Passage(mid, node);
                nodes.Add(node);
                if (rng.Next() < 0.25 && ground - y > 20)
                {
                    float size = (float)rng.Range(6, 11);
                    rooms.Add(new Node(node.X, node.Y, node.Z, size, (float)Math.Min(rng.Range(5, 9), ground - y - 8), (float)rng.Range(3, 5)));
                }
                prev = node;
                dir += Turn(ref rng, 0.7);
            }
        }

        // ---- Basalt: smooth tubes that lava drained out of ----

        CaveSystem LavaTube(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            float r = (float)rng.Range(3.2, 5.2);
            double y = Height(x, z) - rng.Range(5, 8) - r * 1.2;
            var s = New(CaveKind.LavaTube, ref rng, x, y, z);
            double first = rng.Range(0, Math.PI * 2);
            var all = new List<Node>();
            for (int way = 0; way < 2; way++)
            {
                double dir = first + way * Math.PI;
                var prev = new Node((float)x, (float)y, (float)z, r, r * 1.05f, r * 0.6f);
                if (way == 0) all.Add(prev);
                int steps = 7 + rng.Int(5);
                for (int i = 0; i < steps; i++)
                {
                    double nx = prev.X + Math.Cos(dir) * 17, nz = prev.Z + Math.Sin(dir) * 17;
                    if (!InReach(mx, mz, nx, nz)) break;
                    float h = Height(nx, nz);
                    if (!Dry(nx, nz, h) || h < sea + 2) break;
                    // Lava runs just under the ground, and never steeply.
                    double ny = GameMath.Clamp(h - 7 - r * 1.2, prev.Y - 5, prev.Y + 5);
                    if (BasaltDepth(nx, nz, h) < 4 && i > 1) break;
                    float w = r * (float)rng.Range(0.85, 1.15);
                    var node = new Node((float)nx, (float)ny, (float)nz, w, w * 1.05f, w * 0.6f);
                    s.Passage(prev, node, 0.08f);
                    all.Add(node);
                    prev = node;
                    dir += Turn(ref rng, 0.5);
                }
                if (rng.Next() < 0.6) WayUp(s, ref rng, prev, mx, mz, r * 0.6f);
            }
            if (all.Count < 4) return null;
            // Skylights, where the thin roof fell in.
            int lights = 1 + rng.Int(3);
            for (int i = 0; i < lights; i++)
            {
                var n = all[rng.Int(all.Count)];
                if (Height(n.X, n.Z) - n.Y < 26) Sinkhole(s, ref rng, n.X, n.Y, n.Z, n.Y - n.Down - 1, (float)rng.Range(1.8, 3), true);
            }
            return s.Entrances.Count > 0 || WayUp(s, ref rng, all[all.Count - 1], mx, mz, 2.4f) ? s : null;
        }

        // ---- Coasts: caves cut by waves, with the sea inside ----

        CaveSystem SeaCave(Hash rng, double mx, double mz)
        {
            for (int attempt = 0; attempt < 24; attempt++)
            {
                double x = mx + rng.Range(-120, 120), z = mz + rng.Range(-120, 120);
                float h = Height(x, z);
                if (h < sea + 9 || h > sea + 70) continue;
                double start = rng.Range(0, Math.PI * 2);
                for (int k = 0; k < 8; k++)
                {
                    double dir = start + k * Math.PI / 4, shore = -1;
                    for (int d = 6; d <= 30; d += 3)
                    {
                        double sx = x + Math.Cos(dir) * d, sz = z + Math.Sin(dir) * d;
                        float sh = Height(sx, sz);
                        if (sh < sea - 2 && terrain.IsSea((int)sx, (int)sz, sh)) { shore = d; break; }
                    }
                    if (shore < 0) continue;

                    int level = sea - 1;
                    var s = New(CaveKind.SeaCave, ref rng, x, level, z);
                    s.WaterY = level;
                    s.Salt = true;
                    float mouth = (float)rng.Range(4.5, 7.5);
                    var prev = new Node((float)(x + Math.Cos(dir) * (shore + 5)), level, (float)(z + Math.Sin(dir) * (shore + 5)), mouth, mouth * 0.9f, 4);
                    s.Entrance(x + Math.Cos(dir) * shore, level, z + Math.Sin(dir) * shore, "sea");
                    int steps = 3 + rng.Int(3);
                    double back = dir + Math.PI, total = shore + 5 + rng.Range(14, 34);
                    for (int i = 1; i <= steps; i++)
                    {
                        float t = i / (float)steps;
                        double len = total / steps;
                        double nx = prev.X + Math.Cos(back) * len, nz = prev.Z + Math.Sin(back) * len;
                        if (Height(nx, nz) < sea + 5 && t > 0.6f) break;
                        float r = mouth * (1 - 0.55f * t);
                        // The floor rises toward the back, to a dry ledge.
                        var node = new Node((float)nx, level + 3.2f * t, (float)nz, r, r * 0.95f + 0.8f, 4 - 2f * t);
                        s.Passage(prev, node, 0.35f);
                        prev = node;
                        back += Turn(ref rng, 0.45);
                    }
                    if (rng.Next() < 0.5) s.Room(prev.X, prev.Y + 1, prev.Z, (float)rng.Range(5, 8), 5, 2.6f);
                    if (rng.Next() < 0.35)
                    {
                        // A blowhole.
                        float top = Height(prev.X, prev.Z);
                        s.Add(new Hollow { Ax = prev.X, Ay = prev.Y, Az = prev.Z, Bx = prev.X, By = top + 4, Bz = prev.Z, Ra = 1.9f, Rb = 1.6f, Ua = 1, Ub = 1, Da = 1, Db = 1, Rough = 0.15f });
                        s.Entrance(prev.X, top, prev.Z, "blowhole");
                    }
                    return s;
                }
            }
            return null;
        }

        // ---- Cold high ground: caves in the ice ----

        CaveSystem IceCave(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            double y = Height(x, z) - rng.Range(12, 17);
            var s = New(CaveKind.IceCave, ref rng, x, y, z);
            var centre = new Node((float)x, (float)y, (float)z, 9, 6, 3.5f);
            s.Room(centre.X, centre.Y, centre.Z, (float)rng.Range(8, 12), (float)rng.Range(5, 8), 3.5f, 0.25f);
            double dir = rng.Range(0, Math.PI * 2);
            int ways = 2 + rng.Int(2);
            for (int way = 0; way < ways; way++)
            {
                double d = dir + way * Math.PI * 2 / ways;
                var prev = new Node(centre.X, centre.Y, centre.Z, 4, 3.5f, 2.2f);
                int steps = 3 + rng.Int(4);
                for (int i = 0; i < steps; i++)
                {
                    double nx = prev.X + Math.Cos(d) * 14, nz = prev.Z + Math.Sin(d) * 14;
                    float h = Height(nx, nz);
                    if (!InReach(mx, mz, nx, nz) || h < sea + 4 || Temperature(nx, nz, h) > -10) break;
                    float r = (float)rng.Range(2.4, 4.6);
                    var node = new Node((float)nx, (float)GameMath.Clamp(h - 13, prev.Y - 6, prev.Y + 6), (float)nz, r, r * 0.95f, r * 0.6f);
                    s.Passage(prev, node, 0.15f);
                    prev = node;
                    d += Turn(ref rng, 0.7);
                }
                if (way < 2) WayUp(s, ref rng, prev, mx, mz, 2.3f);
            }
            return s.Entrances.Count > 0 ? s : null;
        }

        // ---- Deep rock: a closed hollow full of crystals ----

        CaveSystem CrystalHollow(Hash rng, double mx, double mz)
        {
            double x = mx + rng.Range(-110, 110), z = mz + rng.Range(-110, 110);
            float h = Height(x, z);
            double y = rng.Range(MinY + 10, Math.Max(MinY + 12, Math.Min(sea * 0.75, h - 30)));
            if (h - y < 20) return null;
            var s = New(CaveKind.Crystal, ref rng, x, y, z);
            string[] kinds = { "milkyquartz", "milkyquartz", "rosequartz", "smokyquartz", "amethyst", "amethyst", "olivine" };
            s.Crystal = kinds[rng.Int(kinds.Length)];
            float r = (float)rng.Range(4.5, 8.5);
            s.Room((float)x, (float)y, (float)z, r, r * 0.8f, r * 0.7f, 0.25f);
            if (rng.Next() < 0.5) s.Room((float)(x + r * 0.8), (float)(y - 1), (float)(z + rng.Range(-r, r)), r * 0.7f, r * 0.5f, r * 0.5f, 0.25f);
            // A crack leads away from it, so that it can also be found from other caves.
            double dir = rng.Range(0, Math.PI * 2), slope = rng.Range(-0.1, 0.35);
            var prev = new Node((float)x, (float)y, (float)z, 1.2f, 1.9f, 1.4f);
            int steps = 3 + rng.Int(4);
            for (int i = 0; i < steps; i++)
            {
                var node = new Node(prev.X + (float)Math.Cos(dir) * 11, prev.Y + (float)slope * 11, prev.Z + (float)Math.Sin(dir) * 11, 1.2f, 1.9f, 1.4f);
                if (node.Y > Height(node.X, node.Z) - 12) break;
                s.Passage(prev, node, 0.15f);
                prev = node;
                dir += Turn(ref rng, 0.8);
            }
            return s;
        }

        // ---- Anywhere deep enough: a cavern big enough to lose the ceiling ----

        CaveSystem Cavern(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            float h = Height(x, z), up = (float)rng.Range(16, 25), down = (float)rng.Range(8, 12);
            double low = MinY + down + 4, high = h - up - 15;
            if (high < low) return null;
            double y = rng.Range(low, Math.Min(high, low + 40));
            var s = New(CaveKind.Cavern, ref rng, x, y, z);
            int lobes = 3 + rng.Int(3);
            double dir = rng.Range(0, Math.PI * 2);
            var ends = new List<Node>();
            for (int i = 0; i < lobes; i++)
            {
                double off = i == 0 ? 0 : rng.Range(14, 24);
                float r = (float)rng.Range(17, i == 0 ? 32 : 25), k = (float)rng.Range(0.7, 1);
                double lx = x + Math.Cos(dir) * off, lz = z + Math.Sin(dir) * off;
                if (Height(lx, lz) - y < up * k + 10) continue;
                s.Room((float)lx, (float)y, (float)lz, r, up * k, down * k, 0.4f);
                ends.Add(new Node((float)(lx + Math.Cos(dir) * r * 0.75), (float)y, (float)(lz + Math.Sin(dir) * r * 0.75), 3.2f, 3.2f, 2.3f));
                dir += Math.PI * 2 / (lobes - 1) + Turn(ref rng, 0.5);
            }
            if (ends.Count < 2) return null;
            int pillars = 3 + rng.Int(5);
            for (int i = 0; i < pillars; i++)
            {
                double a = rng.Range(0, Math.PI * 2), d = rng.Range(6, 30);
                s.Pillar((float)(x + Math.Cos(a) * d), (float)(z + Math.Sin(a) * d), (float)y - down, (float)y + up, (float)rng.Range(1.6, 3.4));
            }
            if (rng.Next() < 0.65) s.WaterY = (int)(y - down + rng.Range(2.5, 4.5));

            bool open = false;
            for (int i = 1; i < ends.Count; i++)
            {
                double d = Math.Atan2(ends[i].Z - z, ends[i].X - x), slope = rng.Range(-0.12, 0.25);
                var prev = ends[i];
                int steps = 4 + rng.Int(4);
                for (int k = 0; k < steps; k++)
                {
                    double nx = prev.X + Math.Cos(d) * 15, nz = prev.Z + Math.Sin(d) * 15, ny = prev.Y + slope * 15;
                    if (!InReach(mx, mz, nx, nz) || ny < MinY + 4 || ny > Height(nx, nz) - 12) break;
                    float r = (float)rng.Range(2.1, 3.6);
                    var node = new Node((float)nx, (float)ny, (float)nz, r, r, r * 0.75f);
                    s.Passage(prev, node);
                    prev = node;
                    d += Turn(ref rng, 0.8);
                }
                if (!open) open = WayUp(s, ref rng, prev, mx, mz, 2.3f);
            }
            return s;
        }

        // ---- A stream through the rock, from a spring down to a lake ----

        CaveSystem River(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            const int step = 20;
            int n = 13 + rng.Int(6);
            double dir = rng.Range(0, Math.PI * 2);
            double px = x - Math.Cos(dir) * step * n / 2, pz = z - Math.Sin(dir) * step * n / 2;
            var pts = new List<(double x, double z, float h)>();
            for (int i = 0; i < n; i++)
            {
                if (InReach(mx, mz, px, pz, 36)) pts.Add((px, pz, Height(px, pz)));
                else if (pts.Count > 0) break;
                px += Math.Cos(dir) * step; pz += Math.Sin(dir) * step;
                dir += Turn(ref rng, 0.75);
            }
            if (pts.Count < 7) return null;

            // Water only ever goes down, and stays well below the ground above it.
            var ys = new int[pts.Count];
            double y = Math.Min(pts[0].h - 20, rng.Range(sea * 0.45, sea * 0.95));
            for (int i = 0; i < ys.Length; i++)
            {
                double roll = rng.Next();
                if (i > 0) y -= roll < 0.5 ? 0 : roll < 0.88 ? 1 + rng.Int(2) : 3 + rng.Int(4);
                y = Math.Min(y, pts[i].h - 19);
                ys[i] = (int)y;
            }
            if (ys[ys.Length - 1] < MinY + 8) return null;

            int last = pts.Count - 1;
            var s = New(CaveKind.River, ref rng, pts[last / 2].x, ys[last / 2], pts[last / 2].z);
            float w0 = (float)rng.Range(2.6, 3.6), w1 = w0 + (float)rng.Range(1, 3);

            // The stream winds through the points; each stretch keeps one level and falls at its start.
            (double x, double z) P(int i) { var p = pts[GameMath.Clamp(i, 0, last)]; return (p.x, p.z); }
            for (int i = 0; i < last; i++)
            {
                var (ax, az) = P(i - 1); var (bx, bz) = P(i); var (cx, cz) = P(i + 1); var (dx, dz) = P(i + 2);
                for (int k = 0; k < step; k++)
                {
                    double t = k / (double)step, t2 = t * t, t3 = t2 * t;
                    double sx = 0.5 * (2 * bx + (cx - ax) * t + (2 * ax - 5 * bx + 4 * cx - dx) * t2 + (3 * bx - ax - 3 * cx + dx) * t3);
                    double sz = 0.5 * (2 * bz + (cz - az) * t + (2 * az - 5 * bz + 4 * cz - dz) * t2 + (3 * bz - az - 3 * cz + dz) * t3);
                    double tx = (cx - ax) + 2 * (2 * ax - 5 * bx + 4 * cx - dx) * t + 3 * (3 * bx - ax - 3 * cx + dx) * t2;
                    double tz = (cz - az) + 2 * (2 * az - 5 * bz + 4 * cz - dz) * t + 3 * (3 * bz - az - 3 * cz + dz) * t2;
                    double tl = Math.Max(0.001, Math.Sqrt(tx * tx + tz * tz));
                    bool half = k >= step / 2;
                    int level = half ? ys[i + 1] : ys[i];
                    int drop = ys[i] - ys[i + 1];
                    s.Stream.Add(new StreamPoint
                    {
                        X = (float)sx, Z = (float)sz, Tx = (float)(tx / tl), Tz = (float)(tz / tl), Y = level,
                        Width = GameMath.Lerp(w0, w1, (i + (float)t) / last),
                        Rapids = drop > 0 && half && k < step / 2 + 6, Spring = i == 0 && k == 0
                    });
                }
            }

            // The gallery around it.
            Node Around(int k, float extra)
            {
                var p = s.Stream[Math.Min(k, s.Stream.Count - 1)];
                return new Node(p.X, p.Y + 2, p.Z, p.Width / 2 + 2.6f + extra, 3.2f + extra * 1.4f, 2.4f);
            }
            var a0 = Around(0, 0.5f);
            for (int k = 5; k < s.Stream.Count + 4; k += 5)
            {
                var b0 = Around(k, (float)rng.Range(0, 1.8));
                s.Passage(a0, b0, 0.22f);
                a0 = b0;
            }

            // It ends in a lake.
            var end = s.Stream[s.Stream.Count - 1];
            s.WaterY = end.Y;
            float lake = (float)rng.Range(10, 16);
            float roof = Math.Min(pts[last].h - end.Y - 9, (float)rng.Range(7, 11));
            s.Room(end.X + end.Tx * lake * 0.8f, end.Y + 1, end.Z + end.Tz * lake * 0.8f, lake, Math.Max(5, roof), 6);

            // Side rooms, and a way in.
            for (int i = 0; i < 2; i++)
            {
                var p = s.Stream[(int)(s.Stream.Count * rng.Range(0.15, 0.85))];
                if (Height(p.X, p.Z) - p.Y > 22) s.Room(p.X, p.Y + 2, p.Z, (float)rng.Range(7, 10), (float)rng.Range(6, 9), 2.6f);
            }
            for (int attempt = 0; attempt < 4 && s.Entrances.Count == 0; attempt++)
            {
                int k = (int)(s.Stream.Count * rng.Range(0.1, 0.9));
                var p = s.Stream[k];
                float side = rng.Next() < 0.5 ? 1 : -1, off = p.Width / 2 + 3;
                WayUp(s, ref rng, new Node(p.X - p.Tz * side * off, p.Y + 3, p.Z + p.Tx * side * off, 2.3f, 2.8f, 1.8f), mx, mz, 2.2f);
            }
            return s;
        }

        // ---- Hard rock: tall cracks where the ground pulled apart ----

        CaveSystem Rift(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            float h = Height(x, z);
            double y = h - rng.Range(28, 50);
            if (y < MinY + 14) return null;
            var s = New(CaveKind.Rift, ref rng, x, y, z);
            double dir = rng.Range(0, Math.PI), cx = x, cz = z;
            int parts = 2 + rng.Int(3);
            var ends = new List<Node>();
            for (int i = 0; i < parts; i++)
            {
                double d = dir + Turn(ref rng, 0.35), half = rng.Range(18, 38);
                float r = (float)rng.Range(1.5, 2.8), up = (float)rng.Range(9, 16), down = (float)rng.Range(7, 12);
                double ax = cx - Math.Cos(d) * half, az = cz - Math.Sin(d) * half, bx = cx + Math.Cos(d) * half, bz = cz + Math.Sin(d) * half;
                float roof = Math.Min(Math.Min(Height(ax, az), Height(bx, bz)), Height(cx, cz)) - 9;
                double py = Math.Min(y + rng.Range(-5, 5), roof - up);
                if (py - down < MinY || !InReach(mx, mz, ax, az) || !InReach(mx, mz, bx, bz)) break;
                var a = new Node((float)ax, (float)py, (float)az, r * 0.45f, up * 0.6f, down * 0.6f);
                var m = new Node((float)(cx + Turn(ref rng, 4)), (float)py, (float)(cz + Turn(ref rng, 4)), r, up, down);
                var b = new Node((float)bx, (float)py, (float)bz, r * 0.45f, up * 0.6f, down * 0.6f);
                s.Passage(a, m, 0.5f);
                s.Passage(m, b, 0.5f);
                ends.Add(m);
                // The next crack starts beside the end of this one.
                double side = rng.Next() < 0.5 ? 1 : -1;
                cx = bx - Math.Sin(d) * side * 5; cz = bz + Math.Cos(d) * side * 5;
                if (i > 0) s.Passage(new Node(ends[i - 1].X, ends[i - 1].Y - 3, ends[i - 1].Z, 1.5f, 2.2f, 1.6f), new Node(m.X, m.Y - 3, m.Z, 1.5f, 2.2f, 1.6f), 0.4f);
            }
            if (ends.Count == 0) return null;
            var e = ends[rng.Int(ends.Count)];
            e.Y -= e.Down * 0.4f; e.R = 2; e.Up = 2.6f; e.Down = 1.6f;
            WayUp(s, ref rng, e, mx, mz, 2f);
            return s;
        }

        // ---- A ravine: a deep cut in the ground with caves in its walls ----

        CaveSystem Ravine(Hash rng, double x, double z)
        {
            Middle(x, z, out double mx, out double mz);
            if (Height(x, z) < sea + 12) return null;
            var s = New(CaveKind.Ravine, ref rng, x, Height(x, z), z);
            int n = 5 + rng.Int(4);
            double dir = rng.Range(0, Math.PI * 2);
            double px = x - Math.Cos(dir) * 7 * n, pz = z - Math.Sin(dir) * 7 * n, deep = rng.Range(18, 32), wide = rng.Range(2.8, 5);
            var floor = new List<Node>();
            Node prev = default;
            for (int i = 0; i <= n; i++)
            {
                float h = Height(px, pz);
                if (!InReach(mx, mz, px, pz) || h < sea + 8) { if (floor.Count > 0) break; }
                else
                {
                    double t = Math.Sin(Math.PI * (i + 0.6) / (n + 1.2)), d = deep * Math.Sqrt(t);
                    float bottom = (float)Math.Max(MinY + 4, h - d), r = (float)(wide * (0.35 + 0.65 * t));
                    // Widest at the top: the middle line lies at ground level.
                    var node = new Node((float)px, h, (float)pz, r, 14, h - bottom);
                    if (floor.Count > 0) s.Passage(prev, node, 0.45f);
                    prev = node;
                    floor.Add(new Node((float)px, bottom + 3, (float)pz, 2.4f, 2.6f, 1.8f));
                }
                px += Math.Cos(dir) * 14; pz += Math.Sin(dir) * 14;
                dir += Turn(ref rng, 0.55);
            }
            if (floor.Count < 4) return null;
            var mid = floor[floor.Count / 2];
            s.Entrance(mid.X, mid.Y - 3 + deep, mid.Z, "ravine");
            // Caves lead out of the bottom.
            int caves = 1 + rng.Int(3);
            for (int c = 0; c < caves; c++)
            {
                var from = floor[1 + rng.Int(floor.Count - 2)];
                double d = rng.Range(0, Math.PI * 2);
                int steps = 3 + rng.Int(4);
                for (int k = 0; k < steps; k++)
                {
                    double nx = from.X + Math.Cos(d) * 13, nz = from.Z + Math.Sin(d) * 13, ny = from.Y + rng.Range(-5, 1);
                    if (!InReach(mx, mz, nx, nz) || ny < MinY + 4 || ny > Height(nx, nz) - 10) break;
                    float r = (float)rng.Range(1.8, 3.2);
                    var node = new Node((float)nx, (float)ny, (float)nz, r, r, r * 0.75f);
                    s.Passage(from, node);
                    from = node;
                    d += Turn(ref rng, 0.7);
                }
                if (rng.Next() < 0.4) s.Room(from.X, from.Y, from.Z, (float)rng.Range(5, 8), 5, 3);
            }
            return s;
        }
    }
}

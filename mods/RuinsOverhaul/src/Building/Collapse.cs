using System;
using System.Collections.Generic;
using RuinsOverhaul.Planning;

namespace RuinsOverhaul.Building
{
    /// <summary>
    /// Brings a finished building down: the town's cause of collapse weakens it, whatever no longer rests on anything
    /// falls, and what fell lies in heaps where it came down.
    /// </summary>
    public class Collapse
    {
        readonly TownPlan plan;
        readonly Lot lot;
        readonly Volume v;
        readonly Palette pal;
        Hash rand;
        /// <summary>Heading of the quake, wind or water as the building sees it.</summary>
        readonly double headX, headZ;
        /// <summary>Middle of the stairs down, as the building sees it. -1 without any.</summary>
        readonly int stairX = -1, stairZ = -1;

        Collapse(TownPlan plan, Lot lot, Volume v, Palette pal)
        {
            this.plan = plan; this.lot = lot; this.v = v; this.pal = pal;
            rand = new Hash(lot.Seed, 3);
            double a = plan.Heading + lot.Turn * Math.PI / 2;
            headX = Math.Cos(a); headZ = Math.Sin(a);
            if (lot.Shaft != null)
                for (int x = 0; x < v.W; x++)
                    for (int z = 0; z < v.D; z++)
                        if (lot.ToWorld(x, z) == (lot.Shaft.X, lot.Shaft.Z)) { stairX = x; stairZ = z; }
        }

        public static void Apply(TownPlan plan, Lot lot, Volume v, Palette pal)
        {
            var c = new Collapse(plan, lot, v, pal);
            c.Weaken();
            c.Fall();
            c.ClearWay();
            if (plan.Cause == Cause.Fire) c.Char();
            if (plan.Cause == Cause.Rust) c.Corrode();
            if (plan.Cause == Cause.Flood) c.Silt();
            c.Heap();
        }

        static bool Loose(Part p) => p == Part.Wall || p == Part.Frame || p == Part.UpperFloor || p == Part.Roof || p == Part.Stair || p == Part.Furniture;

        static double Strength(in Cell c) => c.Part switch
        {
            Part.Wall => c.Piece.Wooden ? 0.68 : 0.88,
            Part.Frame => 0.95,
            Part.UpperFloor => 0.62,
            Part.Roof => 0.5,
            Part.Stair => 0.75,
            _ => 0.8
        };

        void Remove(int x, int y, int z, double throwX = 0, double throwZ = 0)
        {
            ref var c = ref v[x, y, z];
            if (c.Part != Part.Furniture)
            {
                // Burnt wood leaves next to nothing.
                float amount = c.Piece.Wooden && plan.Cause == Cause.Fire ? 0.15f : 1;
                double far = y * 0.35 * rand.Next();
                v.Drop(x + (int)Math.Round(throwX * far), z + (int)Math.Round(throwZ * far), c.Piece.Wooden, amount);
            }
            c = new Cell { Part = v.Inside(x, z) || x >= 0 && z >= 0 && x < v.W && z < v.D ? Part.Air : Part.Keep };
        }

        void Weaken()
        {
            double hit = lot.Damage, age = plan.Age * (plan.Buried ? 0.2 : 1);
            double throwX = plan.Cause == Cause.Earthquake ? headX : 0, throwZ = plan.Cause == Cause.Earthquake ? headZ : 0;
            // Rust: a few bites taken clean out of the building.
            var bites = new List<(double x, double y, double z, double r)>();
            if (plan.Cause == Cause.Rust)
                for (int i = 0; i < 1 + hit * 4; i++) bites.Add((rand.Range(0, v.W), rand.Range(0, v.Top), rand.Range(0, v.D), rand.Range(1.5, 2 + hit * 2.5)));
            double crackAt = rand.Range(0.25, 0.75), crackLean = rand.Range(-0.5, 0.5);
            double half = Math.Abs(headX) * v.W / 2 + Math.Abs(headZ) * v.D / 2;

            for (int y = 1; y <= v.Top; y++)
                for (int z = -1; z <= v.D; z++)
                    for (int x = -1; x <= v.W; x++)
                    {
                        ref var c = ref v[x, y, z];
                        if (!Loose(c.Part)) continue;
                        double h = y / (double)v.Top;
                        // -1 on the side the force came from, 1 on the far side.
                        double along = ((x + 0.5 - v.W / 2.0) * headX + (z + 0.5 - v.D / 2.0) * headZ) / half;
                        double harm = age * (0.12 + 0.4 * h) + (Hash.Smooth(lot.Seed, x, y, z, 3.2) - 0.5) * 1.1 + (Hash.At(lot.Seed, x, y, z) - 0.5) * 0.12;
                        // Roofs go first: hardly one is left on the oldest towns.
                        if (c.Part == Part.Roof) harm += age * age * 0.45;
                        switch (plan.Cause)
                        {
                            case Cause.Fire:
                                harm += hit * (c.Piece.Wooden ? 0.55 + 0.35 * h : 0.12 + 0.3 * h);
                                break;
                            case Cause.Earthquake:
                                harm += hit * (0.15 + 0.7 * h * (0.7 + 0.5 * along));
                                if (Math.Abs((along + 1) / 2 + crackLean * h - crackAt) < 0.05 + 0.06 * hit) harm += 0.45;
                                break;
                            case Cause.Flood:
                                // The water pushed in the wall it met first.
                                harm += hit * (along < -0.6 ? 0.75 - 0.3 * h : 0.15 + 0.3 * h);
                                break;
                            case Cause.Rust:
                                harm += hit * 0.2 * h;
                                foreach (var b in bites)
                                    if ((x - b.x) * (x - b.x) + (y - b.y) * (y - b.y) + (z - b.z) * (z - b.z) < b.r * b.r) harm = 2;
                                break;
                            default:
                                harm += hit * (0.1 + 0.5 * h);
                                break;
                        }
                        if (harm > Strength(c)) Remove(x, y, z, throwX, throwZ);
                    }
        }

        /// <summary>How far a part can reach sideways from something that carries it.</summary>
        static int Span(Part p) => p switch { Part.Roof => 7, Part.UpperFloor => 6, Part.Wall => 3, Part.Frame => 5, _ => 1 };

        void Fall()
        {
            int nx = v.W + 2, nz = v.D + 2, ny = v.Top + 1;
            var dist = new int[nx * nz * ny];
            Array.Fill(dist, int.MaxValue);
            int At(int x, int y, int z) => (y * nz + z + 1) * nx + x + 1;
            var queue = new Queue<(int x, int y, int z)>();
            for (int x = -1; x <= v.W; x++)
                for (int z = -1; z <= v.D; z++)
                    if (v[x, 0, z].Part >= Part.Foundation || v.At(x, 1, z) == Part.Frame) { dist[At(x, 0, z)] = 0; queue.Enqueue((x, 0, z)); }

            void Carry(int x, int y, int z, int cost)
            {
                if (x < -1 || z < -1 || x > v.W || z > v.D || y < 1 || y > v.Top) return;
                var p = v[x, y, z].Part;
                if (!Loose(p) || p == Part.Furniture || cost > Span(p) || cost >= dist[At(x, y, z)]) return;
                dist[At(x, y, z)] = cost;
                queue.Enqueue((x, y, z));
            }
            while (queue.Count > 0)
            {
                var (x, y, z) = queue.Dequeue();
                int here = dist[At(x, y, z)];
                Carry(x, y + 1, z, here);
                Carry(x + 1, y, z, here + 1); Carry(x - 1, y, z, here + 1); Carry(x, y, z + 1, here + 1); Carry(x, y, z - 1, here + 1);
                if (y > 1) Carry(x, y - 1, z, here + 2);
                // Rafters carry each other up and down the slope; stairs lean on the step below.
                if (y == 0 || v[x, y, z].Part != Part.Roof && v[x, y, z].Part != Part.Stair) continue;
                for (int dy = -1; dy <= 1; dy += 2)
                {
                    Carry(x + 1, y + dy, z, here + 1); Carry(x - 1, y + dy, z, here + 1);
                    Carry(x, y + dy, z + 1, here + 1); Carry(x, y + dy, z - 1, here + 1);
                }
            }
            for (int y = 1; y <= v.Top; y++)
                for (int z = -1; z <= v.D; z++)
                    for (int x = -1; x <= v.W; x++)
                    {
                        var p = v[x, y, z].Part;
                        if (p == Part.Furniture ? v.Open(x, y - 1, z) : Loose(p) && dist[At(x, y, z)] == int.MaxValue) Remove(x, y, z);
                    }
        }

        void Char()
        {
            var charred = new[] { "blackened", "charred" };
            for (int y = 0; y <= v.Top; y++)
                for (int z = -1; z <= v.D; z++)
                    for (int x = -1; x <= v.W; x++)
                    {
                        ref var c = ref v[x, y, z];
                        if (c.Part == Part.Keep || c.Part == Part.Air || !c.Piece.Wooden || c.Piece.Clutter != null || c.Part == Part.Furniture || c.Part == Part.Stair) continue;
                        if (Hash.Smooth(lot.Seed + 9, x, y, z, 3) + 0.15 > 1 - lot.Damage * 0.85)
                            c.Piece = c.Part == Part.Frame ? pal.Blocks.Get("burnedplanks-normal-charred-ud") : pal.Blocks.Axis("burnedplanks-normal-" + rand.Pick(charred) + "-{axis}", v.W >= v.D) ?? c.Piece;
                    }
            for (int z = 1; z < v.D - 1; z++)
                for (int x = 1; x < v.W - 1; x++)
                    if (v.At(x, 1, z) == Part.Air && !v.Open(x, 0, z) && rand.Chance(0.12 * lot.Damage)) v.Set(x, 1, z, Part.Debris, pal.Blocks.Get("charcoalpile-1"));
        }

        void Corrode()
        {
            var plates = new[] { "metalblock-corroded-plain-rusty-iron", "metalblock-corroded-riveted-iron" };
            for (int y = 1; y <= v.Top; y++)
                for (int z = 0; z < v.D; z++)
                    for (int x = 0; x < v.W; x++)
                        if (v[x, y, z].Part == Part.Wall && Hash.Smooth(lot.Seed + 4, x, y, z, 2.5) > 0.78 - 0.1 * lot.Damage) v[x, y, z].Piece = pal.Blocks.Get(rand.Pick(plates)) ?? v[x, y, z].Piece;
            var parts = new[] { "mech-part1", "mech-part3", "mech-part5", "mechanics-ruined2", "locust-parts", "machine4", "pile-trash-scrap" };
            for (int i = 0; i < 1 + lot.Damage * 3; i++)
            {
                int x = rand.Int(1, v.W - 2), z = rand.Int(1, v.D - 2);
                if (v.At(x, 1, z) == Part.Air && !v.Open(x, 0, z)) v.Set(x, 1, z, Part.Furniture, rand.Chance(0.35) ? pal.Blocks.Get("loosegears-" + rand.Int(1, 4)) : pal.Clutter(rand.Pick(parts), rand.Int(0, 3)));
            }
        }

        /// <summary>Just inside the front door, where anything on the floor would leave too little height to get in.</summary>
        bool AtDoor(int x, int z, int deep) => z <= deep && Math.Abs(x - v.W / 2) <= 1;

        /// <summary>From the front door to the stairs down and around them, so nobody has to dig their way out.</summary>
        bool OnWay(int x, int z)
        {
            if (stairX < 0) return false;
            int door = v.W / 2;
            return x == door && z <= stairZ || z == stairZ && x >= Math.Min(door, stairX) && x <= Math.Max(door, stairX)
                || Math.Abs(x - stairX) <= 2 && Math.Abs(z - stairZ) <= 2;
        }

        void ClearWay()
        {
            if (stairX < 0) return;
            for (int z = 1; z < v.D - 1; z++)
                for (int x = 1; x < v.W - 1; x++)
                    for (int y = 1; y <= 2; y++)
                        if (OnWay(x, z) && v.At(x, y, z) == Part.Furniture) v[x, y, z] = new Cell { Part = Part.Air };
        }

        void Silt()
        {
            int deep = lot.Damage > 0.6 ? 2 : 1;
            for (int z = 1; z < v.D - 1; z++)
                for (int x = 1; x < v.W - 1; x++)
                {
                    if (AtDoor(x, z, 2) || OnWay(x, z)) continue;
                    double level = deep * (0.55 + 0.9 * Hash.Smooth(lot.Seed + 6, x, 0, z, 4));
                    for (int y = 1; y <= level; y++)
                    {
                        if (v.Open(x, y - 1, z)) break;
                        if (v.At(x, y, z) == Part.Air) v.Set(x, y, z, Part.Debris, pal.Blocks.Get(y + 1 <= level ? "muddygravel" : "dirtygravel-wet-plain"));
                    }
                }
        }

        /// <summary>Rubble inside the building. What fell outside is left in the columns for whoever knows the ground there.</summary>
        void Heap()
        {
            for (int z = 0; z < v.D; z++)
                for (int x = 0; x < v.W; x++)
                {
                    int c = v.Column(x, z), y = 1;
                    while (y <= v.Top && !v.Open(x, y, z)) y++;
                    // Doorways stay passable, and nothing hangs over a cellar hatch.
                    if (y > v.Top || v.Open(x, y - 1, z) || y == 1 && (z == 0 || AtDoor(x, z, 1) || OnWay(x, z))) continue;
                    double heap = (v.Stone[c] + v.Wood[c]) * (plan.Buried ? 0.15 : 0.3) * (0.4 + 1.2 * Hash.Smooth(lot.Seed + 8, x, 0, z, 3));
                    for (; heap > 0 && y <= v.Top && v.At(x, y, z) == Part.Air; heap--, y++)
                        v.Set(x, y, z, Part.Debris, Rubble(pal, v.Wood[c] > v.Stone[c], heap, ref rand));
                }
        }

        /// <summary>One block of a heap; <paramref name="left"/> is how much is still to lie, below 1 for the top.</summary>
        public static Piece Rubble(Palette pal, bool wood, double left, ref Hash rand)
        {
            if (left >= 1) return wood ? pal.Blocks.Axis("planks-veryaged-{axis}", rand.Chance(0.5)) : pal.Foundation(ref rand);
            if (left < 0.2) return null;
            if (wood)
            {
                if (left > 0.55) return pal.Blocks.Get("plankslab-aged-down-free");
                // Clutter costs the game more than plain blocks do, so only some of it.
                return rand.Chance(0.3) ? pal.Clutter("rubble-wood" + rand.Int(1, 4), rand.Int(0, 3)) : rand.Chance(0.4) ? pal.Blocks.Get("loosestick-free") : null;
            }
            return left > 0.6 ? pal.Blocks.Get("cobblestoneslab-{rock}-down-free") : pal.Blocks.Get(left > 0.4 ? "looseboulders-{rock}-free" : "loosestones-{rock}-free");
        }
    }
}
